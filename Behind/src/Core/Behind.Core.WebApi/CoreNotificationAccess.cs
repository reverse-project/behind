using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Queries;
using Behind.Core.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.WebApi;

public sealed class CoreNotificationAccess(
    AbstractCoreContext context, PrivateMessageStore messages, IAccessQueries accessQueries) : IModuleNotificationAccess
{
    public string ModuleKey => "core";

    public Task<bool> CanRead(
        HttpContext http, Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
        CanReadForUser(userId, notification, cancellationToken);

    internal async Task<IReadOnlySet<Guid>> CanReadPrivateMessageNotifications(
        Guid userId,
        IReadOnlyList<NotificationStore.Row> rows,
        UserAccess userAccess,
        CancellationToken cancellationToken)
    {
        var messageRows = new List<(NotificationStore.Row Row, Guid MessageId)>();
        foreach (var row in rows)
        {
            var parts = row.EventKey.Split(':');
            if (parts.Length == 2
                && (parts[0] == "private-message" || parts[0] == "private-moderation")
                && Guid.TryParse(parts[1], out var messageId))
            {
                messageRows.Add((row, messageId));
            }
        }

        if (messageRows.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var visibleMessages = await messages.CanReadNotifications(
            userId,
            messageRows.Select(item => item.MessageId),
            userAccess.Holds(GrantName.Of(GrantArea.PrivateMessageModeration, GrantAction.Manage)),
            userAccess.Holds(GrantName.Of(GrantArea.Report, GrantAction.Manage)),
            cancellationToken);
        return messageRows.Where(item => visibleMessages.Contains(item.MessageId))
            .Select(item => item.Row.Id)
            .ToHashSet();
    }

    public async Task<bool> CanReadForUser(
        Guid userId, ModuleNotification notification, CancellationToken cancellationToken)
    {
        var parts = notification.EventKey.Split(':');
        if (parts.Length != 2 || !Guid.TryParse(parts[1], out var id))
        {
            return false;
        }

        switch (parts[0])
        {
            case "private-message":
            case "private-moderation":
                var userAccess = await accessQueries.GetUserAccess(userId, cancellationToken);
                return await messages.CanReadNotification(
                    userId, id,
                    userAccess.Holds(GrantName.Of(GrantArea.PrivateMessageModeration, GrantAction.Manage)),
                    userAccess.Holds(GrantName.Of(GrantArea.Report, GrantAction.Manage)), cancellationToken);
            case "report":
                return await context.UserReports.LatestOf(context.UserReports).OfKey(id).AnyAsync(cancellationToken);
            case "registration":
                return await context.Users.AnyAsync(user => EF.Property<Guid>(user, "Id") == id, cancellationToken);
            case "registration-approved":
                return userId == id && await context.Users.AnyAsync(
                    user => EF.Property<Guid>(user, "Id") == id, cancellationToken);
            case "schedule-run":
                var run = await context.Set<ScheduleRun>().LatestOf(context.Set<ScheduleRun>())
                    .OfKey(id).SingleOrDefaultAsync(cancellationToken);
                return await run.ToOption().Match(
                    () => Task.FromResult(false),
                    async currentRun =>
                    {
                        var schedule = await new ScheduleQueries(context).Find(
                            context.Entry(currentRun)
                                .Property<Guid>(ScheduleRunConfiguration.ScheduleIdProperty)
                                .CurrentValue,
                            DeletionState.Active,
                            cancellationToken);
                        return await schedule.Match(
                            () => Task.FromResult(false),
                            async current => (await new ScheduleParticipantQueries(context).UserIds(
                                current.Participants, cancellationToken)).Contains(userId));
                    });
            default:
                return false;
        }
    }
}
