using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi;

public sealed record NotificationItem(
    Guid Id, long Version, string TitleKey, string Link, DateTimeOffset? CreatedAt, bool IsRead, bool IsArchived);

public sealed record NotificationPage(
    IReadOnlyList<NotificationItem> Items, int Total, int Page, int PageSize, int PageCount, int UnreadCount);

public sealed class NotificationInbox(
    NotificationStore store,
    IModuleCreationOrder creationOrder,
    IAuthorizationService authorization,
    IAccessQueries accessQueries,
    ModuleAvailability availability,
    ModuleCatalog modules,
    IEnumerable<IModuleNotificationAccess> access,
    AbstractCoreContext context,
    IUserSettingQueries userSettings,
    IConfiguration configuration,
    TimeProvider clock)
{
    public async Task<NotificationPage> List(
        HttpContext http, Guid userId, string folder, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var all = await Visible(http, userId, cancellationToken);
        var unread = all.Count(item => !item.IsRead && !item.IsArchived);
        var selected = all.Where(item => item.IsArchived == (folder == "archived")).ToArray();
        var skip = (int)Math.Min((long)(page - 1) * pageSize, selected.Length);
        return new NotificationPage(selected.Skip(skip).Take(pageSize).ToArray(), selected.Length,
            page, pageSize, (int)(((long)selected.Length + pageSize - 1) / pageSize), unread);
    }

    public async Task<IReadOnlyList<NotificationItem>> ListUnreadForUser(
        HttpContext http, Guid userId, CancellationToken cancellationToken = default) =>
        (await Visible(http, userId, cancellationToken)).Where(item => !item.IsRead && !item.IsArchived).ToArray();

    public async Task<IReadOnlyList<NotificationItem>> ListUnreadForUserWithAccess(
        Guid userId, CancellationToken cancellationToken = default)
    {
        using var visibility = await NotificationUserScope.Create(
            context, userId, userSettings, configuration, clock, cancellationToken);
        var userAccess = await accessQueries.GetUserAccess(userId, cancellationToken);
        var rows = await store.Candidates(userId, cancellationToken);
        var visible = new List<NotificationStore.Row>();
        foreach (var row in rows.Where(row => !row.IsRead && !row.IsArchived))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsAvailable(userId, row) || row.RequiredGrant is { } grant && !userAccess.Holds(grant))
            {
                continue;
            }

            var sources = access.Where(source => source.ModuleKey == row.ModuleKey).ToArray();
            if (sources.Length == 0)
            {
                continue;
            }

            var notification = ToModuleNotification(row);
            var allowed = true;
            foreach (var source in sources)
            {
                if (!await source.CanReadForUser(userId, notification, cancellationToken))
                {
                    allowed = false;
                    break;
                }
            }
            if (allowed)
            {
                visible.Add(row);
            }
        }

        return await ToItems(visible, cancellationToken);
    }

    public async Task<int> Change(
        HttpContext http, Guid userId, Guid id, long version, string action, CancellationToken cancellationToken = default)
    {
        var row = (await store.Candidates(userId, cancellationToken)).FirstOrDefault(item => item.Id == id);
        if (row is null || !await CanRead(http, userId, row, cancellationToken))
        {
            return StatusCodes.Status404NotFound;
        }

        if (version != row.Version || !await store.Change(row, userId, version, action, cancellationToken))
        {
            return StatusCodes.Status409Conflict;
        }

        return StatusCodes.Status204NoContent;
    }

    private async Task<IReadOnlyList<NotificationItem>> Visible(
        HttpContext http, Guid userId, CancellationToken cancellationToken)
    {
        var rows = await store.Candidates(userId, cancellationToken);
        var visible = new List<NotificationStore.Row>();
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await CanRead(http, userId, row, cancellationToken))
            {
                visible.Add(row);
            }
        }

        return await ToItems(visible, cancellationToken);
    }

    private async Task<IReadOnlyList<NotificationItem>> ToItems(
        IReadOnlyList<NotificationStore.Row> visible, CancellationToken cancellationToken)
    {
        var times = await creationOrder.CreatedAtAsync<Notification>(visible.Select(item => item.Id).ToArray(), cancellationToken);
        return visible.Select(row => new NotificationItem(row.Id, row.Version, row.TitleKey, row.Link,
                times.GetValueOrDefault(row.Id), row.IsRead, row.IsArchived))
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id)
            .ToArray();
    }

    private async Task<bool> CanRead(
        HttpContext http, Guid userId, NotificationStore.Row row, CancellationToken cancellationToken)
    {
        if (!IsAvailable(userId, row))
        {
            return false;
        }

        if (row.RequiredGrant is { } grant && !await authorization.HoldsGrantAsync(http.User, grant))
        {
            return false;
        }

        var sources = access.Where(source => source.ModuleKey == row.ModuleKey).ToArray();
        if (sources.Length == 0 && row.ModuleKey == ModuleAvailability.RequiredModule)
        {
            return false;
        }

        var notification = ToModuleNotification(row);
        foreach (var source in sources)
        {
            if (!await source.CanRead(http, userId, notification, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsAvailable(Guid userId, NotificationStore.Row row) =>
        (row.RecipientId is not { } recipient || recipient == userId)
        && availability.IsEnabled(row.ModuleKey)
        && (row.ModuleKey == ModuleAvailability.RequiredModule || modules.Modules.Any(module => module.Key == row.ModuleKey));

    private static ModuleNotification ToModuleNotification(NotificationStore.Row row) =>
        new(row.ModuleKey, row.EventKey, row.TitleKey, row.Link,
            row.RecipientId.HasValue ? Some(row.RecipientId.Value) : None,
            row.RequiredGrant is null ? None : Some(row.RequiredGrant));
}
