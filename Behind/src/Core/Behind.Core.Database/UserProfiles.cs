using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public sealed class UserProfiles(AbstractCoreContext context, IModuleFiles files) : IModuleUsers
{
    public const string FileType = "Users";

    public async Task<IReadOnlyList<IModuleUsers.Profile>> Find(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
    {
        var users = await context.Users.Where(user => ids.Contains(EF.Property<Guid>(user, "Id")))
            .Select(user => new
            {
                Id = EF.Property<Guid>(user, "Id"),
                user.DisplayName,
                ProfilePictureId = EF.Property<Guid?>(user, "ProfilePictureId")
            })
            .AsNoTracking().ToListAsync(cancellationToken);

        var services = await context.ServiceUsers.Where(user => ids.Contains(EF.Property<Guid>(user, "Id")))
            .Select(user => new { Id = EF.Property<Guid>(user, "Id"), user.Name })
            .AsNoTracking().ToListAsync(cancellationToken);

        return users.Select(user => new IModuleUsers.Profile(
                user.Id, user.Id.ToUserLabel(user.DisplayName), user.ProfilePictureId.ToOption()))
            .Concat(services.Select(user => new IModuleUsers.Profile(user.Id, user.Id.ToUserLabel(user.Name), None)))
            .ToList();
    }

    public async Task<IReadOnlyList<IModuleUsers.PublicAccountLabel>> SearchPublicLabels(
        string query,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var term = query.Trim();
        if (term.Length is < 2 or > 100)
        {
            return [];
        }

        var users = await context.Users
            .Where(user => user.DisplayName.ToLower().Contains(term.ToLower()))
            .OrderBy(user => user.DisplayName.ToLower())
            .ThenBy(user => EF.Property<Guid>(user, "Id"))
            .Take(Math.Clamp(limit, 1, 20))
            .Select(user => new
            {
                Id = EF.Property<Guid>(user, "Id"),
                user.DisplayName
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return users.Select(user => new IModuleUsers.PublicAccountLabel(
            user.Id,
            user.Id.ToUserLabel(user.DisplayName))).ToList();
    }

    public sealed record Details(Option<DateOnly> Birthday, bool HideEmail, bool IsChild = false);

    public sealed record ManagementProfile(
        string DisplayName, Option<DateOnly> Birthday, bool HideEmail, Option<DateTimeOffset> UpdatedAt);

    public sealed record PublicProfile(
        Guid Id, string DisplayName, Option<Guid> PictureId, Option<string> PrimaryEmail,
        Option<DateTimeOffset> RegisteredAt, Option<DateTimeOffset> LastLoginAt, IReadOnlyList<string> Roles);

    public sealed record BanRecord(
        Guid Id, string Reason, Option<DateTimeOffset> ExpiresAt, Guid GivenById, string GivenBy,
        Option<DateTimeOffset> CreatedAt, Option<DateTimeOffset> RemovedAt, bool Removed, bool Active);

    public async Task<IReadOnlyList<BanRecord>> GetBans(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        List<BanRow> rows;
        using (context.SoftDelete.IncludeDeleted())
        {
            rows = await context.WallOfShameEntries.ForUser(userId)
                .Select(entry => new BanRow(
                    EF.Property<Guid>(entry, "Id"), entry.Reason.Value,
                    EF.Property<DateTimeOffset?>(entry, "ExpiresAt"),
                    EF.Property<Guid>(entry, "GivenById")))
                .AsNoTracking().ToListAsync(cancellationToken);
        }

        var keys = rows.Select(row => row.Id.ToString().ToLowerInvariant()).ToList();
        var audit = await context.AuditLogEntries
            .Where(entry => entry.EntityName == nameof(WallOfShameEntry) && keys.Contains(entry.EntityKey))
            .Select(entry => new { entry.EntityKey, entry.Action, entry.Timestamp })
            .AsNoTracking().ToListAsync(cancellationToken);
        var actors = (await Find(rows.Select(row => row.GivenById).Distinct().ToList(), cancellationToken))
            .ToDictionary(actor => actor.Id, actor => actor.DisplayName);

        return rows.Select(row =>
        {
            var events = audit.Where(entry => entry.EntityKey == row.Id.ToString().ToLowerInvariant()).ToList();
            var removed = events.Count(entry => entry.Action is AuditLogEntry.Deleted)
                          > events.Count(entry => entry.Action is AuditLogEntry.Restored);
            return new BanRecord(row.Id, row.Reason, row.ExpiresAt.ToOption(), row.GivenById,
                actors.GetValueOrDefault(row.GivenById, row.GivenById.ToUserLabel(None)),
                events.Where(entry => entry.Action is AuditLogEntry.Created)
                    .Select(entry => (DateTimeOffset?)entry.Timestamp).Min().ToOption(),
                removed ? events.Where(entry => entry.Action is AuditLogEntry.Deleted)
                    .Select(entry => (DateTimeOffset?)entry.Timestamp).Max().ToOption() : None, removed,
                !removed && (row.ExpiresAt is null || row.ExpiresAt > now));
        }).OrderByDescending(ban => ban.CreatedAt.Match(() => false, _ => true))
            .ThenByDescending(ban => ban.CreatedAt.Match(() => DateTimeOffset.MinValue, value => value))
            .ThenByDescending(ban => ban.Id)
            .ToList();
    }

    private sealed record BanRow(Guid Id, string Reason, DateTimeOffset? ExpiresAt, Guid GivenById);

    public async Task<Option<Details>> GetDetails(Guid userId, CancellationToken cancellationToken)
    {
        var row = await context.Users.Where(user => EF.Property<Guid>(user, "Id") == userId)
            .Select(user => new
            {
                user.Birthday,
                user.HideEmail,
                IsChild = context.ActiveSubaccounts().Any(link =>
                    EF.Property<Guid>(link, "UserId") == userId && link.IsChild)
            })
            .AsNoTracking().FirstOrDefaultAsync(cancellationToken);

        return row.ToOption().Map(value => new Details(value.Birthday.ToOption(), value.HideEmail, value.IsChild));
    }

    public async Task<Option<ManagementProfile>> GetManagementProfile(Guid userId, CancellationToken cancellationToken)
    {
        var user = await context.Users.Where(user => EF.Property<Guid>(user, "Id") == userId)
            .Select(user => new { user.DisplayName, user.Birthday, user.HideEmail })
            .AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return None;
        }

        var userKey = userId.ToString().ToLowerInvariant();
        var changes = await context.AuditLogEntries
            .Where(entry => entry.EntityName == nameof(User) && entry.EntityKey == userKey)
            .Select(entry => new { entry.Action, entry.Timestamp })
            .AsNoTracking().ToListAsync(cancellationToken);
        var updatedAt = changes.Where(entry => entry.Action is AuditLogEntry.Updated)
            .Select(entry => (DateTimeOffset?)entry.Timestamp).Max();

        return Some(new ManagementProfile(user.DisplayName, user.Birthday.ToOption(), user.HideEmail, updatedAt.ToOption()));
    }

    public async Task<Option<PublicProfile>> GetPublic(Guid userId, CancellationToken cancellationToken)
    {
        var user = await context.Users.Where(user => EF.Property<Guid>(user, "Id") == userId)
            .Select(user => new
            {
                user.DisplayName,
                ProfilePictureId = EF.Property<Guid?>(user, "ProfilePictureId"),
                PrimaryEmail = user.HideEmail ? null : context.Emails
                    .Where(email => EF.Property<Guid>(email, "UserId") == userId)
                    .OrderBy(email => EF.Property<Guid>(email, "Id"))
                    .Select(email => email.Value)
                    .FirstOrDefault()
            }).AsNoTracking().FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            var service = await context.ServiceUsers
                .Where(value => EF.Property<Guid>(value, "Id") == userId)
                .Select(value => value.Name)
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            if (service is null)
            {
                return None;
            }

            var serviceKey = userId.ToString().ToLowerInvariant();
            var created = await context.AuditLogEntries
                .Where(entry => entry.EntityName == nameof(User) && entry.EntityKey == serviceKey
                    && entry.Action == new AuditLogEntry.Created())
                .Select(entry => (DateTimeOffset?)entry.Timestamp)
                .MinAsync(cancellationToken);
            var access = await context.GetUserAccessAsync(userId, cancellationToken);
            return Some(new PublicProfile(userId, userId.ToUserLabel(service), None, None, created.ToOption(), None,
                access.Roles.Select(role => role.Name).Order().ToList()));
        }

        var userKey = userId.ToString().ToLowerInvariant();
        var registeredAt = await context.AuditLogEntries
            .Where(entry => entry.EntityName == nameof(User) && entry.EntityKey == userKey
                && entry.Action == new AuditLogEntry.Created())
            .Select(entry => (DateTimeOffset?)entry.Timestamp)
            .MaxAsync(cancellationToken);
        var lastLoginAt = await context.Sessions
            .Where(session => EF.Property<Guid>(session, "UserId") == userId
                && EF.Property<Guid?>(session, "ImpersonatorId") == null)
            .Select(session => (DateTimeOffset?)session.RefreshToken.IssuedAt)
            .MaxAsync(cancellationToken);
        var roles = await (
                from userRole in context.Set<Dictionary<string, object>>("UserRoles")
                where EF.Property<Guid>(userRole, "UserId") == userId
                join role in context.Roles
                    on EF.Property<Guid>(userRole, "RoleId") equals EF.Property<Guid>(role, "Id")
                orderby role.Name
                select role.Name)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return Some(new PublicProfile(userId, userId.ToUserLabel(user.DisplayName), user.ProfilePictureId.ToOption(),
            user.PrimaryEmail.ToOption(), registeredAt.ToOption(), lastLoginAt.ToOption(), roles));
    }

    public async Task<bool> SetDetails(Guid userId, Details details, CancellationToken cancellationToken)
    {
        var repository = context.GetRepository<HumanUser, Guid>();
        var found = await repository.TryFindAsync(userId, cancellationToken);

        return await found.Match(
            () => Task.FromResult(false),
            async user =>
            {
                var tracked = await context.Users.SingleAsync(value => EF.Property<Guid>(value, "Id") == userId, cancellationToken);
                if (!await context.ActiveSubaccounts().AnyAsync(link => EF.Property<Guid>(link, "UserId") == userId && link.IsChild, cancellationToken))
                {
                    context.Entry(tracked).Property(value => value.Birthday).CurrentValue = details.Birthday.ToNullable();
                }
                context.Entry(tracked).Property(value => value.HideEmail).CurrentValue = details.HideEmail;
                await context.SaveChangesAsync(cancellationToken);
                return true;
            });
    }

    public async Task<bool> SetPicture(Guid userId, Option<Guid> pictureId, CancellationToken cancellationToken)
    {
        var repository = context.GetRepository<HumanUser, Guid>();
        var found = await repository.TryFindAsync(userId, cancellationToken);

        return await found.Match(
            () => Task.FromResult(false),
            async user =>
            {
                await pictureId.Match(
                    () => Task.CompletedTask,
                    picture => files.Attach(FileType, userId, [picture], cancellationToken));

                var tracked = await context.Users.SingleAsync(value => EF.Property<Guid>(value, "Id") == userId, cancellationToken);
                context.Entry(tracked).Property<Guid?>("ProfilePictureId").CurrentValue = pictureId.ToNullable();
                await context.SaveChangesAsync(cancellationToken);

                return true;
            });
    }

    public Task<bool> IsCurrentPicture(Guid pictureId, CancellationToken cancellationToken) =>
        context.Users.AnyAsync(user => EF.Property<Guid?>(user, "ProfilePictureId") == pictureId, cancellationToken);
}
