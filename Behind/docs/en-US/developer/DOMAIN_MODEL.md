# Domain Model Design

## Operator domain foundation

`Behind.Operator.Common` contains the host-neutral capability/value types, context,
addresses, policies, and executor/authorization contracts. It references only
`Behind.Common`, so contributors do not need Domain or Web API dependencies.
`OperatorNodeExecution.Node` is an `OperatorExecutionNode` identity/name/capability
summary; adapters receive resolved inputs, not Domain graph binding definitions.

Secret fixtures contain references rather than credentials. The standard web
host stores their protected values and uses them during authorized execution.

`Behind.Operator.Domain` is a host-independent, in-memory domain layer that references
`Behind.Operator.Common` and `Behind.Common`. `OperatorGraph` holds a versioned graph identity, immutable
nodes, dependencies, fixtures, triggers, error policy, and optional classification.
Typed values include text, text lists, numbers, booleans, dates/times, lists,
objects, and protected secret references rather than resolved credentials.

`OperatorDataModel` defines typed fields and a composite identifier. Its keyed
fingerprints canonicalize field and object ordering, preserve value types and
list order, and distinguish record identity from data changes. The model
revision alone does not change a fingerprint. Encrypted record revisions and
durable per-model fingerprint keys are stored in the shared database. Graph
mappings, record management and reports are not yet implemented.
The fingerprint key must be securely generated, stable and shared between
hosts; changing it requires reindexing. Fingerprinting is not encryption.
`OperatorPayloadProtection` and `OperatorRunSnapshotProtection` protect new run
snapshots using certificate-gated, identity-bound encryption. Existing plaintext
snapshots remain unchanged. New child snapshots retain their root run and
invocation path, including repeated nested invocations. Older snapshots lack
these relationships. No report view is available.

`OperatorCapability` is a domain snapshot, not a shared module-registration contract.
Nodes pin capability keys/versions and bind inputs to literals, fixtures, or node
outputs. `OperatorGraph.Resolve` returns `Validation<OperatorExecutionPlan>` after
checking versions, host support, ports, stage dependencies, and cycles. Its supplied
catalog is trusted to contain installed/enabled capabilities; it does not execute
queries or enforce live user permissions.

`OperatorRun` pins a graph revision and authorized identity, captures a UTC clock,
and progresses through resolution, collection, execution, and optional classification.
Stage/outcome changes return new records. Skipped errors require diagnostics and
cannot carry fabricated outputs; final runs remain degraded after skipped/failed
nodes. Classification reports distinguish passed, ignored, missing, and extra items
from rule violations and execution failures.

The database projects persist graph maps/runs through `OperatorGraphRecord` and
`OperatorRunRecord`, retaining pinned identities and typed payloads. Graph maps
reference reusable entity records and pinned child graph revisions. Publication/
state snapshots use observed-version checks, audited deletion, and exact graph
references without moving the execution engine into persistence. The web host
exposes graph-map management and validation endpoints; execution hosting and
automatic checkpoints remain planned.

`OperatorGraph.Subgraphs` contains `OperatorSubgraphInvocation` records with a
versioned `ChildGraphId`, parent-to-child input bindings, optional output aliases,
and an error policy. Graphs declare public `Inputs` and `Outputs` and remain usable
independently. `OperatorEntityInput` addresses nested graph inputs/outputs, fixtures,
or node inputs/results through an `OperatorEntityReference` invocation path.
`OperatorNodeReuse` creates independent instances of referenced node definitions
with inherited contextual inputs and optional overrides, including reused definitions.

The resolver accepts child graph revisions, rejects recursive invocation and
reference/dataflow cycles, and validates cross-scope types and stage boundaries.
Plans retain child hierarchies in `Steps`; `ExecutionOrder` and `Dependencies`
contain the complete invocation-scoped node order and dataflow. Local `Nodes`
alone are not a composed execution order.

`OperatorExecutionEngine` executes the composed plan through host-supplied adapters.
It checks authorization before admission and each call, preserves root/child run
scopes and UTC clocks, validates outputs, propagates skip/stop and cancellation,
and computes optional classification without conflating comparison failure with
execution failure. Required dependencies block consumers; optional inputs can be
absent. It does not provide retries, durable ownership, or provider implementations.

`OperatorGraphDocument` serializes/imports an internal self-contained resolved
root plus transitive child revisions using its versioned JSON Schemas and
discoverable TypeDescriptor conversion. Layout-free bundles use 1.0.0; bundles
with layout use 1.1.0. This remains a domain/report contract, not the persisted
graph format. See [the current contract](../specs/operator-graph-1.1.0.md).
See [Operator architecture](../../../src/Operator/ARCHITECTURE.md).

## In-app notifications

`ModuleNotification` describes an idempotent module event, localization title,
safe link and optional recipient/grant audiences. `Notification` persists it;
`NotificationReceipt` stores one user's observed-version read/archive state.
Neither stores message bodies or its own creation/update times.
`WebPushSubscription` binds an encrypted device endpoint to its human user
and registering session; `WebPushDelivery` tracks bounded delivery attempts
independently of inbox state. Visibility is live, not snapshotted authorization.
See [notification contract](../specs/notifications-1.0.0.md).

## Service users

`ServiceUser` is a separate sealed `User` subtype, like `HumanUser`, with a Guid
EF shadow key and no id property on the record. It has its own roles, grants and
restrictions, not its creator's. Credential hashes are sensitive and never API
fields. See [MCP/service-user contract](../specs/mcp-service-users-1.1.0.md).

## Private conversations and user reports

Private content and mailbox/block state are separate immutable versioned records. Reading or deleting affects only the current user's mailbox. User and role recipients may be hidden; hidden identities and private replies must be excluded before projection, counting and paging. A system reply is private to its author, original sender and dedicated moderators. Group membership can change without rewriting history.

`UserReport` associates a reporter with a private report conversation, up to twenty reported users, a reason, an authorized evidence snapshot and a versioned decision. Source authors are resolved server-side even for anonymous content. `ReportEmailDelivery` retains the original email destination, body and delivery status. Sensitive fields are masked in raw editing and auditing; timestamps come from audit entries.

`PrivateMessageEmailDelivery` snapshots a confirmed recipient address, message/conversation references, delivery state and attempt count. It never stores message text. New messages stage notifications in the same transaction; visible user/role recipients and the sender are selected according to actual reply visibility, excluding authors, built-in users and departed participants.

## Contact domain

Contact forms define a display name, description, private recipient address, fixed subject choices or a visitor-entered subject, and optional additional field definitions. Soft-deleted forms are unavailable publicly. Visitors always provide name, email and message. Field keys, text/textarea/email types, required flags, maximum lengths and subjects are validated by the server, not trusted from the browser.

Contact requests are immutable versioned inbox entities, not public content. They preserve submitted data and the original form/destination snapshot, an explicit delivery state and shared read state with an administrator reference. Creation and last modification times come from auditing; entities do not have their own timestamp columns. Public endpoints return form schemas and acceptance/delivery status, never stored private request data.

Modules read original creation times through Common.Database `IModuleCreationOrder.CreatedAtAsync`, backed by Core auditing; a missing audit entry is represented as null.

The installed module catalog determines which module entities belong to a flattened EF model. `IModuleModelContext` exposes that catalog to `ModuleModelCacheKeyFactory`; model caching preserves this domain boundary rather than reusing models from other module selections.

## Content locale semantics

A content locale is optional visibility metadata. Content without a locale is shared by every selected locale; a request without a selected locale sees only content without a locale. Locale-assigned content is visible only in its selected locale, alongside shared content. This lets sites localize only the content that differs rather than duplicate shared content. Changing interface language alone does not reassign content. Slugs identify sites and route aliases within a locale, while shared slugs are reserved across locales. Authorization, publication, scheduling, age restrictions and deletion still apply in addition to locale visibility.

`ContentLocale` is a versioned assignment to an entity's logical key. A null assignment makes a root unlocalized; an owned child without its own assignment inherits the parent's effective locale. `SiteLayout.Locale` selects the layout's content locale, and `LayoutWidget.ShowLocaleSwitch` enables the optional header control.

`ContentRestriction` assigns a numeric minimum age to a content entity, not an option ID. New positive ages are selected from versioned `ContentAgeOption` records with an editable display name; zero means unrestricted. Renaming or removing an option preserves existing numeric restrictions.

## Layout configuration model

`LayoutConfiguration` contains a revision, default layout id, layouts and route assignments. `SiteLayout` contains named grid sections and a deletion flag; `LayoutSection` defines 1–12 rows and columns and a `Width` (`"site"`, the default, `"wide"` or `"full"`; stored layouts without it load as `"site"`, any other value is invalid). Its `Overlap` moves it upward by 0–2000 pixels relative to the preceding section, and `Layer` (-100–100) controls section stacking. Each `LayoutWidget` has a unique placement id, catalog type, title, 1-based position, row/column spans, its own `Layer` (-100–100) and type-specific settings (menu name, custom content/editor, item limit). Widgets must fit within the grid but may overlap; every layout must contain exactly one `core.content`. Missing overlap and layer fields default to zero. Exact routes beat equally specific prefix patterns; the longest matching route wins. Assignments may only reference active layouts. Custom HTML is sanitized on save and read.

`ModuleWidget` descriptors are Common integration metadata, not domain entities. Only installed modules contribute widget choices; missing module widgets must not execute arbitrary frontend code. Layout configuration does not create versioned database entities.

`LayoutConfiguration.SchemaVersion` is 1 for full-page layouts. Versionless files and schema 0 are upgraded on read with optional `core.header` and `core.footer` widgets surrounding the existing sections; revision, assignments and deletion state are retained. The formerly ignored first-section overlap becomes zero. Current layouts support up to 22 sections so all 20 legacy sections fit alongside the added chrome. Explicit schema-1 layouts may omit both chrome widgets; exactly one `core.content` remains required. Section and widget `CssClass` default to empty and accept at most 500 characters of space-separated ASCII class identifiers (`[-_a-zA-Z][-_a-zA-Z0-9]*`). These are wrapper classes, not HTML sanitizer exceptions.

`LayoutWidget.Borderless`, `NoMargin` and `NoPadding` are independent booleans, defaulting to false when omitted. They style only the placement frame via `behind-layout-cell-borderless`, `behind-layout-cell-no-margin` and `behind-layout-cell-no-padding`; nested content and section gaps are not reset. No schema upgrade is required.

`LayoutWidget.HamburgerPosition` accepts `"default"` (the default, preserving the site's markup), `"left"` or `"right"`. Header mounts apply `data-hamburger-position` to their root; fixed-shell mounts reset it to default. It affects only header navigation toggles and leaves responsive breakpoints unchanged.

`SiteLayout.Badges` defaults to an empty list (at most 20). `LayoutBadge` has a unique placement `Id`, required `Text` (1–200 nonblank characters; also image alt text), optional `Image` (`/layouts/images/{guid}`), optional safe `Link` (the carousel link policy, additionally excluding control characters and backslashes), `Position` (`top-left`, `top-right`, `bottom-left`, `bottom-right`) and `Width` (40–600 pixels, default 180). Badges are configuration, not entities. They render as an absolute overlay within the layout's stacking context, above grid sections and menus; badges in one corner stack in list order and scroll with the page. Management/restricted routes never mount the overlay.

## Scheduled site messages

`Message(VersionedKey<Guid> Id, Name, Title, Content, Level, StartsAt?, EndsAt?)` is a versioned site notice, separate from chat. Levels are `Info`, `Success`, `Warning` and `Danger`; title is optional and content is sanitized rich HTML. The live interval includes its start and excludes its end; either bound may be absent. Saves insert versions and deletion/restoration uses audit state. `core.message` widgets reference the logical key through `LayoutWidget.Message`; each placement selects one message and a layout may have several placements. Browser dismissal is scoped to the message key and version.

## Schedules and runs

A `Schedule` holds a name, a validated `CronExpression` (five UTC fields: minute, hour, day of month, month, day of week; lists, ranges, steps, `*`, month and weekday names), the action key, string parameters, an enabled flag, a `ScheduleNotification` (Never, Always, Success, Failure) and participants (`Role`, `User` or `Email`). A `ScheduleRun` snapshots the schedule name and action, and records the scheduled minute, start and finish times, `Running`/`Succeeded`/`Failed` status, summary, optional result link and email delivery outcome. An `IScheduledAction` publishes a descriptor (key, name localization key, parameters of kind `Text`, `Choice`, `Template` or `Number` with optional default, placeholders and numeric bounds), lists choice options, validates parameters with a reason key, and runs to a `ScheduledActionResult` (success, summary, optional hash-route link). The Session cleanup action has one optional `Number` parameter, `invalidatedAgeDays` (1 to `MaxSessionCleanupAgeDays`, default 30, or `MaxSessionCleanupAgeDays` when that is lower); a run deletes sessions invalidated before `ScheduledFor - invalidatedAgeDays`.

## Chat messages

`ChatMessage(VersionedKey<Guid> Id, AuthorId, Text, ReplyToId?)` stores plain text (1–1,000 characters) as immutable versions. Creation and last edit times come from the audit log; no timestamp columns are stored. Authors can add versions only before creation plus five minutes, regardless of earlier edits. The expected version prevents lost updates. Messages appear immediately. Guests can read; signed-in users require `Chat.Read` and additionally `Chat.Write` to post, reply or edit. `Chat.Delete` removes one's own messages; `Chat.Manage` moderates any message. Removal is audited and soft deletes every version. Replies reference the logical message key and show the latest visible parent, or an unavailable placeholder after removal. Profile labels and pictures reuse `IModuleUsers`.

Scoped VFS metadata exposes the logical file id, latest version, filename, content type and length; its type and parent must match the requested scope.

## Forum domain

- `ForumBoard(Name, Description, Moderation?)`: an optional moderation override for a board.
- `ForumPost(BoardId, TopicId?, AuthorId, Title, Body, State)`: a topic when `TopicId` is null, otherwise a reply to a published topic in the same board. Bodies are plain text and are rendered with text bindings, never HTML.
- `ForumUserModeration(UserId, Moderation)`: versioned user override, keyed by the user id to ensure one rule per user.
- `PublicationState`: `Published`, `Pending`, `Rejected`. Public reads select the latest version before testing publication state and also require an active board and published parent topic.
- `ForumSettings`: defaults to `Post`; optional enabled user override wins over optional enabled board override, then the global mode. Only new submissions are affected; existing pending messages still need review.
- Each subaccount has its own user ID, roles, profile and birthday. The primary user owns a single level of linked accounts. A missing email address is valid for a linked user.
- `HumanUser.ProfilePictureId`: optional Core VFS image reference; `IModuleUsers` shares public labels and picture ids. Labels use the trimmed display name plus a stable short UUID-derived tag, or `user#tag` when blank; email addresses are never label fallbacks.
- `HumanUser.Birthday` is optional and private; missing birthdays deny access to age-restricted content when global enforcement is enabled (disabled by default). `HideEmail` defaults to true; only an explicit opt-in shares the primary email on the public profile.

This document explains the domain model structure, entity design patterns, and domain-driven design principles used in the Behind project.

## Domain-Driven Design (DDD)

Behind follows **Domain-Driven Design** principles with clear boundaries between domain logic and technical concerns.

### Key DDD Concepts

1. **Ubiquitous Language** - Terms shared between domain experts and developers
2. **Bounded Contexts** - Isolated business domains with their own models
3. **Aggregates** - Clusters of related entities with consistency boundaries
4. **Value Objects** - Immutable objects without identity
5. **Entity** - Objects with unique identity
6. **Root** - Entry point to aggregate, manages consistency

## Domain Layer Structure

```
Behind.Core.Domain/
├── User.cs                 # User aggregate root
├── Role.cs                 # Role aggregate root
├── Grant.cs                # Grant value object
├── Email.cs                # Email value object
├── Session.cs              # Session entity
├── AccessToken.cs          # Token value object
├── RefreshToken.cs         # Token value object
├── AuditLogEntry.cs        # Audit value object
├── DomainConstants.cs      # Domain-wide constants
├── UserContext.cs          # Current user context
├── SystemContext.cs        # System execution context
├── Password.cs             # Password value object
├── Site.cs                 # Site version record (VersionedKey id, draft / published)
├── SiteSection.cs          # Site section record (theme, title, content, picture settings) and its theme / picture position enums
├── News.cs                 # News, news category and news comment records
├── Article.cs              # Article and article category records
├── Gallery.cs              # Gallery and gallery item records
├── Carousel.cs             # Site carousel and carousel slide records (CarouselExtensions: interval and link validation)
├── Download.cs             # Download folder and download (uploaded file) records
├── DownloadExtensions.cs   # The display name of a download, defaulting to the file name
├── VfsFile.cs              # Metadata of an uploaded file of the virtual file system
├── VfsFileExtensions.cs    # File name sanitising and the storage key of a file
├── Menu.cs                 # Menu and menu item records, the target and kind enums
├── BuiltInMenus.cs         # The built-in main menu with its tabs and user menu items
├── MenuUrlExtensions.cs    # Which menu item URLs are safe (relative, http, https, mailto, tel)
├── MenuVisibilityExtensions.cs # Role based visibility of menu items
├── RouteAlias.cs           # The route alias record (short route and target route)
├── AccessSettings.cs        # The singleton access settings (restriction page and sign-up moderation)
├── AccessSettingsExtensions.cs # Whether the restriction applies to a user's access
├── RouteTargetExtensions.cs # Which route alias targets are valid (internal #/ routes)
└── Reason.cs              # Business reason value object
```

## Core Aggregates

### 1. User Aggregate

**Aggregate Root**: Abstract record `User`

**Responsibility**: Manage user identity, roles, and permissions.

**Structure**:

```csharp
public abstract record User(Option<IEnumerable<Role>> Roles)
{
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public string ConcurrencyToken { get; init; }

    public bool HasPermission(Grant grant) =>
        Roles.Match(
            () => false,
            roles => roles.Any(r => r.HasPermission(grant))
        );

    public bool HasRole(Role role) =>
        Roles.Match(
            () => false,
            roles => roles.Contains(role)
        );
}
```

**Concrete User Types** (Discriminated Union):

```csharp
public sealed record HumanUser : User
{
    public IEnumerable<Email> Emails { get; init; }
    public string DisplayName { get; init; }

    public HumanUser(
        string displayName,
        IEnumerable<Email> emails,
        Option<IEnumerable<Role>> roles) : base(roles)
    {
        DisplayName = displayName;
        var emailList = emails.ToList();

        if (emailList.Count == 0)
            throw new ArgumentException("HumanUser must have at least one email", nameof(emails));

        Emails = emailList;
    }
}

public sealed record SystemUser(
    Option<IEnumerable<Role>> Roles) : User(Roles);

public sealed record GuestUser(
    Option<IEnumerable<Role>> Roles) : User(Roles);

public sealed record BannedUser() : User(None);
```

**Why Multiple Types**:
- Type safety - Compiler prevents invalid operations
- Clear domain semantics - SystemUser vs HumanUser is explicit
- Easy querying - `user is SystemUser` is clear intent
- Pattern matching - Exhaustive type checking

**Operations on User**:

```csharp
extension(User)
{
    public Validation<User> AddRole(Role role)
    {
        return Roles.Match(
            () => Valid(this with { Roles = Some(new[] { role }) }),
            existing => existing.Contains(role)
                ? Invalid(new Error("ROLE_EXISTS", "User already has this role"))
                : Valid(this with { Roles = Some(existing.Append(role)) })
        );
    }

    public Validation<User> RemoveRole(Role role)
    {
        return Roles.Match(
            () => Invalid(new Error("NO_ROLES", "User has no roles")),
            existing => !existing.Contains(role)
                ? Invalid(new Error("ROLE_NOT_FOUND", "User doesn't have this role"))
                : Valid(this with
                {
                    Roles = existing.Count() == 1
                        ? None
                        : Some(existing.Where(r => r != role))
                })
        );
    }

    public Validation<HumanUser> AddEmail(Email email)
    {
        return this is not HumanUser human
            ? Invalid(new Error("NOT_HUMAN", "Only HumanUsers can have emails"))
            : human.Emails.Contains(email)
                ? Invalid(new Error("EMAIL_EXISTS", "Email already assigned"))
                : Valid(human with { Emails = human.Emails.Append(email) });
    }
}
```

### 2. Role Aggregate

**Aggregate Root**: Abstract record `Role`

**Responsibility**: Define user roles and their associated permissions/grants.

**Structure**:

```csharp
public abstract record Role(string Name, Option<IEnumerable<Grant>> Grants)
{
    public Guid Id { get; init; }

    public bool HasPermission(Grant grant) =>
        Grants.Match(
            () => false,
            grants => grants.Contains(grant)
        );
}

public sealed record UserRole(
    string Name,
    Option<IEnumerable<Grant>> Grants) : Role(Name, Grants);

public sealed record SystemRole(
    Option<IEnumerable<Grant>> Grants) : Role(DomainConstants.System, Grants);
```

**Role Hierarchy**:

- **SystemRole** - Special role for system operations
  - Has elevated permissions
  - Cannot be assigned to users normally
  - Reserved for internal use

- **UserRole** - Regular user-assignable roles
  - Admin, Moderator, Member, etc.
  - Composable permissions
  - User-managed

**Operations on Role**:

```csharp
extension(Role)
{
    public Validation<Role> AddGrant(Grant grant)
    {
        return Grants.Match(
            () => Valid(this with { Grants = Some(new[] { grant }) }),
            existing => existing.Contains(grant)
                ? Invalid(new Error("GRANT_EXISTS", "Grant already exists"))
                : Valid(this with { Grants = Some(existing.Append(grant)) })
        );
    }

    public Validation<Role> RemoveGrant(Grant grant)
    {
        return Grants.Match(
            () => Invalid(new Error("NO_GRANTS", "Role has no grants")),
            existing => !existing.Contains(grant)
                ? Invalid(new Error("GRANT_NOT_FOUND", "Grant not assigned"))
                : Valid(this with
                {
                    Grants = existing.Count() == 1
                        ? None
                        : Some(existing.Where(g => g != grant))
                })
        );
    }
}
```

## Value Objects

Value Objects are **immutable objects without identity**. They represent concepts, not things.

### 1. Email

```csharp
public record Email(string Value)
{
    public Email(string value) : this(
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("Email required", nameof(value))
            : value.Trim().ToLowerInvariant()
    )
    {
        if (!value.Contains("@"))
            throw new ArgumentException("Invalid email format", nameof(value));
    }

    public override string ToString() => Value;
}
```

**Characteristics**:
- Immutable - Can't change an Email, only create new ones
- No identity - Two Email("user@example.com") are identical
- Validation built-in - Invalid emails can't be created
- Domain semantics - "Email" not just "string"

### 2. Password

```csharp
public record Password(string Hash)
{
    public static Password Create(string plainPassword) =>
        new(BCrypt.HashPassword(plainPassword));

    public bool VerifyHash(string plainPassword) =>
        BCrypt.Verify(plainPassword, Hash);
}
```

**Characteristics**:
- Never stores plain password
- Hash encapsulated
- Verification method built-in
- Can't be "changed" - only replaced

### 3. Grant

```csharp
public record Grant(string Name, Option<string> Description = default);
```

**Domain Grants**:

```csharp
public static class DomainGrants
{
    public static readonly Grant ManageUsers = new("manage_users");
    public static readonly Grant ManageRoles = new("manage_roles");
    public static readonly Grant ModerateContent = new("moderate_content");
    public static readonly Grant ViewAnalytics = new("view_analytics");
}
```

### 3a. Restriction and calculated grants

```csharp
public sealed record Restriction(string Name);

public sealed record UserAccess(
    IReadOnlyList<Role> Roles,
    IReadOnlyList<string> Grants,
    IReadOnlyList<string> Restrictions);
```

A `Restriction` names a grant that must be taken away. Roles carry grants and restrictions, and users carry
direct grants and restrictions. A user's calculated grants are every role grant plus every direct grant, minus
every role restriction and every direct restriction, so a restriction always wins over a grant.

Built-in role grants are seeded once when the role (or the built-in grant) is first created, so edits made
through the Roles page persist across restarts. Editors can only raise a role or user to grants they hold
themselves, unless they hold `RawDatabase.Manage`.

Endpoints: `GET/POST /roles`, `PUT /roles/{id}/access`, `POST /roles/{id}/reset-grants` (built-in roles only),
`POST /roles/{id}/delete`,
`GET/PUT /users/{id}/access`. `GET /session` returns the calculated grants in `user.grants`.

### 4. Session-Related Value Objects

```csharp
public record AccessToken(string Value, DateTime ExpiresAt)
{
    public bool IsExpired => DateTime.UtcNow >= ExpiresAt;
}

public record RefreshToken(string Value, DateTime ExpiresAt)
{
    public bool IsExpired => DateTime.UtcNow >= ExpiresAt;
}

public record TokenNonce(string Value)
{
    public static TokenNonce Generate() =>
        new(Guid.NewGuid().ToString("N"));
}
```

### 5. Reason

```csharp
public record Reason(string Value)
{
    public Reason(string value) : this(
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("Reason required", nameof(value))
            : value.Trim()
    ) { }
}
```

**Usage**: Document "why" for audit trails.

```csharp
public record BanUserCommand(
    Guid UserId,
    Reason Reason);  // Why was user banned?

public record DeleteContentCommand(
    Guid ContentId,
    Reason Reason);  // Why was content deleted?
```

## Entities

Entities are **mutable objects with unique identity**.

### Session Entity

```csharp
public record Session
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public AccessToken AccessToken { get; init; }
    public RefreshToken? RefreshToken { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ExpiresAt { get; init; }
    public bool IsActive { get; init; }

    public bool IsExpired => ExpiresAt.HasValue && DateTime.UtcNow >= ExpiresAt;
}

extension(Session)
{
    public Validation<Session> Renew(AccessToken newToken, RefreshToken? newRefreshToken)
    {
        if (!RefreshToken?.IsExpired == true)
            return Invalid(new Error("REFRESH_EXPIRED", "Refresh token expired"));

        return Valid(this with
        {
            AccessToken = newToken,
            RefreshToken = newRefreshToken,
            ExpiresAt = newToken.ExpiresAt
        });
    }

    public Validation<Session> Invalidate()
    {
        return Valid(this with { IsActive = false });
    }
}
```

### Second factor entities

A user can protect the account with a second factor. The records are owned by a user (shadow `Id` and `UserId`), immutable and updated through the immutable repository:

```csharp
public sealed record UserTotp([property: Sensible] string Secret, bool IsConfirmed = false, long LastUsedStep = 0);

public sealed record UserPasskey(string Name, string CredentialId, string PublicKey, long SignCount = 0);

public sealed record UserRecoveryCode([property: Sensible] string Hash);
```

`UserTotp` holds the authenticator app secret (confirmed once a code of it was typed), `UserPasskey` a WebAuthn credential and `UserRecoveryCode` one of the 20 single use recovery codes (a BCrypt hash; see `RecoveryCodeExtensions` in `Behind.Core.Common`). See [Database Architecture](./DATABASE_ARCHITECTURE.md#two-factor-authentication).

## Quote (Quotes example module)

`Behind.Quotes.Domain.Quote(VersionedKey<Guid> Id, string Text, string Author)` is the entity of the example module (see `PROJECT_OVERVIEW.md`). `Text` is at most 1000 and `Author` at most 200 characters, both required. Like every versioned entity a save inserts the next version; created and updated times are read from the audit log, never stored on the quote. The module grant area is `Quotes` (`Quotes.Read`, `Quotes.Write`, `Quotes.Delete`, `Quotes.Manage`).

## Sport module

`Behind.Sport.Domain` holds the immutable records `Discipline`, `Position`, `StatType` (`StatScope`: `Player` or `Team`), `Season`, `Team` (optional `LogoId`), `Player` (position, birth date, nationality, height, weight, `Side` and biography), `PlayerSeason` (player, season, team, shirt number and the picture of that season) and `Stat` (season, stat type, subject and value), each with a `VersionedKey<Guid>` id. A player has one `PlayerSeason` per season, so different seasons can have different pictures and teams. The module grant area is `Sport` (`Sport.Read`, `Sport.Write`, `Sport.Delete`, `Sport.Manage`).

## Grants and the access catalog

The Core grant areas (`GrantArea`, `GrantAction`) and built-in roles (`BuiltInAccess`) are the Core part of the access model. Modules add grant areas through their `ModuleDescriptor`; the `AccessCatalog` (`AccessCatalog.Core` or `AccessCatalog.From(moduleCatalog)`) is the complete, immutable view that every consumer uses: the grants, restrictions and built-in roles to seed (`catalog.Grants`/`Restrictions`/`Roles`), `IsKnownGrant`, `IsDeveloperGrant`, `GrantsDeveloperAccess`, `IsValid(selection)`, `IsBuiltIn(roleId)` and `FindRole(roleId)` (the reset defaults of a built-in role include the grants of the modules). Module grant ids are deterministic (`Guid.FromName("61000000", "<Area>.<Action>")`), so every installation seeds the same ids. Never read `BuiltInAccess.Grants`, `Roles` or `GrantNames` in production code: they only describe the Core.

## Audit & Compliance

### AuditLogEntry

```csharp
public record AuditLogEntry(
    Guid Id,
    string EntityName,
    Guid EntityId,
    string Operation,  // Created, Updated, Deleted, PermissionGranted
    IReadOnlyDictionary<string, string> Changes,  // Before/After values
    Option<Guid> UserId,  // Who made the change?
    DateTime Timestamp)
{
    public AuditLogEntry(
        string entityName,
        Guid entityId,
        string operation,
        IReadOnlyDictionary<string, string> changes,
        Option<Guid> userId = default) : this(
        Id: Guid.NewGuid(),
        EntityName: entityName,
        EntityId: entityId,
        Operation: operation,
        Changes: changes,
        UserId: userId,
        Timestamp: DateTime.UtcNow)
    { }
}
```

**Usage**:

```csharp
var audit = new AuditLogEntry(
    EntityName: "User",
    EntityId: user.Id,
    Operation: "Created",
    Changes: new Dictionary<string, string>
    {
        ["Email"] = newUser.Email.Value,
        ["DisplayName"] = newUser.DisplayName
    },
    UserId: currentUser.Map(u => u.Id)
);

await auditRepository.AddAsync(audit);
```

### WallOfShameEntry

```csharp
public record WallOfShameEntry(
    Guid Id,
    Guid UserId,
    string Reason,
    DateTime CreatedAt);

extension(User)
{
    public Validation<WallOfShameEntry> Ban(Reason reason, Option<Guid> bannedById)
    {
        if (this is BannedUser)
            return Invalid(new Error("ALREADY_BANNED", "User already banned"));

        return Valid(new WallOfShameEntry(
            Id: Guid.NewGuid(),
            UserId: this.Id,
            Reason: reason.Value,
            CreatedAt: DateTime.UtcNow
        ));
    }
}
```

## Domain Events

Domain events represent something significant that happened in the domain.

```csharp
public abstract record DomainEvent
{
    public Guid EventId { get; init; }
    public DateTime OccurredAt { get; init; }
    public Option<Guid> UserId { get; init; }
}

public record UserCreatedEvent(
    Guid UserId,
    Email Email,
    Option<Guid> CreatedById = default) : DomainEvent;

public record UserBannedEvent(
    Guid UserId,
    Reason Reason,
    Option<Guid> BannedById = default) : DomainEvent;

public record RoleGrantedEvent(
    Guid UserId,
    Guid RoleId,
    Option<Guid> GrantedById = default) : DomainEvent;

public record PermissionGrantedEvent(
    Guid RoleId,
    Grant Grant,
    Option<Guid> GrantedById = default) : DomainEvent;
```

**Usage**:

```csharp
public class UserService
{
    private readonly IEventPublisher eventPublisher;
    private readonly List<DomainEvent> events = new();

    public async Task<User> CreateUserAsync(CreateUserDto dto)
    {
        var user = new HumanUser(dto.DisplayName, new[] { new Email(dto.Email) }, None);

        // Record event
        events.Add(new UserCreatedEvent(
            UserId: user.Id,
            Email: user.Emails.First(),
            CreatedById: currentUser.Map(u => u.Id)
        ));

        await repository.AddAsync(user);

        // Publish events for other services
        foreach (var @event in events)
        {
            await eventPublisher.PublishAsync(@event);
        }

        return user;
    }
}
```

## Domain Constants

Centralize domain-wide constants:

```csharp
public static class DomainConstants
{
    // System roles
    public const string System = "System";
    public const string AdminRole = "Admin";
    public const string ModeratorRole = "Moderator";
    public const string MemberRole = "Member";

    // Grant names
    public const string ManageUsersGrant = "manage_users";
    public const string ManageRolesGrant = "manage_roles";
    public const string ModerateContentGrant = "moderate_content";

    // Default IDs
    public static readonly Guid DefaultRoleId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public static readonly Guid AdminRoleId = Guid.Parse("00000000-0000-0000-0000-000000000002");

    // Limits
    public const int MaxEmailsPerUser = 5;
    public const int MaxPasswordLength = 128;
    public const int MinPasswordLength = 8;
    public const int SessionTimeoutMinutes = 30;
}
```

## Validation in Domain

Domain validation is about enforcing business rules, not syntax.

```csharp
public static class DomainValidation
{
    public static Validation<HumanUser> ValidateNewUser(
        string displayName,
        Email email,
        string plainPassword)
    {
        return (
            from displayNameValid in ValidateDisplayName(displayName)
            from passwordValid in ValidatePassword(plainPassword)
            select new HumanUser(displayNameValid, new[] { email }, None)
        );
    }

    private static Validation<string> ValidateDisplayName(string displayName)
    {
        return string.IsNullOrWhiteSpace(displayName)
            ? Invalid(new Error("DISPLAY_NAME_REQUIRED", "Display name is required"))
            : displayName.Length > 100
                ? Invalid(new Error("DISPLAY_NAME_TOO_LONG", "Display name too long"))
                : Valid(displayName.Trim());
    }

    private static Validation<Password> ValidatePassword(string plainPassword)
    {
        var errors = new List<Error>();

        if (plainPassword.Length < DomainConstants.MinPasswordLength)
            errors.Add(new Error("PASSWORD_TOO_SHORT", "Password must be at least 8 characters"));

        if (!plainPassword.Any(char.IsUpper))
            errors.Add(new Error("PASSWORD_NO_UPPER", "Password must contain uppercase letter"));

        if (!plainPassword.Any(char.IsDigit))
            errors.Add(new Error("PASSWORD_NO_DIGIT", "Password must contain digit"));

        return errors.Count > 0
            ? Invalid(errors)
            : Valid(Password.Create(plainPassword));
    }
}
```

## Entity Configuration (Database Mapping)

Value objects and entities are configured in Behind.Core.Database:

```csharp
extension(ModelBuilder)
{
    public ModelBuilder ConfigureUserAggregate(this ModelBuilder modelBuilder)
    {
        var userBuilder = modelBuilder.Entity<User>();

        userBuilder.HasDiscriminator<string>("UserType")
            .HasValue<HumanUser>(nameof(HumanUser))
            .HasValue<SystemUser>(nameof(SystemUser))
            .HasValue<GuestUser>(nameof(GuestUser))
            .HasValue<BannedUser>(nameof(BannedUser));

        userBuilder.OwnsMany(u => (u as HumanUser)!.Emails, emailBuilder =>
        {
            emailBuilder.ToJson();
            emailBuilder.HasKey("Id");
            emailBuilder.Property(e => e.Value).HasMaxLength(255);
        });

        userBuilder.HasMany(u => u.Roles)
            .WithMany()
            .UsingEntity("UserRoles");

        return modelBuilder;
    }
}
```

## Inheritance vs Composition

### Use Inheritance When:
- Creating discriminated unions (User types)
- Maintaining polymorphic behavior
- Database-level inheritance makes sense

### Use Composition When:
- Combining behaviors (Session with Token)
- Avoiding deep hierarchies
- Flexibility over inheritance

**Example - Session Composition**:

```csharp
public record Session(
    Guid Id,
    Guid UserId,
    AccessToken Token,
    Option<RefreshToken> RefreshToken,
    DateTime CreatedAt);

extension(Session)
{
    public bool IsTokenExpired(this Session session) =>
        session.Token.IsExpired;

    public Validation<Session> RenewToken(AccessToken newToken)
    {
        return session.RefreshToken.Match(
            () => Invalid(new Error("NO_REFRESH", "No refresh token")),
            refresh => refresh.IsExpired
                ? Invalid(new Error("REFRESH_EXPIRED", "Refresh token expired"))
                : Valid(session with { Token = newToken })
        );
    }
}
```

## Domain Modeling Best Practices

✓ **DO**:
- Make invalid states impossible
- Encapsulate validation in aggregates
- Use value objects for domain concepts
- Validate at domain boundaries
- Use discriminated unions for type safety
- Document domain concepts with clear names

✗ **DON'T**:
- Use generic `string`/`int` for domain concepts
- Allow invalid aggregates to be created
- Expose implementation details
- Skip validation at boundaries
- Mix domain logic with persistence
- Create "god" objects with too much responsibility

## Summary

| Concept | Purpose | Example |
|---------|---------|---------|
| Aggregate | Consistency boundary | User aggregate |
| Entity | Mutable with identity | Session |
| Value Object | Immutable without identity | Email, Password |
| Domain Event | Something significant happened | UserBannedEvent |
| Domain Rule | Business logic constraint | User must have email |
| Specification | Query encapsulation | UserSpecifications.Active |
| Context | Bounded context | Behind.Core.Domain |

---

**Next Steps**:
- Review DATABASE_ARCHITECTURE.md for persistence mapping
- Check WEBAPI_CONVENTIONS.md for API representation
- See FUNCTIONAL_PROGRAMMING.md for result handling

## Module availability

Installed module identity is distinct from runtime availability.
`Backend:Modules:<key>` disables feature access without changing domain entities,
versions, stored files or grants. Core remains required. Shared entrypoints use
`ModuleAvailability` and configuration-assembly entity ownership to enforce this
boundary, including content-locale and age editing.
