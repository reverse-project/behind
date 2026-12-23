# FanSub module architecture

**Status:** In development

**Last updated:** 2026-12-23

## 1. Purpose

FanSub is an optional, standalone module for cataloguing manga, anime series,
anime films, Original Video Animation, and visual novels; presenting their
related works; tracking localized translation work; and presenting translations
including page-based releases, subtitles, and visual-novel installers. It also
integrates its catalog and published translations with
existing platform news, forum, and download features through module-neutral
extension interfaces.

The module is a catalog and reading experience, not a metadata mirror of
third-party databases. AniDB and Anime News Network are outbound reference
sources only. Catalog metadata is entered and maintained locally.

## 2. Decisions and boundaries

The design reflects these product decisions:

- The catalog covers manga, anime series, anime films, Original Video Animation,
  and visual novels. No additional catalog kind is currently
  requested.
- AniDB and Anime News Network references store identifiers and outbound links;
  FanSub does not import or synchronize their metadata.
- Translation work is tracked as task/page checklists for each work unit and
  locale. Progress is derived from completed checklist items.
- The browser-based release editor assembles and previews page releases and
  manages files and links for non-manga releases; it does not edit image pixels.
- The editor can import a ZIP whose file entries are supported pictures only;
  imported pictures become an ordered draft page sequence.
- Each currently supported published page release has a persisted ZIP of its
  finalized pages and a separate, versioned internal manifest.
- ZIPs use the existing disk-backed VFS. Its current API passes file contents
  as `byte[]`; page and ZIP uploads are read into bounded buffers before they
  are persisted, with separate compressed, expanded, per-image, and page-count
  limits for ZIP imports.
- FanSub owns its wiki. Wiki pages may link to Core articles, but FanSub does
  not own or duplicate those articles.
- Age restrictions use the platform's existing account-age and
  content-restriction policy.
- Legal purchase links are catalogued separately from files served by FanSub.
- Core news, forum, and download features can link to content owned by
  optional modules without taking dependencies on those modules.

FanSub does not implement its own discussion system; it links to threads in
the existing Forum module. Reviews, automatic metadata imports, and additional
catalog kinds are not part of the current scope.

## 3. Module boundaries and repository integration

FanSub follows the module model used by the rest of Behind. It is independent
of other modules and may depend only on `Behind.Common` projects. In
particular, Core article links are URL references, not project or database
dependencies on Core article entities.

The planned projects are:

- `Behind.FanSub.Common`
- `Behind.FanSub.Domain`
- `Behind.FanSub.Database`
- `Behind.FanSub.Database.Sqlite`
- `Behind.FanSub.Database.Postgres`
- `Behind.FanSub.WebApi`

The Web host loads FanSub alongside Core through its `ModuleCatalog`. The
module is optional: a site that does not install FanSub has no FanSub routes,
widgets, settings, or data-management surface. For an installation that does
include FanSub:

- Its site-specific `Behind.Web.Tools` catalog includes the FanSub descriptor
  so startup configuration is generated for the installed module.
- Its project database context implements `IFanSubContext` as well as the
  other installed modules' context interfaces. The site still has one
  database and one `DbContext`, not a FanSub-owned database.
- Its database migrator applies FanSub's migrations to that project database,
  using FanSub's own migration-history table.
- The module descriptor is the integration point for grants, menu items,
  administration pages, routes, widgets, frontend assets, configuration,
  services, and database metadata. Core must not maintain a second,
  FanSub-specific registry or copy of FanSub defaults.

The module should follow the established patterns in `SportModule`,
`SportDatabaseExtensions`, and the common module/database contracts.

## 4. Domain model

### 4.1 Catalog relationships

Model the shared intellectual property (IP) separately from each distinct
work or adaptation. An IP can relate to manga, light novels, anime series, films,
Original Video Animation, and visual novels without treating those adaptations as
interchangeable. Each work has a specific kind. Manga and light novels can group chapters into
volumes, and anime series can group episodes into seasons. Anime series episodes
have a versioned filler flag. Management filters it before counting and paging;
public unpaged episode lists can be filtered locally. Public season cards and
details summarize their catalogued episodes as filler, non-filler, or containing
filler when mixed; empty seasons have no badge. Season filters match seasons
containing the selected episode type, so mixed seasons match either filter.
Existing ungrouped units
and their releases remain accessible. Other work
kinds are not forced into the manga or series hierarchy.

The catalog includes:

- IP and work names, descriptions, aliases, genres, and age classification.
- Typed relationships between related works, with a relationship kind (for
  example, adaptation, sequel, or source work).
- External references such as AniDB and Anime News Network identifiers and
  URLs.
- Retail links for legally purchasing relevant chapters, volumes, discs,
  collections, or downloads, where available.
- External links, including links to translations, can be managed for each
  saved volume or chapter and are shared by that part rather than a specific
  team or language. Volume and season links appear with the group and in the
  reader; chapter links can be opened on the volume or season page, or on the
  work page for ungrouped chapters, and in the reader.
- Cover and header artwork stored as FanSub-owned file metadata.

IP, work and work-group covers are separate artwork, distinct from the existing IP
header image. Administrators must be able to upload, replace, and remove each
cover without entering a file ID. IP and work lists must show the cover or a
placeholder when none is available. Cover references are versioned metadata;
uploads are size- and decode-validated. Public image routes serve only the
current cover and check the full owner chain's visibility, age and locale.
Group covers use group-scoped VFS files, versioned references and serializable
permanent-deletion cleanup. The
existing header image remains a separate feature used by the header widget,
not the catalog page.

Work pages link to a separate volume or season catalog with name and language
filters and cover placeholders where artwork is absent. Each card opens its
parts; ungrouped parts remain on the work page. Work pages preview up to five
groups in descending position order and retain the link to the full browser.

Genres are shared catalog records assigned to IPs and works. A work's effective
genres include both its direct assignments and its parent IP's assignments,
with each genre listed once.

The public catalog index lists active IPs visible under age and content-locale
rules, including IPs without published releases. Deletion, age, and
content-locale checks are applied before counting and paging. The index
supports case-insensitive name search and filters for participating team, genre,
work format and status, with deterministic name/ID ordering; selecting an entry
opens its IP page.
The read-granted API returns the IP identifier, name, description, current
cover URL, available translation languages and participating teams from visible
published releases, and disables response caching. The catalog displays these
in cards with the cover and description. Team and genre selectors are populated
from visible participating teams and assigned genres. A separate searchable,
language-filtered team catalog displays active team profiles and statistics
derived from visible published releases, including teams with no releases.
Language choices use two-letter codes independently of interface translation
cultures. A neutral language filter includes existing regional release locales,
while regional filters remain exact and stored locale codes are unchanged.
Its team cards open the IP catalog filtered by the team's stable ID. A match
requires a visible published release by that exact team; IP detail pages
continue to display all visible works.
IP pages show work cards combining the cover, description and translation
progress. Selecting a card opens a work-details route with its description, relationships, volumes or
seasons, and published translations. Work identifiers and cover URLs come from
the same visibility-filtered IP catalog. Work details list participating teams
and contributor credits from visible published releases, without exposing draft
credits. IP pages also provide a paged list of
visible published page translations linking to the reader. Its separate translation-read API applies the same publication
and owner-visibility checks before counting and paging, and is not cached.

The catalog management page lets catalog writers search and filter active IPs
by their initial letter before paging, and create or edit their names and
descriptions. Edits carry the observed version and preserve the existing header
image and cover. A selected IP links to a scoped work
management page with search, paging, and version-checked creation and editing
of names, descriptions, kinds, and informational status. A saved work's
details also offer minimum-age editing to users with content-restriction and
catalog-write permissions; inherited IP restrictions still apply. Published releases
determine per-language chapter or episode progress; duplicate releases of the
same unit count once. Each volume or season has an optional chapter or episode
total, and the work total is their sum only when every total is known and every
visible unit belongs to a visible group. The public work poster and details also
show completed volumes or seasons per language out of the visible catalogued
groups. A group is complete when its positive total is reached; if any group
has an unknown or zero total, the completed group count is unknown. Progress does not affect publication or
visibility. Existing manually entered progress remains stored for compatibility
but is not used for public progress. Manga, visual novels and light novels
support volumes; anime series support seasons. Volume and season editors also
manage informational external and purchase links.
Work, group, and unit lifecycle controls use observed versions and durable
lifecycle tokens, with grant-gated delete, restore, and permanent-delete
operations that preserve visible-owner and reference checks.
Each selected work also links to a paged management view for creating and
editing named, positioned work units using observed versions. Work covers are
available in the work's Details editor and Cover tab, without creating a unit
or release; save a new work before uploading its cover.
The catalog pages provide direct links from IPs to works and from works to
their parts, with each work's kind visible in the list. A saved work unit can open the release
editor; the editor verifies its selection against the current translation
choices. The editor exposes image pages only for manga and visual novels.

Use rich domain records/value objects for kinds, relationship types, locales,
credits, and other domain concepts. Entities use `VersionedKey<Guid>` and
immutable/versioned saves through the common versioned-command contracts.
Creation and update timestamps come from the audit log; do not add entity
timestamp columns.

### 4.2 Translation releases and progress

A release is scoped to a work unit and a locale. Translation types include
page/image sequences, anime subtitle releases, and visual-novel translation
installers, potentially represented by files or torrents. A release can also
contain a checklist of translation tasks or pages and contributor credits.
Non-page releases support directly uploaded files (including subtitle
files, `.torrent` files, and installer ZIPs), external HTTP(S) download links,
and magnet links. These are delivery choices, not legal-rights restrictions.
A release may use multiple files and links. Reader pages are a capability of
manga and visual novels only; other work kinds must use delivery items instead
of pages.
External and magnet addresses are references only: the server must not fetch
them, follow redirects, or resolve torrent content. Reuse the web-address
validation used for catalog links and separately validate magnet addresses;
reject unsafe schemes, credentials in web addresses, whitespace, and controls.
The editor, submission review and public reader present the relevant deliveries.

Delivery records must belong to an exact release version. A submitted version
and its files and links are immutable; edits to a later draft must preserve the
old published version and require a new submission and approval. Direct files
use a FanSub-specific VFS type and the existing team/account upload checks.
The release editor uses one action to upload selected delivery files and submit
the draft, or publish an already approved draft. Successful uploads remain on the
draft if a later upload or completion fails; retries upload only files still
queued. Moderators with current approved account links to every participating
team immediately approve and publish their exact draft in one serializable
transaction. Other users submit for normal review. Membership is checked across
all participating teams on the server, including restricted or paginated teams.
Uploads and downloads share the `FanSub:MaxReleaseArchiveBytes` limit
(128 MiB by default); files are served as attachments, and ZIPs are never
unpacked or treated as picture-only imports. A
non-page release may publish after approval when it has at least one valid,
available delivery item, without requiring image pages or generating a page
archive. Continue to require successful page-archive materialization for
page-based releases. Publication, public listings, downloads, and links must
recheck the same owner, grant, locale, age, deletion, and exact-version
visibility rules as existing page releases. Administrators with deleted-record
permissions can permanently remove deleted, unsubmitted delivery items; files
referenced by any retained item are preserved.

Fansub teams are reusable catalog entities with a full name, a short code,
a member list, a website URL, a logo, and a short description. Multiple teams
may share a short code; team identities remain distinct. Teams may
start with an empty roster. Store the
logo as FanSub-owned file metadata. A localized release can have multiple
participating teams, including co-work by two or more teams; model this as
many-to-many work-item membership scoped to the release, not as a single team
owner of the work unit. Team membership is distinct from person-level
contributor credits, which continue to describe individual roles. A membership
captures the exact version of the team profile so later profile edits do not
change the team details recorded on an existing release.

The intended workflow assigns each work to at least one team. Team managers
directly add and remove user accounts from teams; only current members of a
team assigned to the work may upload translations for that work, subject to
the existing feature grants. Empty teams have no authorized uploaders.
Revoking membership or work assignment must immediately prevent subsequent
uploads, including to drafts created before the revocation, without changing
historical release credits or snapshots. Existing works must be assignable
without inventing teams or hiding already published releases.

Work-to-team assignments are live, versioned associations managed with the
catalog-write grant. Page uploads, picture-ZIP imports, and release-delivery
file or link additions still require release-level team participation. When a
work has any assignment history, the participating team must also remain
assigned to that work and the uploader must have an approved or
removal-pending account link to the team's current active profile version.
Removing a work assignment or account link blocks subsequent uploads to
existing drafts. Assignment history keeps a work in managed mode even after
its last active team is removed. Roster names entered in the team UI are not
account memberships. For compatibility, a work with no assignment history
retains the existing release-team and profile-version authorization behavior.

A link identifies its roster entry by team-profile version and member index,
not by the editable member name. Team managers with the team-management grant
can directly assign public account labels to current roster entries; these
assignments are immediately approved and audited. Managers can also remove an
account immediately. Removal writes a new `Removed` link version for every
active assignment of that account to the team, including assignments pinned to
older profile versions. This makes revocation effective for drafts using those
snapshots while preserving link history and release credits. A version with
approved, removal-pending, or removed links uses managed access: only accounts
with an approved or removal-pending link can upload. Pending or rejected
requests alone do not change the legacy fallback. Self-service link and
removal requests and moderator review remain available; a self-service
removal request remains active until a moderator approves it or a manager
removes the account directly. Account links do not replace release-team
participation, and empty rosters cannot upload.

Teams may request registration through FanSub. A pending or rejected registration
does not make the team publicly visible and cannot submit translations for
moderation. Team registration and each translation submission are reviewed
independently.
The registration request stores the exact submitted team-profile version,
submitter account, and a versioned approval or rejection decision. These
management routes enforce their respective team and moderation grants; public
team queries must require an approved request for the exact profile version.

Internal release-submission commands accept participating teams with approved
registration requests for the exact team-profile version recorded
on the release membership. Catalog-managed teams with no registration request
are also eligible; a rejected request or one for a different profile version
does not qualify. One submission is allowed per exact release version. Review
is separately versioned and supports changes requested, approval, or rejection.
The submitted release version and its team memberships, checklist, and credits
cannot be changed in place; later edits require a new release version and
submission. Submission and review commands do not enforce grants; their
management routes enforce the respective grants. The completion route checks
moderation authorization before invoking the combined completion command.

For page releases, the browser-based release editor assembles and manages the
release: upload
page images or import them from a picture-only ZIP, order or remove
pages, edit release metadata and checklist/credits, preview the result in the
reader, and publish it. Imported pages initially follow the file-entry order
in the ZIP and can be reordered in the editor. The initial editor does not
create or alter image pixels (for example, crop, rotate, or annotate). Draft
edits create new immutable versions rather than mutating a published version.
The release editor explicitly opens a new draft from a published release,
retaining its pages, teams, checklist, and credits. A corrected page can be
removed and reuploaded in the draft and moved back into position; the existing
published release remains available until the revised draft is approved and
published.

An approved team or a catalog-managed team without a registration request can
submit a translation draft for review. Submission snapshots the exact release version
and participating teams; later edits require a new submission and review.

Checklist entries identify the work to be completed and its state. The
displayed progress is derived from the completed entries over the applicable
checklist; it is not an independently editable percentage that can drift out
of sync. An empty checklist has no meaningful percentage and should be
presented as not tracked rather than as complete.

Contributor credits are attached at the narrowest applicable scope (IP, work,
or release/work unit) and include a position such as translator, editor, or
cleaner. A person's position can differ between releases. Each release and
its checklist are locale-specific, so the same work unit can have multiple
translations with different contributors and progress.

Credits may optionally identify an account explicitly; names alone must not be
used to infer account identity. Translation editors select the account in a
draft and release moderation reviews the credit with the submission. Public
profiles show approved team memberships and only IPs and works for which the
account is individually credited in publicly visible releases, not every
project of the member's teams. Account links on team rosters remain optional.
Unlinked existing credits remain unlinked; they are never matched by name.
Profile sections are supplied through a Core module-contribution interface and
disappear when their module is disabled. The browser release editor manages
optional credit-account links on current drafts, and moderators can inspect
them with each submission.

Signed-in users can independently favourite an IP, work, or work unit.
Favourites are public on user profiles, and an IP page lists the people who
favourited that IP. The list is paged. Favourites identify stable catalog
entities rather than a particular version and are hidden whenever the target
is no longer publicly visible to the viewer. Users can remove favourites even
after a target becomes unavailable. These preferences do not imply a
translation contribution or grant additional access.

### 4.3 Purchase links

Retail purchase links are informational catalog entries and are not file
access grants. External references and purchase links belong to an IP, work,
work unit, or volume/season and have a label and an absolute HTTP(S) URL. Management saves
and lifecycle operations accept observed versions, but lifecycle operations
do not yet detect every intervening delete-restore cycle. Public reads require
a visible owner; work and unit owners must also have a visible published
release.
The public IP page displays its links, and each volume or season page displays
its links. The reader displays the current release's work, volume or season,
and work-unit links through their public API routes, each of which requires
catalog-read permission and rechecks owner visibility.
An owner with link history cannot be permanently deleted until its links are
permanently deleted. Restore a deleted owner before managing its links.

### 4.4 Wiki and Core article references

Wiki pages are FanSub-owned, versioned, localizable content. They can refer to
catalog IPs and works and link to Core articles by stable URLs. Store a link
reference rather than a Core entity foreign key or a dependency on Core
database types. A link does not copy Core article content or grant access to
it; Core remains responsible for resolving and authorizing its own articles.

Wiki text must support inline cross-links to other wiki pages, with readable
link text and stable targets. Following a link must apply the destination's
publication, access, age, locale, and deletion rules. The editor and reader
must handle unavailable or unpublished targets without exposing their content.
Authors choose a published page in the editor; the text stores a stable page
ID and a readable label as `[[page-id|label]]`. Backslashes and closing
brackets in labels are escaped. The visual editor stores formatted text and
link tokens in a tagged Quill Delta document; untagged bodies are plain text.
Readers validate the supported formats and embeds before rendering. The editor displays existing and inserted links
by their labels rather than their stored IDs. Following a link rechecks the target's
visibility, so renaming a page does not break the link and a subsequently
unavailable target does not reveal its content.

Wiki publication and editing use FanSub's own publication state and grants.
While a new draft is being edited, readers continue to see the last published
version until a newer version is published.
The wiki is not a discussion-group or forum feature.

### 4.5 Core news, forum, and download extensions

Extend the existing Core features with a module-neutral content-link
interface. A link identifies its owner and target by module key, resource kind,
and stable resource ID; it must not add foreign keys or project dependencies
between Core and optional modules. Modules register link providers through
their module descriptor. The provider resolves a reference to a safe display
title and URL and applies the owning module's publication, grant,
age/content-restriction, and deletion rules. Core features must not expose a
reference when its provider reports the target as unavailable.

Use the shared interface for these associations:

- A Core News category (news group) can be linked to one or more FanSub IPs.
  The category's existing optional category image remains its presentation
  image; the IP association links to the public FanSub catalog destination.
- A work can link to multiple existing or newly created News categories. Work
  setup offers a News groups tab and can upload the category's shared header;
  creation and header changes require News write permission. Work details show
  only currently visible linked groups. Changing one association preserves all
  other associations, including hidden targets.
- A forum thread can be linked to FanSub IPs, Core downloads, and Core news
  items. These links provide navigation only and do not copy content or
  grant access to a protected target.
- Core news can reference the exact published FanSub release being announced.
  Signed-in users can thank that translation from the published news item.
  Store one thank per user and news/release pair, and show the public display
  names of the users who thanked it in a list beneath the news item. Resolve
  those names through Core's public profile visibility rules. Do not expose
  the action or list while its news or release target is not public.

The link and thank interfaces are Core extension points, not FanSub-specific
fields on Core entities. Any future module can register a provider and use
the same news, forum, and download linking surfaces while retaining ownership
of its content and visibility decisions.

## 5. Editor, reader, and presentation

### Release editor

The editor is scoped to one work unit and locale at a time. It manages release
metadata, translation checklist items, participating teams, and contributor
credits for any work kind. Its currently implemented file workflow manages the
ordered page sequence used by both the reader and the downloadable archive,
not subtitle, torrent, or installer files. Editors can preview the page
draft using the reader's single-page and spread modes before publishing.
The editor is an assembly and
release-management tool, not a drawing or bitmap-editing application.
The current interface presents team participation, upload, review, and
publication in a guided flow. This does not meet the requested simple,
direct management workflow and must be redesigned rather than extended as a
mandatory wizard. Users with team-management access can create or edit a
team and return to the same draft; the draft is reloaded and checked against
current visibility.

All FanSub language and locale inputs must use a selectable combo box or
searchable selector with human-readable language names instead of requiring
users to type locale codes. For example, users select "Magyar" rather than
entering `hu` or `hu-HU`. Include the application's available locale choices and additional languages
provided by the browser's internationalization data, and preserve the exact
selected locale value internally. If multiple choices
represent Hungarian, distinguish them clearly so selection is unambiguous.
Existing draft locales must remain identifiable and unchanged when editing.
The release-creation and progress selectors show human-readable names alongside
codes to distinguish variants, and submit the selected code unchanged. These
translation choices do not change the site's content-locale access rules.

Page uploads use FanSub-specific VFS types and are attached to the exact
release/work-unit owner as soon as it is known. A published release version is
immutable; further edits produce a new version and a new materialized
download.

Administrators must be able to upload manga images and see and preview the
actual uploaded pages in their draft, in the intended order. Uploaded bytes
must survive storage and retrieval intact; an empty blob or a broken preview
must be reported as a failure, not treated as a successful image. Displayed
images must use actual image endpoint URLs, not `blob:` or embedded `data:`
URLs. This applies to draft previews as well as public images. For private
drafts, issue a page-specific URL only after the existing authentication,
grant, owner, locale, and release-version checks succeed. The user accepted
reusable links that expire after 60 seconds and do not require a session
when opened: anyone holding a link can view its page until expiry, including
after sign-out. Do not put an access token in the URL. Draft previews use these
expiring links instead of `data:` URLs. Validation must cover actual browser
uploads and previews, issuance authorization, link expiry and tampering, and
file-content round trips.

Teams can upload translation drafts and submit them to a moderation queue.
Uploading or submitting never publishes a release. Pending, changes-requested,
and rejected submissions remain private and cannot be read, downloaded, or
selected by widgets. A new edit after review creates a new version that must
be submitted again.

### Reader

The reader and draft preview support one image at a time or an optional
two-portrait-page view. An image whose intrinsic width exceeds its height is
itself a complete two-page spread and is always displayed alone; it must never
be paired with another image. The first image is displayed alone. Other
consecutive portrait images may be paired left-to-right. Image dimensions are
checked as pages are navigated, rather than loading an entire release at once;
an image that cannot be inspected reports an error instead of being paired
speculatively. The existing single/spread preference remains compatible.
Published page images and orientation checks use the authenticated image
request path, including content locale, and display CSP-compatible image data.
Failed or denied page loads are reported without weakening the read grant.

The page sequence and its presentation derive from the published release.
On-screen arrows,
left/right keyboard keys, and horizontal touch swipes navigate the reader.
Signed-in readers' selected mode is stored in their account's profile settings;
the default is single-page. Reader preferences must not weaken publication,
age/content, or caller-permission checks.

### Header widget

The module descriptor declares the header widget through
`ModuleDescriptor.Widgets`. Its key is module-prefixed (for example,
`fansub.header`) and its model path is under FanSub's frontend path (for
example, `modules/fansub/models/widgets`). It selects a random eligible IP
with at least one usable header image and links to that IP's catalog page.

Each IP stores one optional header image reference in its versioned metadata.
Uploads are size-limited, signature-checked, decoded with the configured pixel
limit, and stored through `IModuleFiles`. Metadata edits preserve the image
reference; replacing it creates a new IP version. Public IP details and image
URLs are available when the IP passes active/latest and content-restriction
filtering, even without a published release. The image route also
checks that the requested image remains the IP's current scoped image.

Eligibility is evaluated after publication, age/content restriction, and
access filtering. The widget selects only from public IPs with usable scoped
header images and returns no items when none are eligible. The shared site
widget supports an optional image while preserving title-only items.

## 6. Access control and publication

Declare FanSub grant areas in its module descriptor so they participate in
the platform `AccessCatalog`. Catalog, team, translation, and wiki management
use separate grant areas with read, write, and delete actions. Team-registration
and release-submission moderation use distinct administration-only manage
grants. Raw database access continues to use the platform `RawDatabase.Manage`
grant. The platform's audience policy assigns read grants for `Everyone` areas
to the built-in Users role and all declared actions to Administrators; the
administration-only moderation grants belong to Administrators and are not
assigned to Users. FanSub defines no Developer-audience grants. Further
assignment to custom roles is an administrator decision through role
management, not a FanSub-specific default. Production checks must use
`AccessCatalog` and `ModuleCatalog`, not Core-only built-in access lists.

Every public page, API query, widget, image, and download must enforce:

- FanSub module availability.
- Publication and soft-deletion state.
- The applicable account-age/content-restriction policy.
- The relevant resource-level grant or restriction.

Management endpoints separately enforce management grants. Listing deleted
records, restoring them, and permanently deleting them are management
operations; ordinary deletion is soft deletion.

Team registration and translation publication are moderated workflows:

- A team registration request creates a pending team profile. Moderators can
  approve or reject it independently of any translation submissions from that
  team.
- Approved teams and catalog-managed teams without a registration request may
  submit localized release drafts, subject to team-scoped upload and submission
  grants. Pending registration grants no publishing or general management access.
- Moderators can approve, request changes to, or reject each submitted release
  version. Only an approved submission can be published. For a page release,
  publication is complete only after its archive has been materialized.
- Review decisions apply to the exact submitted version and team membership.
  Any later edit requires a new review. A new or rejected submission does not
  replace or hide an older published version.
- Approval leaves the release as a draft. Pending, changes-requested, rejected,
  and approved submission   records are internal; publication requires the
  separate translation-write operation. Published pages and the archive for
  the latest published version are served through the reader and download
  routes; newer drafts do not hide the current published archive.
- Registration and release review use separate moderation grants. Record the
  submitting team and account, submitted version, reviewer, decision, and
  decision time in the audit history.

## 7. Files, APIs, and frontend

All uploaded files are managed through `IModuleFiles`, using FanSub-specific
VFS types and exact owner scope. Assign a file's parent as soon as the owner
is known. Use scoped list/get/open operations and check the owning resource
separately. Serve each FanSub file kind under a FanSub-specific URL
(for example, `/fansub/pages/images/<id>` for page images and
`/fansub/downloads/<id>` for generated archives), never through another
module's URL. File availability is checked when the file is served, not only
when its link is generated.

The reader metadata route at `/fansub/reader/releases/{releaseId}` selects the
latest Published version independently of newer drafts and returns its ordered
page IDs and image URLs under `/fansub/pages/images/{pageId}`. Reader metadata
and image requests require the translation-read grant and recheck publication,
owner visibility, content restrictions, and scoped file availability. Removing
a draft page is a version-checked soft delete; restore and permanent deletion
are separate management operations, and permanent image cleanup waits until no
retained page record references that image.

The reader also downloads the current published archive by release ID. The
route applies the same live visibility, scoped file, and size checks as the
file-ID download route.

Permanent owner deletion must call `IModuleFiles.DeleteScoped` in the same
serializable transaction. Writers must check that the owner remains live in a
serializable transaction; physical file cleanup is left to VFS reconciliation.
The remaining cleanup and concurrency work is tracked in section 10.

### Picture-only ZIP import

The editor accepts ZIP archives as an input convenience for creating a draft
page sequence. Every non-directory file entry must be a supported picture;
reject archives containing a manifest, text file, nested archive, or any
other non-picture entry. Directory entries may organize pictures but do not
become pages. Preserve the ZIP's entry order for the initial page sequence;
the editor can then reorder pages before publication. Importing an archive
does not publish the release.

Validate the archive and each image before making the imported page sequence
available. Check image content signatures and decodability rather than
trusting file extensions or declared MIME types. Reject malformed, encrypted,
duplicate/ambiguous, linked, or special-file entries; reject absolute paths
and traversal components. Do not extract entry paths to the filesystem.
Process entry streams with configured limits for compressed archive size,
entry count, per-image bytes, total uncompressed bytes, and any decompression
ratio policy. Count bytes actually read, not only ZIP header declarations.
Exceeding a limit or encountering an invalid entry fails the whole import
with a clear editor-visible error; never create a partially imported page
sequence.

The common-library picture-ZIP inspector validates a bounded in-memory archive and
returns its ordered images only after every entry passes. It does not store
files. Import callers must enforce the compressed-size bound
before buffering the archive and supply
the configured limits. Its decoded-pixel limit applies to the total pixels
across all frames of each image. The inspector accepts single-disk, non-ZIP64
archives with UTF-8 or ASCII entry names and stored or deflated entries;
unsupported ZIP features are rejected.

Apply the configured compressed-size bound while reading the upload, before
buffering its complete contents. The internal import service stores the incoming archive through the
existing disk-backed `IModuleFiles` VFS, using a FanSub-specific temporary
import type scoped to the target draft as soon as that owner exists. The VFS
write accepts `byte[]`, so this bounds the transient in-memory copy; it does
not imply that VFS content is stored in memory. After successful or failed
processing, delete the import's scoped metadata; physical content cleanup
follows VFS reconciliation. Add extracted pictures through `IModuleFiles`
under the page-image type and exact release/work-unit scope. Only commit the
complete ordered page set after all entries pass validation and storage
succeeds. Imports require an empty current draft, including pages hidden by
content filters, and a context without pending changes. `IModuleFiles` must
share the context transaction. After an ambient transaction rolls back, its
caller must clear or reload affected tracked entities. Callers must separately
enforce grants. Future endpoints must use the
FanSub descriptor configuration mechanism for import bounds; do not hard-code
operational limits.

### Materialized page-release ZIP

Every currently published page release has one downloadable ZIP artifact
containing the finalized page images in reader order under their
original filenames. Duplicate filenames reject archive creation. A separate
versioned internal manifest identifies the work unit, release ID and version,
locale, and ordered page IDs and filenames; it is not included in the
downloadable ZIP.

Materialize the archive inline as part of publishing the release version, not in
response to each download request. Build it from that exact immutable version
and persist it through the disk-backed `IModuleFiles` VFS under a
FanSub-specific download type, scoped to the release. `IModuleFiles.Add`
currently accepts `byte[]`, so building the ZIP creates a transient
in-memory representation. Enforce a configurable maximum archive size and
fail explicitly rather than expose a partial ZIP when that bound is exceeded.
This is a working-memory safeguard, not a disk-storage limitation. The
`FanSub:MaxReleaseArchiveBytes` setting defaults to 128 MiB and is declared and
validated through `ModuleDescriptor.ConfigurationFields`.

The internal common-library ZIP builder accepts an ordered page sequence and a
caller-supplied output bound. It returns ZIP bytes and a separate in-memory
manifest, rejecting unsafe or duplicate filenames and enforcing the bound as
the ZIP is written. It does not validate image contents, persist the archive or
manifest, or publish a release. The translation-write publish operation requires
an approved submission for the exact draft version, copies its version-scoped
pages, memberships, checklist, and credits, and stores the archive, manifest,
and published release version in one transaction. File/storage errors and size
limits prevent publication.

Do not make the release downloadable or reader-visible as published until
the complete archive has been stored and attached. If materialization fails,
leave the release unpublished and report the failure to the editor. A later
edit creates a new release version and archive; a download request must verify
that the artifact corresponds to the currently published version. A permission
change or age/content restriction change takes effect at download time even
when an archive already exists.
The ZIP is an output format, not a source of truth: the versioned release,
ordered page records, and VFS page files remain authoritative.

Web routes are declared in `ModuleDescriptor.Routes`; module-owned
administration pages, menu entries, services, and frontend assets are declared
in the descriptor. Keep frontend models, views, and locale resources under
`Frontend/modules/fansub/`. Expose user-visible text through the module locale
files. Feature titles and page text must name the feature or entity directly;
do not include "FanSub" in them. Reserve the module name for module/group
metadata and internal identifiers.
Route families should cover catalog browsing/details, reader access, wiki
viewing, archive downloads, picture-only ZIP import, and separately granted
management of catalog, teams and registration requests, release submissions
and moderation, checklists, and wiki content. Exact request/response shapes
for the remaining route families are not defined in this planning document;
define and version those contracts when they are designed.

Declare configuration files and their fields/defaults/validators through the
module descriptor. The bundled `Behind.Web.Tools` generates optional-module
startup configuration from the installed descriptor. Keep disabled modules'
configuration editable, and do not expose secrets as structured settings.
Do not add module-specific defaults to Core.

## 8. Persistence, audit, and administration

The FanSub administration entry opens a grant-filtered tabbed page for catalog,
genres, teams, translation drafts, release moderation, and wiki editing.
Opened tabs stay mounted while switching sections so their unsaved form state is
preserved. Existing management URLs remain available for deep links.
Management subpages retain the tabs, and a work part links to its paginated
translation list, where existing drafts can be opened for editing. Authorized
editors can discard an observed draft version, including a submitted draft;
its review becomes stale while the existing published version remains visible.
Discard records a new release version rather than using the release deletion
operation. Standalone discarded drafts disappear from management and a new
draft may be created. A discarded revision appears as its previous publication
in management; a subsequent draft copies that publication's children. Public
readers and archives continue to use the original published version.
External links are managed within the selected series, work, or part editor.
The part editor manages volumes or seasons and unit assignments. The wiki
editor selects related series and works by name using wiki-authorized catalog
choices.

### Required catalog and administration experience

Use the established Core administration patterns and a wide layout rather
than a narrow or step-by-step wizard. Keep the FanSub tabs visible while
navigating, preserve authorized access to each section, and provide a clear
back button on each management subpage. Users must not need to see or type
internal IDs; use named selections and searches.

The primary catalog workflow starts with a searchable, paginated,
letter-filtered list of IPs. An authorized administrator can create, edit,
delete, or manage an IP. Managing an IP lists its works with clearly visible
kind labels; each work can be created, edited, removed, and managed. From a
work, users navigate to its appropriate structure: manga volumes and chapters,
anime-series seasons and episodes, or the relevant parts for other work kinds.
These levels must support management and back navigation without forcing other
formats into the manga hierarchy. The part editor now manages groups and
assignments. Work actions and part headings identify volumes and chapters or
seasons and episodes where appropriate. Navigation preserves named owner
context and guards pending catalog edits. Lifecycle deletion protections are
tracked in section 10.7.
Alias, relationship and genre-assignment screens retain the owner names and
return to the appropriate catalog level, including when its list is empty.
Translation lists opened from a part retain a grant-gated, named return route to
that work's parts, including after visiting team management, and confirm before
discarding pending editor changes. When a draft is resumed, the editor uses its
verified part name to search for and reselect the matching visible part; an
unavailable part does not prevent the draft from reopening.

Team managers can add and remove account members individually, and a new team
may have no members. Work-to-team assignments are manageable from the work
catalog. For works with assignment history, only an active assigned team member
with an approved or removal-pending account link to the current team profile
can upload. This is checked for page uploads, picture-ZIP imports, and delivery
files and links at mutation time, so revocation also blocks existing drafts.
Empty teams and works whose assignments have all been removed cannot upload.
For compatibility, works with no assignment history retain the prior
release-team and profile-version authorization behavior.

From a work or part, users can find and edit existing drafts or safely discard
them without deleting or hiding a previously published release. External catalog
links belong in the relevant IP, work, volume, chapter, series, film, OVA,
season, or episode editor, not in a separate management page.

The user has reported that the public FanSub catalog does not work. Investigate
and reproduce the failure, fix its cause, and verify navigation and visible
catalog results in the browser. The report is not evidence that any particular
route, visibility rule, or data record is the cause.

Expose FanSub persistence through `IFanSubContext : IModuleContext`. The
project database context implements it alongside the contexts of other
installed modules. FanSub owns its entity configurations, seed data, audit
label source, and migrations, but not a separate database or abstract base
context required by the host.

Use the common module contracts for seeding and migrations, register
module-owned services through `ModuleDescriptor.ServiceContributions`, and
implement an `IAuditLabelSource` so audit history resolves readable names.
Register every entity with the module's database descriptor for its
content-restriction and soft-delete behavior as applicable. New entities and
tables must be available to the Raw Database editors, with sensitive
properties identified and read-only tables registered where appropriate.

Create/update/delete/restore/hard-delete behavior reuses
`IVersionedCommands<TDraft>` and `VersionedCommands<TEntity, TDraft>`. Database
changes are covered against SQLite and real PostgreSQL, including migration,
versioning, audit, visibility-sensitive queries, and file-scope behavior.

## 9. Reliability, security, and validation

- Filter publication and deletion state before paging public catalog results.
- Keep publication and visibility predicates in database queries where
  practical; do not fetch hidden content and filter it only in the frontend.
- Apply age/content checks to related-work links and widgets as well as direct
  detail pages, so secondary surfaces cannot bypass restrictions.
- Use bounded file reads where appropriate and return the repository-standard
  not-found/forbidden outcomes without disclosing whether a protected release
  exists.
- Ensure soft deletion or permission changes take effect on subsequent
  requests.
- Ensure pending or rejected team registrations and release submissions never
  appear in public catalog, reader, file, archive, or widget responses.
- Ensure publishing requires approval of the exact submitted release version
  and successful archive creation; approval alone does not publish. Review
  decisions and team submissions remain auditable.
- Use `Option<T>` for missing values, immutable records, async APIs, and the
  repository's functional helpers. Add extension methods using the new C#
  `extension(...)` syntax in files ending with `Extensions`.
- Keep tunable behavior in module configuration rather than hard-coded
  operational limits.

Tests should cover domain relationship and checklist-progress rules, multiple
locales and per-unit credits, editor page ordering and draft/published
versioning, team registration and co-working submissions, moderation decisions
and exact-version publication, descriptor registration, publication and
visibility filtering, age/access restrictions, widget eligibility, file
scope, picture-only ZIP
import ordering and rejection of invalid, non-picture, and over-limit entries,
atomic import failure behavior, archive manifest and page order, archive
materialization failures/size bounds/stale-version rejection, and
soft-delete/restore/hard-delete behavior. Persistence and migration
regressions require the repository's SQLite tests and real PostgreSQL
Testcontainers integration tests; do not silently skip container failures.

## 10. Development checklist

A checked item records the specifically described implementation, not that
its whole workstream is finished or that it has been visually verified in a
browser. An unchecked item is outstanding. Complete the applicable validation
items in section 10.9 alongside each feature; do not wait until the end.
Items are grouped by dependency rather than scheduled release.

### 10.1 Foundation and access

- [x] Define the module projects, domain records, context, provider-specific
  migrations, descriptor, audit labels, and Raw Database registrations.
- [x] Add catalog, team, translation, and wiki grant areas, with separate
  moderation grants and content-locale edit policies.
- [x] Install FanSub in the bundled Web host, Tools catalog, and database
  migrators; FSE and RPDotHu remain without the module.
- [x] Decide and document default role assignments for each FanSub grant.
- [x] Verify each new management action and public surface against module
  availability, its feature grant, age restrictions, and content locale.

### 10.2 Catalog management

- [x] Provide paged, visibility-filtered management reads and version-checked
  create/update routes for IPs, works, work units, and work relationships.
- [x] Provide IP and work alias commands and management routes, including
  owner and duplicate checks.
- [x] Provide genre commands and management reads, plus database commands and
  queries for IP/work assignments and effective work genres.
- [x] Provide catalog-link management and public reads for IP, work, and
  work-unit external and purchase links.
- [x] Provide browser search and create/edit for IPs and their scoped works.
- [x] Add browser management of work units under their work, including
  position and version-checked edits.
- [x] Add browser management of work relationships with visible source and
  target selection and their relationship kind.
- [x] Add browser management of IP/work aliases, including paged reads and
  version-checked create/edit.
- [x] Add browser search and version-checked create/edit for shared genres.
- [x] Expose authenticated IP/work genre-assignment reads and creation, and
  effective-genre queries through management routes.
- [x] Add browser management of IP/work genre assignments and show effective
  inherited genres where relevant.
- [x] Add an IP header-image upload/replace workflow to catalog management
  using the existing bounded, version-checked upload route.
- [x] Model ordered manga volumes and anime-series seasons, associate chapters
  and episodes with their group, and retain existing ungrouped units and stable
  release identities during migration.
- [x] Add version-checked management and public browsing of volumes and seasons
  with kind-appropriate labels and navigation.
- [x] Add an anime-series episode filler flag, version-checked editing, and
  server-side filler filtering before counting and paging in the relevant UI.
- [x] Show and filter season filler status in catalog management using visible
  current episodes, refreshing the status after episode edits and regrouping.
- [x] Publish compatible versioned contracts and schemas for hierarchy and
  filler changes; test migration, kind validation, visibility, filtering, and
  paging on SQLite and PostgreSQL.
- [x] Add transaction-consistent lifecycle snapshots and observed delete,
  restore, and permanent-delete controls for intellectual properties and works.
- [x] Add observed deleted-list lifecycle controls to shared genre management;
  include lifecycle snapshots and block permanent deletion while assignments
  still reference a genre.
- [x] Add work-unit lifecycle snapshots and grant-gated delete, restore, and
  permanent-delete controls while preserving release and catalog-link checks.
- [x] Add catalog-group lifecycle snapshots, deleted lists, and observed
  delete, restore, and permanent-delete controls with visible-owner and
  reference checks; see section 10.7.
- [x] Complete the direct IP-to-work-to-volume/chapter or season/episode
  administration workflow, with persistent tabs, back navigation, type labels,
  Core-consistent controls, and no user-entered or displayed IDs.
- [x] Add distinct IP and work cover upload, replacement, and removal, with
  cover thumbnails or placeholders in management lists; retain the separate
  IP header image.
- [x] Add external-link management to volume and season editors.
- [x] Preserve IP and work names through catalog-management navigation so empty
  nested lists retain clear context without displaying internal identifiers.

Work, work-unit, and relationship writes must retain their existing owner
identities and check the visible owner chain. IP and work drafts are complete
replacements; preserve the IP header image and cover, and the work cover, when
editing text.

### 10.3 Public catalog and favourites

- [x] Provide a searchable, paged public IP index, IP details, header and cover
  artwork, and published-release discovery under the applicable visibility rules.
- [x] Include visible IPs without published translations in the public index
  and details, with an empty release list where applicable.
- [x] Provide a filtered IP header widget and links to the public IP page.
- [x] Show IP links on the IP page and work/work-unit links in the reader.
- [x] Allow signed-in users to favourite IPs, works, and work units; show
  favourites on profiles and a paged list of IP likers.
- [x] Provide browsing of an IP's visible works and their work units, with
  names, descriptions, kinds, and links to their published releases.
- [x] Verify the public catalog index and a draft-only IP's details in a
  browser.
- [x] Present visible work relationships, aliases, and direct/inherited genres
  on the appropriate public catalog surfaces without exposing hidden owners.
- [x] Add cover artwork workflows for work units when that catalog level is
  implemented.

### 10.4 Teams and account links

- [x] Implement team profile commands and management routes, including
  versioned roster, website, description, and logo metadata.
- [x] Implement internal versioned registration submission and review, with
  moderation list/detail/review routes.
- [x] Implement version-scoped roster/account link and removal requests,
  moderator review routes, and their upload authorization rules.
- [x] Retain exact team-profile versions in release participation records.
- [x] Add a team-management interface for names, descriptions, websites,
  short codes, and individually added roster names, preserving existing logo
  IDs and allowing empty rosters.
- [x] Add team logo upload/selection, management previews, and version-checked
  removal; public delivery rechecks team visibility and serves only the team's
  current scoped logo.
- [x] Expose authenticated team registration submission and build its
  submission interface, preserving the exact submitted profile version.
- [x] Add a team-registration moderation interface for queue, detail, and
  version-checked review, with status/search filters and current-profile
  re-review.
- [x] Add direct account-member management for team managers, preserving
  historical account-link audit data while making removals effective immediately
  across profile versions and drafts.
- [x] Add work-to-team assignments, management UI, and current-membership
  authorization for page uploads, ZIP imports, and delivery files and links,
  including existing drafts. Empty teams and managed works without a current
  assigned member cannot upload; works with no assignment history retain the
  documented compatibility behavior.
- [x] Add public team discovery and profile presentation restricted to
  eligible approved profile versions, with public release statistics and
  visibility-checked current logos. When registration history exists, only the
  current profile version with an approved request is public; legacy teams
  without registration history retain public visibility.
- [x] Add grant-gated deleted-team lists, confirmations, conflict recovery,
  and observed delete/restore/permanent-delete controls.

### 10.5 Translation releases, reader, and wiki

- [x] Provide release drafts, version-scoped checklist items, credits,
  participating teams, submission, and moderation routes and interfaces.
- [x] Provide bounded image uploads, picture-only ZIP imports, page ordering,
  removal, and a private draft reader preview.
- [x] Require approval of the exact submitted version before publication;
  materialize the archive and manifest as part of publication.
- [x] Serve published reader metadata, page images, and archives with live
  visibility and scoped-file checks.
- [x] Implement orientation-aware reader and draft-preview layouts,
  arrow/keyboard/touch navigation, and persisted signed-in reader preferences.
- [x] Offer fit-to-screen sizing for published reader pages and spreads, with
  account preferences available in the profile when FanSub is enabled.
- [x] Render authenticated draft-preview images without relying on blob URLs
  blocked by the site's content security policy.
- [x] Verify an existing uploaded draft image and landscape spread in the
  updated browser preview.
- [x] Serve draft-preview images through page-specific, 60-second expiring
  URLs instead of embedded data URLs; authorize link issuance and test expiry.
- [x] Show draft and published release states as badges in the release list
  and selected release details.
- [x] Replace manual locale-code inputs throughout FanSub with human-readable
  locale selectors, preserving the exact selected and existing draft locales.
- [x] Verify published reader images end to end in the updated running
  application: the initial page, next-page navigation, and a two-page spread
  all loaded as rendered images.
- [x] Implement wiki drafts, publication, management, and public reading with
  stable inline cross-links and target visibility checks.
- [x] Show approved team memberships and explicitly credited public IPs and
  works on user profiles; provide account selection in the release editor.
- [x] Add shared HTTP(S) and magnet address validation; preserve existing
  catalog-link HTTP(S) behavior.
- [x] Add version-scoped release delivery records, provider migrations, and
  version-copy and retained-file lifecycle handling for direct files and links.
- [x] Add bounded, team-authorized direct file uploads and version-checked
  management of HTTP(S) and magnet links; freeze them on submission.
- [x] Make publication accept approved non-page releases with available delivery
  items, while retaining atomic page archive creation for page-based releases.
- [x] Restrict page mutations and page UI to manga and visual novels, including
  work-kind changes and concurrent edits.
- [x] Add moderation visibility for the exact submitted version's delivery
  items and authorized access to its uploaded files.
- [x] Add visibility-checked public release metadata and file downloads for
  non-page releases, including localized links from catalog surfaces.
- [x] Add format-appropriate editor and public presentation for uploaded files,
  HTTP(S) links and magnets, without requiring an image-page sequence.
- [ ] Publish versioned API/data contracts and schemas for these changes,
  preserve existing page contracts, and test SQLite, PostgreSQL, access,
  versioning, failure recovery, and both frontend locales.
- [x] Add release-page and delivery-item deleted-list, restore,
  permanent-delete, and ordinary deletion UI using observed lifecycle
  snapshots, with concurrency safety audited as described in section 10.7.
- [x] Make wiki, catalog-link, and draft-delivery lifecycle-token snapshots
  transaction-consistent; reject wiki lifecycle mutations when referenced
  owners are no longer visible. PostgreSQL weak-transaction and SQLite
  hidden-owner regressions cover these checks.
- [ ] Complete lifecycle-safe UI and route coverage for wiki and other remaining
  versioned lifecycle endpoints before treating their UI as concurrency-safe;
  track mutation invariants in section 10.7.

Draft edits carry current pages, checklist items, credits, and participating
teams forward atomically, retaining their applicable restrictions and locales.
A populated draft cannot change work unit or language; hidden or invalid
source items reject the edit. The release-credit version constraint upgrade
rejects legacy credits without a version; operators must resolve those records
using verified release history before retrying migration.

### 10.6 News, forum, and download integration

- [x] Add module-neutral content-link providers and FanSub target resolution.
- [x] Link news categories to IPs and forum threads to IPs, news, and downloads.
- [x] Link published translation releases from news and show per-user thanks
  and the list of thankers.
- [x] Verify browser workflows for managing and viewing News release links and
  Forum content links, submitting and viewing translation thanks, and hiding
  links to newly hidden targets.
- [x] Verify link and thanks behavior with disabled modules: disabling FanSub
  hides the release link and thanks UI while leaving the News article
  available; the thanks API returns no release and the FanSub catalog API is
  unavailable. Re-enabling FanSub restores the link and thanks UI.

### 10.7 Lifecycle concurrency and file cleanup

- [x] Define a durable observed lifecycle token: Core stores a monotonically
  increasing generation per audited entity row and advances it with each
  soft-delete, restore, or hard-delete save. This state is independent of
  deletable audit-log history, so unversioned operations also invalidate an
  earlier token.
- [x] Apply observed lifecycle snapshots and stale-token checks to IPs, works,
  shared genres, catalog aliases, and work relationships; read manager-list
  snapshots in serializable transactions.
- [ ] Enforce the token atomically for delete, restore, and hard delete;
  reject stale requests after delete-restore-delete cycles as well as
  concurrent edits and hidden-owner changes. Common versioned commands now
  require `DatabaseTransactions.BeginSerializable`, including when nested;
  PostgreSQL tests verify weak ambient transactions are rejected and lifecycle
  mutations roll back with their caller transaction. A catalog-group
  delete-versus-edit race also verifies PostgreSQL aborts the delete when the
  competing edit commits first. SQLite rejects the competing write while the
  edit transaction is open, and the stale delete conflicts after that edit
  commits; API exception handlers map PostgreSQL serialization/deadlock and
  SQLite busy/locked failures to HTTP 409. Wiki lifecycle mutations also use a
  serializable transaction and reject pages whose referenced owners are no
  longer visible; wiki, catalog-link, and draft-delivery lifecycle snapshots
  are read serializably. Observed wiki and catalog-link delete-versus-edit
  races are covered on SQLite and PostgreSQL.
- [x] Apply observed lifecycle snapshots, stale-token checks, and
  owner/reference-protected mutations to catalog groups.
- [x] Audit team lifecycle commands: delete, restore, and observed mutations
  use serializable transactions; permanent deletion checks retained references
  and removes scoped logo metadata. Observed delete-versus-edit races and
  delete/restore/delete ABA coverage now run on SQLite and PostgreSQL. Legacy
  non-observed routes remain compatible but do not carry stale-token protection.
- [x] Audit release and release-page lifecycle paths for the same guarantee.
  Release management now reads lifecycle snapshots serializably, uses observed
  delete/restore/permanent-delete routes, and covers delete/restore/delete ABA
  and delete-versus-edit races on SQLite and PostgreSQL. Permanent deletion
  rejects retained FanSub child records, archived pages, and any release with
  published version history, and does not clean scoped files on rejection.
  Published history preserves Core NewsThanks references without requiring a
  cross-database query. Release-page lifecycle snapshots are read serializably;
  archive- or submission-referenced pages cannot be permanently deleted, and
  hard deletion rechecks the visible owner chain. Keep compatible routes for
  existing unversioned clients; do not claim stale-token protection for
  requests without a token.
- [x] Add grant-gated deleted-alias lists, confirmations, conflict recovery,
  and delete/restore/permanent-delete controls to IP and work alias managers.
- [x] Add grant-gated deleted-relationship lists, confirmations, conflict
  recovery, and delete/restore/permanent-delete controls to relationship
  management.
- [x] Add grant-gated deleted-unit lists, confirmations, conflict recovery,
  and observed delete/restore/permanent-delete controls to work-unit
  management; require visible owners and preserve reference checks and cover
  cleanup.
- [x] Add a grant-gated deleted-page list, confirmations, conflict recovery,
  and observed delete/restore/permanent-delete controls to the release editor;
  keep deleted pages out of the draft preview.
- [ ] Add grant-gated deleted-record lists, confirmations, conflict recovery,
  and delete/restore/permanent-delete controls to the other remaining
  management surfaces.
- [x] Make permanent owner deletion clean up all its scoped VFS metadata in
  the same serializable transaction, including IP header images, team logos,
  release pages, and release archives where applicable.
- [x] Recheck the live owner and version in a serializable transaction before
  attaching IP header images and catalog covers; commit the file association
  with the owner update and roll back VFS metadata when that update fails.
- [ ] Ensure file writers verify a live owner in a serializable transaction;
  cover upload-versus-delete races, cleanup rollback, retained references,
  and delayed physical VFS reconciliation. Direct release-page uploads now
  attempt scoped-file cleanup after any post-write failure; a SQLite
  and PostgreSQL regression cover attachment failure after transaction
  rollback. Release-delivery uploads also use scoped-file cleanup on failure,
  including a failed post-attach scope check, covered on both providers.
  IP/work cover and IP header uploads recheck their owners inside a serializable
  transaction; SQLite regressions verify no file is stored when an owner
  disappears before that recheck, including an IP deletion during a paused
  header-upload body read. Broader concurrent owner-delete and rollback
  coverage for every writer remains open. Physical content reclamation still
  relies on VFS reconciliation.
- [ ] Test lifecycle ABA sequences, simultaneous operations, hidden latest
  versions, and reference-protected permanent deletion on SQLite and real
  PostgreSQL. Release-page delete/restore/delete ABA and stale-restore
  rejection, plus observed delete-versus-reorder races, are now covered on
  SQLite and PostgreSQL. Observed delivery-item delete-versus-release-edit
  races are also covered on both providers.

### 10.8 Contracts and operator guidance

- [ ] Inventory management and workflow routes without a versioned API
  specification; document their actual request, response, grant, and error
  contracts in both documentation languages with matching schemas.
- [ ] Keep FanSub API and schema contracts at 1.0.0 during module development
  stage 1; document compatibility, migrations, and HTTP examples.
- [ ] Document operational setup, grant assignment, moderation, upload limits,
  lifecycle recovery, and VFS reconciliation for completed workflows.

### 10.9 Validation for each remaining feature

- [ ] Add focused frontend and route tests for grants, localization, stale
  responses, unsaved edits, validation, errors, and conflict recovery.
- [ ] Add persistence and visibility tests on SQLite and disposable real
  PostgreSQL whenever queries, schema, persistence, or lifecycle behavior
  changes; cover upgrades and existing data for migrations.
- [x] Test catalog-alias lifecycle snapshots and stale-token conflicts on
  SQLite, and lifecycle-token list projection on real PostgreSQL integration
  tests.
- [x] Test relationship lifecycle snapshots and ABA conflicts on SQLite,
  hidden-owner mutation rejection on SQLite, and lifecycle-token snapshots and
  restore on real PostgreSQL integration tests.
- [x] Test catalog-group observed lifecycle snapshots, owner visibility, and
  serializable transaction requirements on SQLite and PostgreSQL.
- [x] Test a catalog-group observed delete racing a versioned edit on SQLite
  and PostgreSQL; SQLite rejects the competing writer, and PostgreSQL aborts
  the delete when the edit commits first.
- [x] Test a wiki observed delete racing a versioned edit on SQLite and
  PostgreSQL; both reject the stale delete and retain the edited version.
- [x] Test wiki lifecycle rejection for hidden referenced owners and verify
  wiki, catalog-link, and draft-delivery snapshots reject weak PostgreSQL
  transactions.
- [x] Test a catalog-link observed delete racing a versioned edit on SQLite
  and PostgreSQL; both reject the stale delete and retain the edited version.
- [x] Verify release-page permanent deletion rejects submitted versions and
  hidden owner chains without cleaning scoped files.
- [x] Verify API handling maps PostgreSQL serialization/deadlock and SQLite
  busy/locked failures to HTTP 409, including Entity Framework-wrapped failures.
- [ ] Run affected tests, schema/specification checks where applicable, and
  `git diff --check`; report unavailable infrastructure as a validation gap.
- [x] Verify catalog-alias delete, deleted-list, restore, and permanent-delete
  flows in the authenticated preview; clean up temporary aliases.
- [x] Verify shared-genre lifecycle in the authenticated preview: create,
  delete, deleted-list visibility, restore, and permanent deletion; clean up
  the temporary genre.
- [x] Verify work-relationship lifecycle in the authenticated preview: create,
  delete, deleted-list visibility, restore, delete again, and permanent
  deletion; clean up the temporary relationship.
- [x] Verify work-unit lifecycle in the authenticated preview: create an
  episode, delete it, confirm deleted-list visibility, restore it, delete it
  again, and permanently delete it; confirm it is absent from both lists.
- [x] Verify catalog-group lifecycle in the authenticated preview: create an
  empty season, delete it, confirm deleted-list visibility, restore it, delete
  it again, and permanently delete it; confirm it is absent from both lists.
- [x] Verify affected public and management browser flows, including
  responsive layouts and sites that do not install FanSub.
