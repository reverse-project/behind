using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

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
        var eligible = new List<NotificationStore.Row>();
        foreach (var row in rows.Where(row => !row.IsRead && !row.IsArchived))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsAvailable(userId, row) || row.RequiredGrant is { } grant && !userAccess.Holds(grant))
            {
                continue;
            }

            eligible.Add(row);
        }

        var privateRows = eligible.Where(IsPrivateMessageNotification).ToArray();
        var privateVisible = await PrivateMessageVisibility(userId, privateRows, userAccess, cancellationToken);
        var visible = new List<NotificationStore.Row>();
        foreach (var row in eligible)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sources = access.Where(source => source.ModuleKey == row.ModuleKey).ToArray();
            if (sources.Length == 0
                || IsPrivateMessageNotification(row) && !privateVisible.Contains(row.Id))
            {
                continue;
            }

            var allowed = true;
            foreach (var source in sources.Where(source =>
                         !IsPrivateMessageNotification(row) || source is not CoreNotificationAccess))
            {
                if (!await source.CanReadForUser(userId, ToModuleNotification(row), cancellationToken))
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
        var row = (await store.Candidates(userId, cancellationToken))
            .FirstOrDefault(item => item.Id == id)
            .ToOption();
        return await row.Match(
            () => Task.FromResult(StatusCodes.Status404NotFound),
            async found =>
            {
                if (!await CanRead(http, userId, found, cancellationToken))
                {
                    return StatusCodes.Status404NotFound;
                }

                if (version != found.Version || !await store.Change(found, userId, version, action, cancellationToken))
                {
                    return StatusCodes.Status409Conflict;
                }

                return StatusCodes.Status204NoContent;
            });
    }

    private async Task<IReadOnlyList<NotificationItem>> Visible(
        HttpContext http, Guid userId, CancellationToken cancellationToken)
    {
        var rows = await store.Candidates(userId, cancellationToken);
        var eligible = new List<NotificationStore.Row>();
        var grants = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsAvailable(userId, row))
            {
                continue;
            }

            if (row.RequiredGrant is { } grant)
            {
                if (!grants.TryGetValue(grant, out var granted))
                {
                    granted = await authorization.HoldsGrantAsync(http.User, grant);
                    grants.Add(grant, granted);
                }

                if (!granted)
                {
                    continue;
                }
            }

            eligible.Add(row);
        }

        var privateRows = eligible.Where(IsPrivateMessageNotification).ToArray();
        var privateVisible = privateRows.Length == 0
            ? new HashSet<Guid>()
            : await PrivateMessageVisibility(
                userId, privateRows, await accessQueries.GetUserAccess(userId, cancellationToken), cancellationToken);
        var visible = new List<NotificationStore.Row>();
        foreach (var row in eligible)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsPrivateMessageNotification(row) && !privateVisible.Contains(row.Id))
            {
                continue;
            }

            if (await CanRead(http, userId, row, cancellationToken, grantChecked: true, privateMessageChecked: true))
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
                times.GetValueOrDefault(row.Id).ToNullable(), row.IsRead, row.IsArchived))
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id)
            .ToArray();
    }

    private async Task<bool> CanRead(
        HttpContext http, Guid userId, NotificationStore.Row row, CancellationToken cancellationToken,
        bool grantChecked = false,
        bool privateMessageChecked = false)
    {
        if (!IsAvailable(userId, row))
        {
            return false;
        }

        if (!grantChecked && row.RequiredGrant is { } grant && !await authorization.HoldsGrantAsync(http.User, grant))
        {
            return false;
        }

        var sources = access.Where(source => source.ModuleKey == row.ModuleKey).ToArray();
        if (sources.Length == 0 && row.ModuleKey == ModuleAvailability.RequiredModule)
        {
            return false;
        }

        if (!privateMessageChecked && IsPrivateMessageNotification(row)
            && !(await PrivateMessageVisibility(
                userId, [row], await accessQueries.GetUserAccess(userId, cancellationToken), cancellationToken))
                .Contains(row.Id))
        {
            return false;
        }

        var notification = ToModuleNotification(row);
        foreach (var source in sources)
        {
            if (IsPrivateMessageNotification(row) && source is CoreNotificationAccess)
            {
                continue;
            }
            if (!await source.CanRead(http, userId, notification, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<IReadOnlySet<Guid>> PrivateMessageVisibility(
        Guid userId,
        IReadOnlyList<NotificationStore.Row> rows,
        UserAccess userAccess,
        CancellationToken cancellationToken)
    {
        var core = access.OfType<CoreNotificationAccess>().FirstOrDefault().ToOption();
        return await core.Match(
            () => Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>()),
            source => source.CanReadPrivateMessageNotifications(userId, rows, userAccess, cancellationToken));
    }

    private static bool IsPrivateMessageNotification(NotificationStore.Row row) =>
        row.ModuleKey == ModuleAvailability.RequiredModule
        && (row.EventKey.StartsWith("private-message:", StringComparison.Ordinal)
            || row.EventKey.StartsWith("private-moderation:", StringComparison.Ordinal));

    private bool IsAvailable(Guid userId, NotificationStore.Row row) =>
        (row.RecipientId is not { } recipient || recipient == userId)
        && availability.IsEnabled(row.ModuleKey)
        && (row.ModuleKey == ModuleAvailability.RequiredModule || modules.Modules.Any(module => module.Key == row.ModuleKey));

    private static ModuleNotification ToModuleNotification(NotificationStore.Row row) =>
        new(row.ModuleKey, row.EventKey, row.TitleKey, row.Link,
            row.RecipientId.ToOption(),
            row.RequiredGrant.ToOption());
}
