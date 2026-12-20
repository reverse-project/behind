using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public static class SubaccountLinkEndpoints
{
    public sealed record Candidate(Guid UserId, string DisplayName);
    public sealed record Invitation(Guid RequestId, Guid UserId, string DisplayName);

    private static IQueryable<HumanUser> ActiveUsers(AbstractCoreContext db) =>
        db.Users.InDeletionState(db, AbstractCoreContext.DeletionRecorded, DeletionState.Active);

    private static IQueryable<HumanUser> Roots(AbstractCoreContext db) =>
        ActiveUsers(db).Where(user => !db.ActiveSubaccounts().Any(link => EF.Property<Guid>(link, "UserId") == EF.Property<Guid>(user, "Id")));

    private static IQueryable<HumanUser> EligibleChildren(AbstractCoreContext db, Guid parentId) =>
        from user in ActiveUsers(db)
        let userId = EF.Property<Guid>(user, "Id")
        where userId != parentId && user.Emails.Any(email => email.Value.Trim() != "")
            && !db.ActiveSubaccounts().Any(link => EF.Property<Guid>(link, "PrimaryUserId") == userId)
            && !db.ActiveSubaccounts().Any(link => EF.Property<Guid>(link, "UserId") == userId
                && (EF.Property<Guid>(link, "PrimaryUserId") == parentId || !link.IsChild))
        select user;

    private static async Task<Option<SubaccountLinkActor>> Actor(HttpContext http, ISessionQueries sessions, AbstractCoreContext db,
        bool allowSwitchedPrimary = false, bool allowLinkedRecipient = false)
    {
        http.Response.Headers.CacheControl = "no-store";
        var actorOption = await http.FindCurrentSession(sessions);
        if (actorOption.IsNone())
        {
            return None;
        }
        var actor = actorOption.Match(() => throw new InvalidOperationException(), value => value);
        if (actor.IsImpersonated
            || actor.FamilyPrimaryUserId.Match(() => false, familyId => !allowSwitchedPrimary || familyId != actor.UserId))
        {
            return None;
        }
        var user = await (allowLinkedRecipient ? ActiveUsers(db) : Roots(db))
            .SingleOrDefaultAsync(user => EF.Property<Guid>(user, "Id") == actor.UserId, http.RequestAborted);
        return user.ToOption().Map(value => new SubaccountLinkActor(
            db.Entry(value).Property<Guid>("Id").CurrentValue,
            value,
            db.Entry(value).Property<Guid?>("PendingParentId").CurrentValue,
            db.Entry(value).Property<Guid?>("PendingLinkRequestId").CurrentValue));
    }

    [Authorize, IgnoreETag]
    public static async Task<IResult> Candidates(string? query, HttpContext http, ISessionQueries sessions, AbstractCoreContext db,
        int? page = null, int? pageSize = null)
    {
        var managers = await SubaccountEndpoints.GetFamilyManager(http, sessions, db, allowSwitchedPrimary: true);
        foreach (var manager in managers.AsEnumerable())
        {
            if (!await Roots(db).AnyAsync(user => EF.Property<Guid>(user, "Id") == manager.PrimaryUserId, http.RequestAborted))
            {
                return Results.Forbid();
            }
            var parentId = manager.PrimaryUserId;
            var search = query?.Trim().ToLowerInvariant() ?? "";
            var pagination = Flipper.Create(page.ToOption(), pageSize.ToOption(), ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize);
            var candidates = EligibleChildren(db, parentId).Where(user =>
                    EF.Property<Guid?>(user, "PendingLinkRequestId") == null && user.DisplayName.ToLower().Contains(search))
                .OrderBy(user => user.DisplayName).ThenBy(user => EF.Property<Guid>(user, "Id"));
            var rows = await pagination.Apply(candidates).Select(user => new Candidate(EF.Property<Guid>(user, "Id"), user.DisplayName)).ToListAsync(http.RequestAborted);
            return Results.Ok(rows.Select(row => row with { DisplayName = row.UserId.ToUserLabel(row.DisplayName) }));
        }
        return Results.Forbid();
    }

    [Authorize, IgnoreETag]
    public static async Task<IResult> RequestLink(Guid userId, HttpContext http, ISessionQueries sessions, AbstractCoreContext db)
    {
        var managers = await SubaccountEndpoints.GetFamilyManager(http, sessions, db, allowSwitchedPrimary: false);
        foreach (var manager in managers.AsEnumerable())
        {
            if (!await Roots(db).AnyAsync(user => EF.Property<Guid>(user, "Id") == manager.PrimaryUserId, http.RequestAborted))
            {
                return Results.Forbid();
            }
            var parentId = manager.PrimaryUserId;
            var child = (await EligibleChildren(db, parentId).SingleOrDefaultAsync(
                user => EF.Property<Guid>(user, "Id") == userId, http.RequestAborted)).ToOption();
            return await child.Match(
                () => Task.FromResult<IResult>(Results.Conflict()),
                async candidate =>
                {
                    var entry = db.Entry(candidate);
                    if (entry.Property<Guid?>("PendingLinkRequestId").CurrentValue.HasValue)
                    {
                        return Results.Conflict();
                    }
                    entry.Property<Guid?>("PendingParentId").CurrentValue = parentId;
                    entry.Property<Guid?>("PendingLinkRequestId").CurrentValue = Guid.NewGuid();
                    await db.SaveChangesAsync(http.RequestAborted);
                    return Results.NoContent();
                });
        }
        return Results.Forbid();
    }

    [Authorize, IgnoreETag]
    public static async Task<IResult> Requests(HttpContext http, ISessionQueries sessions, AbstractCoreContext db)
    {
        var child = await Actor(http, sessions, db, allowLinkedRecipient: true);
        if (child.IsNone())
        {
            return Results.Forbid();
        }
        var current = child.Match(() => throw new InvalidOperationException(), value => value);
        List<Invitation> result = [];
        if (current.PendingParentId is { } parentId && current.PendingLinkRequestId is { } requestId)
        {
            var parent = await Roots(db).SingleOrDefaultAsync(user => EF.Property<Guid>(user, "Id") == parentId, http.RequestAborted);
            var parentName = parent.ToOption().Map(user => user.DisplayName);
            result.Add(new(requestId, parentId, parentId.ToUserLabel(parentName)));
        }
        return Results.Ok(result);
    }

    [Authorize, IgnoreETag]
    public static Task<IResult> Confirm(Guid requestId, HttpContext http, ISessionQueries sessions, AbstractCoreContext db) =>
        Resolve(requestId, true, http, sessions, db);

    [Authorize, IgnoreETag]
    public static Task<IResult> Decline(Guid requestId, HttpContext http, ISessionQueries sessions, AbstractCoreContext db) =>
        Resolve(requestId, false, http, sessions, db);

    private static async Task<IResult> Resolve(Guid requestId, bool accept, HttpContext http, ISessionQueries sessions, AbstractCoreContext db)
    {
        var child = await Actor(http, sessions, db, allowLinkedRecipient: true);
        if (child.IsNone())
        {
            return Results.Forbid();
        }
        var current = child.Match(() => throw new InvalidOperationException(), value => value);
        if (current.PendingLinkRequestId != requestId || current.PendingParentId is not { } parentId)
        {
            return Results.NotFound();
        }
        if (accept)
        {
            var childId = current.UserId;
            var parent = (await Roots(db).SingleOrDefaultAsync(
                user => EF.Property<Guid>(user, "Id") == parentId, http.RequestAborted)).ToOption();
            if (parent.IsNone())
            {
                return Results.Conflict();
            }
            var parentUser = parent.Match(() => throw new InvalidOperationException(), value => value);
            if (!await EligibleChildren(db, parentId).AnyAsync(
                    user => EF.Property<Guid>(user, "Id") == childId, http.RequestAborted))
            {
                return Results.Conflict();
            }
            var previous = (await db.LatestSubaccounts().SingleOrDefaultAsync(link =>
                EF.Property<Guid>(link, "PrimaryUserId") == parentId
                && EF.Property<Guid>(link, "UserId") == childId, http.RequestAborted)).ToOption();
            var accepted = previous.Match(
                () =>
                {
                    db.Subaccounts.Add(new Subaccount(parentUser, current.User, true));
                    return true;
                },
                existing =>
                {
                    if (existing.IsActive)
                    {
                        return false;
                    }
                    db.AppendSubaccountVersion(existing, isChild: true, isActive: true);
                    return true;
                });
            if (!accepted)
            {
                return Results.Conflict();
            }
            var obsolete = await db.Users.Where(user => EF.Property<Guid?>(user, "PendingParentId") == childId)
                .ToListAsync(http.RequestAborted);
            foreach (var user in obsolete)
            {
                ClearInvitation(db, user);
            }
            ClearInvitation(db, parentUser);
        }
        ClearInvitation(db, current.User);
        await db.SaveChangesAsync(http.RequestAborted);
        return Results.NoContent();
    }

    internal static void ClearInvitation(AbstractCoreContext db, HumanUser user)
    {
        db.Entry(user).Property<Guid?>("PendingLinkRequestId").CurrentValue = null;
        db.Entry(user).Property<Guid?>("PendingParentId").CurrentValue = null;
    }

    [Authorize, IgnoreETag]
    public static async Task<IResult> Release(Guid userId, HttpContext http, ISessionQueries sessions, AbstractCoreContext db, TimeProvider clock,
        IOptions<SecurityConfiguration> security)
    {
        var managers = await SubaccountEndpoints.GetFamilyManager(http, sessions, db, allowSwitchedPrimary: true);
        foreach (var manager in managers.AsEnumerable())
        {
            if (!await Roots(db).AnyAsync(user => EF.Property<Guid>(user, "Id") == manager.PrimaryUserId, http.RequestAborted))
            {
                return Results.Forbid();
            }
            var parentId = manager.PrimaryUserId;
            var link = (await db.ActiveSubaccounts().SingleOrDefaultAsync(
                row => EF.Property<Guid>(row, "UserId") == userId
                    && EF.Property<Guid>(row, "PrimaryUserId") == parentId && (manager.IsPrimary || row.IsChild),
                http.RequestAborted)).ToOption();
            if (link.IsNone())
            {
                return Results.NotFound();
            }
            var activeLink = link.Match(() => throw new InvalidOperationException(), value => value);
            if (!await db.Users.AnyAsync(user => EF.Property<Guid>(user, "Id") == userId && user.Emails.Any(email =>
                    email.Value.Trim() != "" && (!security.Value.EmailConfirmation || email.ConfirmedAt != null)), http.RequestAborted))
            {
                return Results.Conflict();
            }
            var hasOtherLinks = await db.ActiveSubaccounts().AnyAsync(row => EF.Property<Guid>(row, "UserId") == userId
                && EF.Property<Guid>(row, "PrimaryUserId") != parentId, http.RequestAborted);
            var switched = await db.Sessions.Where(session => EF.Property<DateTimeOffset?>(session, "InvalidatedAt") == null
                && (manager.IsSwitched && EF.Property<Guid>(session, "Id") == manager.SessionId
                    || EF.Property<Guid?>(session, "FamilyPrimaryId") == parentId
                    || EF.Property<Guid?>(session, "FamilyManagerId") == parentId && EF.Property<Guid>(session, "UserId") == userId
                    || EF.Property<Guid?>(session, "FamilyPrimaryId") == userId
                    && (!hasOtherLinks || EF.Property<Guid>(session, "UserId") == parentId
                        || EF.Property<Guid?>(session, "FamilyManagerId") == parentId))).ToListAsync(http.RequestAborted);
            var now = clock.GetUtcNow();
            foreach (var session in switched)
            {
                db.Entry(session).Property<Guid?>("InvalidatedById").CurrentValue = manager.ActorId;
                db.Entry(session).Property<DateTimeOffset?>("InvalidatedAt").CurrentValue = now;
            }
            db.AppendSubaccountVersion(activeLink, isActive: false);
            await db.SaveChangesAsync(http.RequestAborted);
            return Results.NoContent();
        }
        return Results.Forbid();
    }
}
