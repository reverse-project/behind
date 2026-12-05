using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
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
                if (run is null)
                {
                    return false;
                }
                var schedule = await new ScheduleQueries(context).Find(run.ScheduleId, DeletionState.Active, cancellationToken);
                return await schedule.Match(
                    () => Task.FromResult(false),
                    async current => (await new ScheduleParticipantQueries(context).UserIds(
                        current.Participants, cancellationToken)).Contains(userId));
            default:
                return false;
        }
    }
}
