using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Common;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Identity;
using Behind.Core.WebApi.MagicLinks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public sealed class SubaccountEndpoints
{
    private const string PinPattern = "^[0-9]+$";

    public interface IPinRequest
    {
        string? Pin { get; }
        string? PrimaryPin => null;
    }

    public sealed record PinProof(string? CurrentPin = null, string? Password = null, string? MagicToken = null, string? PrimaryPin = null);

    public sealed record PinRequest(
        [property: RegularExpression(PinPattern)] string? Pin,
        bool ClearPin, PinProof? Proof = null) : IPinRequest;

    public sealed record CreateRequest(
        [property: Required, MaxLength(DisplayNameExtensions.MaxLength)] string DisplayName,
        [property: EmailAddress, MaxLength(255)] string? Email,
        DateOnly? Birthday, bool IsChild,
        [property: RegularExpression(PinPattern)] string? Pin,
        [property: RegularExpression(PinPattern)] string? PrimaryPin = null, PinProof? Proof = null) : IPinRequest;

    public sealed record UpdateRequest(
        [property: Required, MaxLength(DisplayNameExtensions.MaxLength)] string DisplayName,
        DateOnly? Birthday, bool IsChild,
        [property: RegularExpression(PinPattern)] string? Pin, bool ClearPin, PinProof? Proof = null) : IPinRequest;

    public sealed record SwitchRequest(string? Pin) : IPinRequest;

    public sealed record Account(Guid UserId, string DisplayName, bool IsChild, DateOnly? Birthday, bool HasPin, string? Email, bool CanRelease);

    private sealed record FamilySession(CurrentSession Current, SubaccountSwitchScope Scope, Guid PrimaryUserId, bool IsLinked, bool IsFamilyAdult)
    {
        public bool IsPrimary => Current.UserId == PrimaryUserId && !Scope.FromLinkedProfile;
        public bool CanManageChildren => IsPrimary || IsFamilyAdult;
        public SubaccountSwitchScope SwitchScope => Current.FamilyManagerUserId.Match(
            () => IsFamilyAdult && Scope.FromLinkedProfile ? new(PrimaryUserId, false) : Scope,
            managerId => new(managerId, false));
        public IQueryable<HumanUser> SwitchProfiles(AbstractCoreContext db) =>
            SwitchScope.Profiles(db).Union(Scope.Profiles(db));
    }

    [Authorize, IgnoreETag]
    public static async Task<IResult> List(HttpContext http, ISessionQueries sessions, AbstractCoreContext db,
        IOptions<SecurityConfiguration> security)
    {
        var family = await FindFamily(http, sessions, db);
        if (family.IsNone())
        {
            return Results.Forbid();
        }
        var current = family.Match(() => throw new InvalidOperationException(), value => value);

        var canBrowseAndRelease = security.Value.Accounts.LinkUnlink && current.CanManageChildren;
        var isDirectSignIn = current.Current.FamilyPrimaryUserId == None;
        var requireConfirmation = security.Value.EmailConfirmation;
        List<Account> accounts = [];
        var primaryHasPin = !current.Scope.FromLinkedProfile && await PinsFor(db, current.PrimaryUserId).AnyAsync(http.RequestAborted);
        var currentHasPin = current.IsPrimary
            ? primaryHasPin
            : await PinsFor(db, current.Current.UserId).AnyAsync(http.RequestAborted);
        if (!current.Scope.FromLinkedProfile || current.IsFamilyAdult)
        {
            accounts = await (from link in db.ActiveSubaccounts()
                              join user in ActiveUsers(db) on EF.Property<Guid>(link, "UserId") equals EF.Property<Guid>(user, "Id")
                              where EF.Property<Guid>(link, "PrimaryUserId") == current.PrimaryUserId && EF.Property<Guid>(link, "UserId") != current.Current.UserId
                                  && (!current.IsFamilyAdult || link.IsChild)
                              orderby user.DisplayName, EF.Property<Guid>(link, "UserId")
                              select new Account(EF.Property<Guid>(link, "UserId"), user.DisplayName, link.IsChild, current.CanManageChildren ? user.Birthday : null,
                                  db.UserSwitchPins.Any(pin => EF.Property<Guid>(pin, "UserId") == EF.Property<Guid>(link, "UserId")), current.CanManageChildren ? user.Emails.OrderBy(e => EF.Property<Guid>(e, "Id")).Select(e => e.Value).FirstOrDefault() : null,
                                  canBrowseAndRelease && (current.IsPrimary || link.IsChild) && user.Emails.Any(email => email.Value.Trim() != "" && (!requireConfirmation || email.ConfirmedAt != null))))
                .ToListAsync(http.RequestAborted);
        }
        if (!current.IsPrimary && !current.IsFamilyAdult && primaryHasPin)
        {
            var primary = (await ActiveUsers(db).Where(user => EF.Property<Guid>(user, "Id") == current.PrimaryUserId)
                .Select(user => new Account(current.PrimaryUserId, user.DisplayName, false, null, true, null, false))
                .SingleOrDefaultAsync(http.RequestAborted)).ToOption();
            primary.ForEach(account => accounts.Insert(0, account));
        }
        var switchAccounts = await (from user in current.SwitchProfiles(db)
                                    let userId = EF.Property<Guid>(user, "Id")
                                    let hasPin = db.UserSwitchPins.Any(pin => EF.Property<Guid>(pin, "UserId") == userId)
                                    let isChild = db.ActiveSubaccounts().Any(link => EF.Property<Guid>(link, "PrimaryUserId") == current.PrimaryUserId
                                        && EF.Property<Guid>(link, "UserId") == userId && link.IsChild)
                                    where userId != current.Current.UserId && (current.IsPrimary || hasPin || current.IsFamilyAdult && isChild)
                                    orderby user.DisplayName, userId
                                    select new Account(userId, user.DisplayName, db.ActiveSubaccounts().Any(link => EF.Property<Guid>(link, "UserId") == userId && link.IsChild),
                                        null, hasPin, null, false)).ToListAsync(http.RequestAborted);
        return Results.Ok(new
        {
            CanRespondToInvitations = security.Value.Accounts.LinkUnlink && isDirectSignIn,
            current.IsLinked,
            current.CanManageChildren,
            SwitchAccounts = switchAccounts,
            CanBrowseAndRelease = canBrowseAndRelease,
            LinkUnlinkEnabled = canBrowseAndRelease && (isDirectSignIn || current.IsFamilyAdult),
            LinkUnlinkRequiresDirectSignIn = canBrowseAndRelease && !isDirectSignIn && !current.IsFamilyAdult,
            current.IsPrimary,
            current.PrimaryUserId,
            PrimaryHasPin = primaryHasPin,
            CurrentHasPin = currentHasPin,
            Accounts = accounts
        });
    }

    [Authorize, IgnoreETag]
    public static async Task<IResult> Create(CreateRequest request, HttpContext http, ISessionQueries sessions,
        AbstractCoreContext db, IRoleCommands roles, TimeProvider clock)
    {
        var family = await FindFamily(http, sessions, db);
        if (family.IsNone())
        {
            return Results.Forbid();
        }
        var current = family.Match(() => throw new InvalidOperationException(), value => value);
        if (!current.CanManageChildren)
        {
            return Results.Forbid();
        }
        if (!current.IsPrimary && (!request.IsChild || !string.IsNullOrEmpty(request.PrimaryPin)))
        {
            return Results.Forbid();
        }
        if (request.Birthday > DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime))
        {
            return Results.BadRequest();
        }
        var email = request.Email?.Trim().ToLowerInvariant();
        if (email is not null && await db.Emails.AnyAsync(e => e.Value.ToLower() == email, http.RequestAborted))
        {
            return Results.Conflict();
        }

        var primary = (await ActiveUsers(db).SingleOrDefaultAsync(
            user => EF.Property<Guid>(user, "Id") == current.PrimaryUserId, http.RequestAborted)).ToOption();
        if (primary.IsNone())
        {
            return Results.Forbid();
        }
        var primaryUser = primary.Match(() => throw new InvalidOperationException(), value => value);

        if ((!string.IsNullOrEmpty(request.Pin) || !string.IsNullOrEmpty(request.PrimaryPin))
            && !await VerifyProof(request.Proof.ToOption(), current, current.Current.UserId, PinProofOperation.Create, db, http))
        {
            return Results.Forbid();
        }

        if (!string.IsNullOrEmpty(request.PrimaryPin))
        {
            if (await PinsFor(db, current.PrimaryUserId).AnyAsync(http.RequestAborted))
            {
                return Results.Conflict();
            }
            await ApplyPin(current.PrimaryUserId, request.PrimaryPin.ToOption(), primaryUser, db, http.RequestAborted);
        }

        var user = new HumanUser
        {
            DisplayName = request.DisplayName.Trim(),
            Birthday = request.Birthday,
            Emails = email is null ? [] : [new Email(email)]
        };
        SubaccountLinkEndpoints.ClearInvitation(db, primaryUser);
        db.Users.Add(user);
        var userId = db.GetKey(user);
        db.Subaccounts.Add(new Subaccount(primaryUser, user, request.IsChild));
        HashPin(request.Pin.ToOption())
            .ForEach(childPin => db.UserSwitchPins.Add(new UserSwitchPin(user, childPin)));
        try
        {
            await db.SaveChangesAsync(http.RequestAborted);
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolation.Matches(exception, "PK_UserSwitchPins", "UserSwitchPins.UserId"))
        {
            return Results.Conflict();
        }
        await roles.AssignBuiltIn(userId, BuiltInAccess.Users, http.RequestAborted);
        return Results.Created($"/profile/subaccounts/{userId}", new { UserId = userId });
    }

    [Authorize, IgnoreETag]
    public static async Task<IResult> Update(Guid userId, UpdateRequest request, HttpContext http,
        ISessionQueries sessions, AbstractCoreContext db, TimeProvider clock)
    {
        var family = await FindFamily(http, sessions, db);
        if (family.IsNone())
        {
            return Results.Forbid();
        }
        var current = family.Match(() => throw new InvalidOperationException(), value => value);
        if (!current.CanManageChildren)
        {
            return Results.Forbid();
        }
        if ((request.ClearPin && request.Pin is not null) || request.Birthday > DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime))
        {
            return Results.BadRequest();
        }
        var target = (await (from link in db.ActiveSubaccounts()
                            join user in ActiveUsers(db) on EF.Property<Guid>(link, "UserId") equals EF.Property<Guid>(user, "Id")
                            where EF.Property<Guid>(link, "PrimaryUserId") == current.PrimaryUserId && EF.Property<Guid>(link, "UserId") == userId
                            select new { Link = link, User = user }).SingleOrDefaultAsync(http.RequestAborted)).ToOption();
        if (target.IsNone())
        {
            return Results.NotFound();
        }
        var currentTarget = target.Match(() => throw new InvalidOperationException(), value => value);
        if (!current.IsPrimary && (!currentTarget.Link.IsChild || !request.IsChild))
        {
            return Results.Forbid();
        }
        if (currentTarget.Link.IsChild && !request.IsChild
            && await db.ActiveSubaccounts().AnyAsync(link =>
                EF.Property<Guid>(link, "UserId") == userId
                && EF.Property<Guid>(link, "PrimaryUserId") != current.PrimaryUserId, http.RequestAborted))
        {
            return Results.Conflict();
        }
        if (request.ClearPin || !string.IsNullOrEmpty(request.Pin))
        {
            if (!await VerifyProof(request.Proof.ToOption(), current, userId,
                    request.ClearPin ? PinProofOperation.Remove : PinProofOperation.Change, db, http))
            {
                return Results.Forbid();
            }
            await ApplyPin(userId, request.Pin.ToOption(), currentTarget.User, db, http.RequestAborted);
        }
        db.Entry(currentTarget.User).Property(u => u.DisplayName).CurrentValue = request.DisplayName.Trim();
        db.Entry(currentTarget.User).Property(u => u.Birthday).CurrentValue = request.Birthday;
        if (currentTarget.Link.IsChild != request.IsChild)
        {
            db.AppendSubaccountVersion(currentTarget.Link, isChild: Some(request.IsChild));
        }
        return await SavePinChanges(db, http);
    }

    internal static async Task<Option<Guid>> GetPinManager(Guid targetId, HttpContext http, ISessionQueries sessions, AbstractCoreContext db)
    {
        var family = await FindFamily(http, sessions, db);
        if (family.IsNone())
        {
            return None;
        }
        var current = family.Match(() => throw new InvalidOperationException(), value => value);
        return current.CanManageChildren && await ManagedUsers(db, current, targetId).AnyAsync(http.RequestAborted)
            ? Some(current.Current.UserId)
            : None;
    }

    private static IQueryable<HumanUser> ManagedUsers(AbstractCoreContext db, FamilySession family, Guid targetId) =>
        ActiveUsers(db).Where(user => EF.Property<Guid>(user, "Id") == targetId && (family.Current.UserId == targetId ||
            db.ActiveSubaccounts().Any(link => EF.Property<Guid>(link, "PrimaryUserId") == family.PrimaryUserId
                && EF.Property<Guid>(link, "UserId") == targetId && (family.IsPrimary || link.IsChild))));

    [Authorize, IgnoreETag]
    public static async Task<IResult> ChangePin(Guid userId, PinRequest request, HttpContext http, ISessionQueries sessions, AbstractCoreContext db)
    {
        var family = await FindFamily(http, sessions, db);
        if (family.IsNone())
        {
            return Results.Forbid();
        }
        var current = family.Match(() => throw new InvalidOperationException(), value => value);
        if (!current.CanManageChildren && (!current.IsLinked || current.Current.UserId != userId))
        {
            return Results.Forbid();
        }
        if (request.ClearPin ? request.Pin is not null : string.IsNullOrEmpty(request.Pin))
        {
            return Results.BadRequest();
        }
        var target = (await (current.CanManageChildren
            ? ManagedUsers(db, current, userId)
            : ActiveUsers(db).Where(user => EF.Property<Guid>(user, "Id") == userId)).SingleOrDefaultAsync(http.RequestAborted)).ToOption();
        if (target.IsNone())
        {
            return Results.NotFound();
        }
        var targetUser = target.Match(() => throw new InvalidOperationException(), value => value);
        if (current.IsLinked && current.Current.UserId == userId && request.Proof is null && !request.ClearPin)
        {
            if (await PinsFor(db, userId).AnyAsync(http.RequestAborted))
            {
                return Results.Forbid();
            }
            await ApplyPin(userId, request.Pin.ToOption(), targetUser, db, http.RequestAborted);
            return await SavePinChanges(db, http);
        }
        if (!await VerifyProof(request.Proof.ToOption(), current, userId,
                request.ClearPin ? PinProofOperation.Remove : PinProofOperation.Change, db, http))
        {
            return Results.Forbid();
        }
        await ApplyPin(userId, request.Pin.ToOption(), targetUser, db, http.RequestAborted);
        return await SavePinChanges(db, http);
    }

    private static async Task<bool> VerifyProof(
        Option<PinProof> proof, FamilySession family, Guid targetId, PinProofOperation operation,
        AbstractCoreContext db, HttpContext http)
    {
        var pinProof = proof.Bind(value => value switch
        {
            { CurrentPin: { Length: > 0 } pin, PrimaryPin: null, Password: null, MagicToken: null }
                when family.IsPrimary || targetId == family.Current.UserId => Some((UserId: targetId, Pin: pin)),
            { PrimaryPin: { Length: > 0 } pin, CurrentPin: null, Password: null, MagicToken: null }
                when family.CanManageChildren && targetId != family.Current.UserId
                    && operation is PinProofOperation.Change or PinProofOperation.Remove =>
                Some((UserId: family.Current.UserId, Pin: pin)),
            _ => None
        });

        return await pinProof.Match(
            () => VerifyOtherProof(proof, family, targetId, operation, db, http),
            async credential =>
            {
                var hash = (await PinsFor(db, credential.UserId).SingleOrDefaultAsync(http.RequestAborted)).ToOption();
                return hash.Map(pin => PasswordHash.CreateFromExisting(pin.PinHash.ToString()).Verify(credential.Pin))
                    .GetOrElse(false);
            });
    }

    private static async Task<bool> VerifyOtherProof(
        Option<PinProof> proof, FamilySession family, Guid targetId, PinProofOperation operation,
        AbstractCoreContext db, HttpContext http)
    {
        var adultSelfSetup = family.IsFamilyAdult && !family.IsLinked && targetId == family.Current.UserId
            && operation == PinProofOperation.Change
            && !await PinsFor(db, targetId).AnyAsync(http.RequestAborted);
        if (!family.CanManageChildren || (!family.IsPrimary && targetId == family.Current.UserId
            && operation != PinProofOperation.Create && !adultSelfSetup))
        {
            return false;
        }
        var password = proof.Bind(value => value switch
        {
            { Password: { Length: > 0 } password, CurrentPin: null, MagicToken: null, PrimaryPin: null } => Some(password),
            _ => None
        });
        return await password.Match(
            () => VerifyMagicProof(proof, family, targetId, operation, http),
            async passwordValue =>
            {
                if (!http.RequestServices.GetRequiredService<IOptionsSnapshot<AccountsConfiguration>>().Value.Password)
                {
                    return false;
                }
                var hash = (await db.Passwords.Where(record => record.IsActive && EF.Property<Guid>(record, "UserId") == family.Current.UserId)
                    .Select(record => record.Value).FirstOrDefaultAsync(http.RequestAborted)).ToOption();
                return hash.Map(value => PasswordHash.CreateFromExisting(value).Verify(passwordValue)).GetOrElse(false);
            });
    }

    private static Task<bool> VerifyMagicProof(
        Option<PinProof> proof, FamilySession family, Guid targetId, PinProofOperation operation, HttpContext http)
    {
        var token = proof.Bind(value => value switch
        {
            { MagicToken: { Length: > 0 } token, CurrentPin: null, Password: null, PrimaryPin: null } => Some(token),
            _ => None
        });
        return token.Match(
            () => Task.FromResult(false),
            value => PinMagicProof.Consume(value, family.Current.UserId, targetId, operation, http));
    }

    private static async Task ApplyPin(Guid userId, Option<string> pin, HumanUser user, AbstractCoreContext db, CancellationToken cancellationToken)
    {
        var credential = (await PinsFor(db, userId).SingleOrDefaultAsync(cancellationToken)).ToOption();
        var hash = HashPin(pin);
        if (hash.IsNone())
        {
            credential.ForEach(existing => db.UserSwitchPins.Remove(existing));
            return;
        }

        var value = hash.Match(() => throw new InvalidOperationException(), current => current);
        if (credential.IsNone())
        {
            using (db.SoftDelete.IncludeDeleted())
            {
                var deleted = (await PinsFor(db, userId).SingleOrDefaultAsync(cancellationToken)).ToOption();
                if (deleted.IsNone())
                {
                    db.UserSwitchPins.Add(new UserSwitchPin(user, value));
                }
                else
                {
                    var existing = deleted.Match(() => throw new InvalidOperationException(), current => current);
                    db.Restores.Mark(existing);
                    db.Entry(existing).Property(record => record.PinHash).CurrentValue = value;
                }
            }
            return;
        }

        var current = credential.Match(() => throw new InvalidOperationException(), existing => existing);
        db.Entry(current).Property(record => record.PinHash).CurrentValue = value;
    }

    private static async Task<IResult> SavePinChanges(AbstractCoreContext db, HttpContext http)
    {
        try
        {
            await db.SaveChangesAsync(http.RequestAborted);
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolation.Matches(exception, "PK_UserSwitchPins", "UserSwitchPins.UserId"))
        {
            return Results.Conflict();
        }
        return Results.NoContent();
    }

    [Authorize, IgnoreETag]
    public static async Task<IResult> Switch(Guid userId, SwitchRequest request, HttpContext http,
        ISessionQueries sessions, AbstractCoreContext db, UserManager<ApplicationUser> users,
        IOptions<SecurityConfiguration> security, ISessionCommands commands, IWallOfShameQueries bans,
        TimeProvider clock, ILogger<SubaccountEndpoints> logger)
    {
        var family = await FindFamily(http, sessions, db);
        if (family.IsNone())
        {
            return Results.Forbid();
        }
        var current = family.Match(() => throw new InvalidOperationException(), value => value);
        if (current.Current.UserId == userId)
        {
            return Results.Forbid();
        }
        if (!await current.SwitchProfiles(db).AnyAsync(user => EF.Property<Guid>(user, "Id") == userId, http.RequestAborted))
        {
            return Results.NotFound();
        }
        var credential = (await PinsFor(db, userId).AsNoTracking().SingleOrDefaultAsync(http.RequestAborted)).ToOption();
        var isChild = await db.ActiveSubaccounts().AnyAsync(link => EF.Property<Guid>(link, "PrimaryUserId") == current.PrimaryUserId
            && EF.Property<Guid>(link, "UserId") == userId && link.IsChild, http.RequestAborted);
        var canSwitch = credential.Match(
            () => current.IsPrimary || current.IsFamilyAdult && isChild,
            pin => !string.IsNullOrEmpty(request.Pin)
                && PasswordHash.CreateFromExisting(pin.PinHash.ToString()).Verify(request.Pin));
        if (!canSwitch)
        {
            return Results.Forbid();
        }

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Results.NotFound();
        }
        var now = clock.GetUtcNow();
        return await security.Value.Jwt.Match(
            () => Task.FromResult<IResult>(Results.InternalServerError()),
            async settings =>
            {
                var managerId = current.Current.FamilyManagerUserId;
                if (current.Scope.FromLinkedProfile && managerId == None && current.IsFamilyAdult)
                {
                    managerId = current.PrimaryUserId;
                }
                if (current.Scope.FromLinkedProfile
                    && await db.ActiveSubaccounts().AnyAsync(link => EF.Property<Guid>(link, "PrimaryUserId") == userId
                        && EF.Property<Guid>(link, "UserId") == current.Scope.AnchorId, http.RequestAborted))
                {
                    managerId = userId;
                }
                var response = await SignInEndpoints.StartSession(user, settings, false, commands, bans, now, http,
                    logger, None, familyPrimaryUserId: current.Scope.AnchorId, familyManagerUserId: managerId);
                if (response is IValueHttpResult { Value: SignInEndpoints.SignInResponse })
                {
                    await commands.InvalidateSession(current.Current.SessionId, current.Current.UserId, now, http.RequestAborted);
                }
                return response;
            });
    }

    private static IQueryable<HumanUser> ActiveUsers(AbstractCoreContext db) =>
        db.Users.InDeletionState(db, AbstractCoreContext.DeletionRecorded, DeletionState.Active);

    private static IQueryable<UserSwitchPin> PinsFor(AbstractCoreContext db, Guid userId) =>
        db.UserSwitchPins.Where(pin => EF.Property<Guid>(pin, "UserId") == userId);

    private static Option<PinHash> HashPin(Option<string> pin) =>
        pin.Where(value => value.Length > 0).Map(value => new PinHash(PasswordHash.Create(value).ToString()));

    private static async Task<Option<FamilySession>> FindFamily(HttpContext http, ISessionQueries sessions, AbstractCoreContext db)
    {
        http.Response.Headers.CacheControl = "no-store";
        var sessionOption = await http.FindCurrentSession(sessions);
        if (sessionOption.IsNone())
        {
            return None;
        }
        var session = sessionOption.Match(() => throw new InvalidOperationException(), value => value);
        if (session.IsImpersonated)
        {
            return None;
        }
        var linked = await SubaccountSwitchScope.IsLinked(db, session.UserId, http.RequestAborted);
        var anchorId = session.FamilyPrimaryUserId.GetOrElse(session.UserId);
        var fromLinkedProfile = anchorId == session.UserId
            ? linked
            : await SubaccountSwitchScope.IsLinked(db, anchorId, http.RequestAborted);
        var scope = new SubaccountSwitchScope(anchorId, fromLinkedProfile);
        var managerId = session.FamilyManagerUserId.ToNullable();
        if (managerId is { } manager
            && (!fromLinkedProfile || !await db.ActiveSubaccounts().AnyAsync(link =>
                EF.Property<Guid>(link, "PrimaryUserId") == manager && EF.Property<Guid>(link, "UserId") == anchorId,
                http.RequestAborted)))
        {
            return None;
        }
        var authorizedScope = managerId is { } effectiveManager ? new SubaccountSwitchScope(effectiveManager, false) : scope;
        if (anchorId != session.UserId
            && !await authorizedScope.Profiles(db).AnyAsync(user => EF.Property<Guid>(user, "Id") == session.UserId, http.RequestAborted))
        {
            return None;
        }
        var isFamilyAdult = session.FamilyPrimaryUserId != None && (
            managerId is { } familyManager && session.UserId != anchorId
                && (session.UserId == familyManager || await db.ActiveSubaccounts().AnyAsync(link =>
                    EF.Property<Guid>(link, "PrimaryUserId") == familyManager
                    && EF.Property<Guid>(link, "UserId") == session.UserId && !link.IsChild, http.RequestAborted))
            || managerId is null && (
            fromLinkedProfile && anchorId != session.UserId && !linked
            || !fromLinkedProfile && anchorId != session.UserId
                && await db.ActiveSubaccounts().AnyAsync(link => EF.Property<Guid>(link, "PrimaryUserId") == anchorId
                    && EF.Property<Guid>(link, "UserId") == session.UserId && !link.IsChild, http.RequestAborted)));
        var primaryId = managerId ?? (isFamilyAdult && fromLinkedProfile
            ? session.UserId
            : fromLinkedProfile && linked
            ? await db.ActiveSubaccounts().Where(link => EF.Property<Guid>(link, "UserId") == session.UserId)
                .OrderBy(link => EF.Property<Guid>(link, "PrimaryUserId"))
                .Select(link => (Guid?)EF.Property<Guid>(link, "PrimaryUserId")).FirstOrDefaultAsync(http.RequestAborted) ?? anchorId
            : anchorId);
        return Some(new FamilySession(session, scope, primaryId, linked, isFamilyAdult));
    }

    internal sealed record FamilyManager(Guid PrimaryUserId, bool IsPrimary, Guid ActorId, Guid SessionId, bool IsSwitched);

    internal static async Task<Option<FamilyManager>> GetFamilyManager(HttpContext http, ISessionQueries sessions, AbstractCoreContext db,
        bool allowSwitchedPrimary)
    {
        var family = await FindFamily(http, sessions, db);
        if (family.IsNone())
        {
            return None;
        }
        var current = family.Match(() => throw new InvalidOperationException(), value => value);
        return current.CanManageChildren
            && (current.IsFamilyAdult || current.Current.FamilyPrimaryUserId == None || allowSwitchedPrimary)
            ? Some(new FamilyManager(current.PrimaryUserId, current.IsPrimary, current.Current.UserId, current.Current.SessionId,
                current.Current.FamilyPrimaryUserId != None))
            : None;
    }
}
