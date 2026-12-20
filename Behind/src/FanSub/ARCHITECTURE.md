# FanSub module architecture

**Status:** Proposed architecture  
**Last updated:** 2026-12-19

## 1. Purpose

FanSub is an optional, standalone module for cataloguing manga, anime series,
anime films, OVAs, and visual novels; presenting their related works; tracking
localized translation work; and reading authorized page-based releases.

The module is a catalog and reading experience, not a metadata mirror of
third-party databases. AniDB and Anime News Network are outbound reference
sources only. Catalog metadata is entered and maintained locally.

## 2. Decisions and boundaries

The design reflects these product decisions:

- The catalog covers manga, anime series, anime films, original video
  animations (OVAs), and visual novels. No additional catalog kind is currently
  requested.
- AniDB and Anime News Network references store identifiers and outbound links;
  FanSub does not import or synchronize their metadata.
- Translation work is tracked as task/page checklists for each work unit and
  locale. Progress is derived from completed checklist items.
- A browser-based release editor assembles and previews authorized page
  releases; it does not edit image pixels.
- The editor can import a ZIP whose file entries are supported pictures only;
  imported pictures become an ordered draft page sequence.
- Each published localized work-unit release has a persisted ZIP of its
  finalized pages and a separate, versioned internal manifest.
- ZIPs use the existing disk-backed VFS. Its current API passes file contents
  as `byte[]`, and the common form-upload helper buffers a complete upload in
  memory; configurable size bounds protect transient process memory and ZIP
  processing, not the VFS's ability to store files on disk.
- FanSub owns its wiki. Wiki pages may link to Core articles, but FanSub does
  not own or duplicate those articles.
- Age restrictions use the platform's existing account-age and
  content-restriction policy.
- Legal purchase links are catalogued separately from files served by FanSub.

**Distribution boundary:** FanSub must not host or serve copyrighted material
without explicit authorization to distribute it. A release without an
applicable, current authorization record is not downloadable or readable
through FanSub. The product request for hosting material without distribution
authorization is outside this architecture's scope. A purchase link does not
grant FanSub permission to host a copy.

Discussion groups, reviews, automatic metadata imports, and additional catalog
kinds are not part of the current scope.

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
work or adaptation. An IP can relate to manga, anime series, films, OVAs, and
visual novels without treating those adaptations as interchangeable. Each
work has a specific kind and may have ordered work units, such as episodes,
chapters, or volumes. The exact unit hierarchy should be selected per kind;
do not force every kind into a manga-only chapter model.

The catalog includes:

- IP and work names, descriptions, aliases, genres, and age classification.
- Typed relationships between related works, with a relationship kind (for
  example, adaptation, sequel, or source work).
- External references such as AniDB and Anime News Network identifiers and
  URLs.
- Retail links for legally purchasing relevant chapters, volumes, discs,
  collections, or downloads, where available.
- Cover and header artwork stored as FanSub-owned file metadata, subject to
  the same authorization and access checks as other hosted material.

Genres are shared catalog records assigned to IPs and works. A work's effective
genres include both its direct assignments and its parent IP's assignments,
with each genre listed once.

Use rich domain records/value objects for kinds, relationship types, locales,
credits, and other domain concepts. Entities use `VersionedKey<Guid>` and
immutable/versioned saves through the common versioned-command contracts.
Creation and update timestamps come from the audit log; do not add entity
timestamp columns.

### 4.2 Translation releases and progress

A release is scoped to a work unit and a locale. A release can contain the
page/image sequence presented by the reader, a checklist of translation tasks
or pages, and contributor credits.

The browser-based release editor assembles and manages this release: upload
authorized page images or import them from a picture-only ZIP, order or remove
pages, edit release metadata and checklist/credits, preview the result in the
reader, and publish it. Imported pages initially follow the file-entry order
in the ZIP and can be reordered in the editor. The initial editor does not
create or alter image pixels (for example, crop, rotate, or annotate). Draft
edits create new immutable versions rather than mutating a published version.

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

### 4.3 Rights and purchase links

Retail purchase links are informational catalog entries and are not file
access grants. Hosted releases require an explicit authorization record that
covers the material and its distribution. The model must distinguish at least
unreviewed, authorized, expired, and withdrawn states; only the authorized
state can permit serving a release. Authorization management is restricted to
designated, least-privilege grants. Expiration, withdrawal, or deletion of
authorization must immediately prevent subsequent reads and downloads.

The module must not provide a workflow for bypassing copyright controls,
obtaining unauthorized copies, or presenting unlicensed material as
authorized. The authorization model records the basis and scope needed by
operators; it does not itself establish that permission exists.

### 4.4 Wiki and Core article references

Wiki pages are FanSub-owned, versioned, localizable content. They can refer to
catalog IPs and works and link to Core articles by stable URLs. Store a link
reference rather than a Core entity foreign key or a dependency on Core
database types. A link does not copy Core article content or grant access to
it; Core remains responsible for resolving and authorizing its own articles.

Wiki publication and editing use FanSub's own publication state and grants.
While a new draft is being edited, readers continue to see the last published
version until a newer version is published.
The wiki is not a discussion-group or forum feature.

## 5. Editor, reader, and presentation

### Release editor

The editor is scoped to one work unit and locale at a time. It manages the
ordered page sequence used by both the reader and the downloadable archive,
along with release metadata, translation checklist items, and contributor
credits. Authorized editors can preview the draft using the reader's
single-page and spread modes before publishing. The editor is an assembly and
release-management tool, not a drawing or bitmap-editing application.

Page uploads use FanSub-specific VFS types and are attached to the exact
release/work-unit owner as soon as it is known. Only authorized material may
be uploaded or used in a release. Publishing is permitted only while a
current authorization covers the release. A published release version is
immutable; further edits produce a new version and a new materialized
download.

### Reader

The reader supports two page presentations:

1. A single-page, full-width view.
2. A two-page spread for landscape reading.

The page sequence and its presentation derive from the authorized release.
Reader APIs and file routes must apply publication, release authorization,
age/content restrictions, and caller permissions consistently; knowing a
file identifier is never sufficient authorization. Reader preferences must
not weaken access checks. Reading direction, keyboard/touch controls, and
per-user preference persistence remain implementation decisions to settle
before the reader UI contract is finalized.

### Header widget

The module descriptor declares the header widget through
`ModuleDescriptor.Widgets`. Its key is module-prefixed (for example,
`fansub.header`) and its model path is under FanSub's frontend path (for
example, `modules/fansub/models/widgets`). It selects a random eligible IP
with at least one usable header image and links to that IP's catalog page.

Eligibility is evaluated after publication, authorization, age/content
restriction, and access filtering. The widget must not reveal hidden IPs or
images through selection, response data, or timing. It follows the same
visibility and authorization as FanSub pages, renders safe content, and
disposes any invalidation subscriptions or timers. If there is no eligible
IP, it returns no widget content rather than an inaccessible or fabricated
item.

## 6. Access control and publication

Declare FanSub grant areas in its module descriptor so they participate in
the platform `AccessCatalog`. Define least-privilege grants for catalog
reading/curation, wiki editing/publication, translation management,
authorization management, and any restricted release access that the
product requires. Exact grant names and default-role assignments belong to
implementation review; production checks must use `AccessCatalog` and
`ModuleCatalog`, not Core-only built-in access lists.

Every public page, API query, widget, image, and download must enforce:

- FanSub module availability.
- Publication and soft-deletion state.
- The applicable account-age/content-restriction policy.
- The relevant resource-level grant or restriction.
- The release's current distribution authorization, for hosted content.

Management endpoints separately enforce management grants. Listing deleted
records, restoring them, and permanently deleting them are management
operations; ordinary deletion is soft deletion.

## 7. Files, APIs, and frontend

All uploaded files are managed through `IModuleFiles`, using FanSub-specific
VFS types and exact owner scope. Assign a file's parent as soon as the owner
is known. Use scoped list/get/open operations and authorize the owning
resource separately. Serve each FanSub file kind under a FanSub-specific URL
(for example, `/fansub/pages/images/<id>` for page images and
`/fansub/downloads/<id>` for generated archives), never through another
module's URL. File availability and authorization are checked when the file
is served, not only when its link is generated.

Permanent owner deletion calls `IModuleFiles.DeleteScoped` in the same
serializable transaction. Writers check that the owner remains live in a
serializable transaction; physical file cleanup is left to VFS reconciliation.

### Picture-only ZIP import

The editor accepts ZIP archives as an input convenience for creating a draft
page sequence. Every non-directory file entry must be a supported picture;
reject archives containing a manifest, text file, nested archive, or any
other non-picture entry. Directory entries may organize pictures but do not
become pages. Preserve the ZIP's entry order for the initial page sequence;
the editor can then reorder pages before publication. Importing an archive
does not publish the release or bypass its authorization requirements.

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
returns its ordered images only after every entry passes. It does not authorize
material or store files. Import callers must enforce the compressed-size bound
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
enforce grants and material authorization. Future endpoints must use the
FanSub descriptor configuration mechanism for import bounds; do not hard-code
operational limits.

### Materialized release ZIP

Every published, authorized localized work-unit release has one downloadable
ZIP artifact containing the finalized page images in reader order under their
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
This is a working-memory safeguard, not a disk-storage limitation. Declare
the setting and its default of 128 MiB and validator through
`ModuleDescriptor.ConfigurationFields`; do not hard-code an operational
limit.

The internal common-library ZIP builder accepts an ordered page sequence and a
caller-supplied output bound. It returns ZIP bytes and a separate in-memory
manifest, rejecting unsafe or duplicate filenames. It does not validate image
contents, persist the archive or manifest, publish a release, or authorize its
caller. Publishing remains to be implemented. `fansub.json` declares the
reloadable output, import and image limits, but callers must supply the
current options explicitly; existing operations do not yet read them directly.
No bundled site installs FanSub yet.

Do not make the release downloadable or reader-visible as published until
the complete archive has been stored and attached. If materialization fails,
leave the release unpublished and report the failure to the editor. A later
edit creates a new release version and archive; a download request must verify
that the artifact corresponds to the currently published version. A withdrawn
or expired authorization, permission change, or age/content restriction
change takes effect at download time even when an archive already exists.
The ZIP is an output format, not a source of truth: the versioned release,
ordered page records, and VFS page files remain authoritative.

Web routes are declared in `ModuleDescriptor.Routes`; module-owned
administration pages, menu entries, services, and frontend assets are declared
in the descriptor. Keep frontend models, views, and locale resources under
`Frontend/modules/fansub/`. Expose user-visible text through the module locale
files and describe features without prefixing them with the module name.
Route families should cover catalog browsing/details, authorized
reader access, wiki viewing, archive downloads, picture-only ZIP import, and
separately authorized management of catalog, releases, checklists, and wiki
content. Exact request/response shapes are not defined in this planning
document; define and version those contracts when they are designed.

Declare configuration files and their fields/defaults/validators through the
module descriptor. The bundled `Behind.Web.Tools` generates optional-module
startup configuration from the installed descriptor. Keep disabled modules'
configuration editable, and do not expose secrets as structured settings.
Do not add module-specific defaults to Core.

## 8. Persistence, audit, and administration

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
versioning, audit, authorization-sensitive queries, and file-scope behavior.

## 9. Reliability, security, and validation

- Filter publication and deletion state before paging public catalog results.
- Keep authorization predicates in database queries where practical; do not
  fetch unauthorized content and filter it only in the frontend.
- Apply age/content checks to related-work links and widgets as well as direct
  detail pages, so secondary surfaces cannot bypass restrictions.
- Use bounded file reads where appropriate and return the repository-standard
  not-found/forbidden outcomes without disclosing whether a protected release
  exists.
- Ensure a withdrawn or expired authorization, soft deletion, or permission
  change takes effect on subsequent requests; do not rely on expiration-only
  caches for invalidation.
- Use `Option<T>` for missing values, immutable records, async APIs, and the
  repository's functional helpers. Add extension methods using the new C#
  `extension(...)` syntax in files ending with `Extensions`.
- Keep tunable behavior in module configuration rather than hard-coded
  operational limits.

Tests should cover domain relationship and checklist-progress rules, multiple
locales and per-unit credits, editor page ordering and draft/published
versioning, descriptor registration, publication and authorization filtering,
age/access restrictions, widget eligibility, file scope, picture-only ZIP
import ordering and rejection of invalid, non-picture, and over-limit entries,
atomic import failure behavior, archive manifest and page order, archive
materialization failures/size bounds/stale-version rejection, and
soft-delete/restore/hard-delete behavior. Persistence and migration
regressions require the repository's SQLite tests and real PostgreSQL
Testcontainers integration tests; do not silently skip container failures.

## 10. Implementation sequence

1. [ ] Agree on the remaining reader interaction decisions and the exact
   authorization evidence/operations workflow.
2. [x] Define domain records, value objects, context interfaces, and migration
   ownership for IPs, works, relationships, and work units.
3. [x] Add release/localization/checklist/credit and authorization records, with
   domain and persistence tests.
4. [ ] Add catalog/wiki queries and management commands, descriptor grants,
   routes, audit labels, Raw Database support, and locale resources.
   Paged internal reads for IPs, works, work units, relationships, and
   releases are available; they require callers to enforce grants and
   publication before public use. Relationship reads require both works and
   IPs to be visible; release reads require a visible unit, work, and IP.
   Internal single-item reads apply the same visibility rules; wiki detail
   reads return only the current visible draft. These are management reads,
   not public or authorization-checked release endpoints.
   Internal checklist and release-credit reads are scoped to the current
   visible release version. Checklist progress is derived over all visible
   items in that version, not just the current page; an empty list is untracked.
   Catalog-credit reads and commands cover IP, work, and work-unit scopes,
   with visible current owners; a credit cannot move between scopes or owners.
   Internal catalog-link reads and commands cover the same owner scopes for
   AniDB and Anime News Network references and informational retail URLs.
   Each reference stores an external identifier; retail links grant no hosting
   or distribution rights. Callers must enforce management grants and
   publication before exposing links.
   Internal alias commands and paged reads cover IPs and works, check the
   current visible owner chain, and preserve versioned alias history.
   Callers must enforce management grants and publication before exposure.
   Shared genres and their IP/work assignments have internal versioned
   management commands and paged reads. Work reads combine direct and
   inherited IP genres, deduplicating by genre identity after visibility checks.
   Internal IP, work, work-unit, relationship, and release commands support
   version-checked updates and deletion. IPs and works include optional
   plain-text descriptions; legacy rows receive an empty description during
   migration. Drafts are complete replacements and must explicitly include a
   description, including an empty string when clearing one. Work writes check
   for a live IP; work-unit and relationship writes check their live works and IPs, and
   release writes check the entire unit/work/IP chain in a serializable
   transaction. Release saves create draft versions only; restoring an existing
   release preserves its recorded status and does not authorize distribution.
   Editing a draft carries its current pages, checklist items, and release
   credits forward atomically as new logical items, preserving their direct
   age restrictions and content locales. A populated draft cannot change its
   work unit or language, and inaccessible or invalid source items reject the
   update rather than being silently omitted.
   Internal checklist and release-credit commands write only against the
   globally latest visible draft release, even when a newer release version is
   hidden by content filters. An item cannot move between release versions;
   once its release is no longer the current draft it is frozen, including
   deletion and restoration. Publishing must preserve or materialize the
   relevant version-scoped checklist and credits. Internal release-page
   records reference files scoped to the release and retain their exact release
   version and position. Their draft commands and reads require a visible
   current draft. Internal page uploads validate image contents and configured
   limits before saving the scoped file and page record transactionally;
   callers must use a context without pending changes, bound the upload before
   buffering, and enforce grants and material authorization. Internal preview
   reads resolve the file through the current visible draft page and apply
   scoped, bounded file access; callers must separately enforce grants and
   material authorization. Internal ZIP imports add an ordered page sequence
   atomically to an empty current draft, and internal page reordering requires
   a complete version-checked permutation. Neither operation authorizes its
   caller or provides public serving. Historical page records remain
   immutable while the release is live. Internal authorization
   submissions create and edit only unreviewed records, validate their owner
   chain, and do not approve distribution. Authorization summaries exclude
   sensitive evidence and still require an appropriate management grant. An
   internal draft-detail read includes sensitive evidence and must only be
   used after enforcing the management grant and module availability. An
   internal work-unit check evaluates visible, current authorization status
   and time windows; it does not by itself establish material scope or grant
   access to content.
   Approval, withdrawal, and the associated evidence workflow are out of scope
   until explicitly requested. Existing distribution requirements remain
   separate from this deferred workflow.
   Localized wiki pages have versioned internal drafts, publication, and
   paged and single-item published-version reads. Editing a published page creates a new draft
   while the last published version remains visible. Publication creates a
   new immutable version from the current draft. These internal operations do
   not enforce grants or module availability and do not provide public routes;
   callers must enforce the appropriate permissions. Catalog and
   Core articles can be referenced by URL without a Core database dependency.
   Permanent release deletion removes its scoped page-file metadata after page
   records have been permanently removed. Future archive writers must add
   scoped cleanup for their own file type.
   IP, work, and work-unit
   files use the `FanSubIntellectualProperties`, `FanSubWorks`, and
   `FanSubWorkUnits` VFS types. Internal artwork operations check the visible
   owner chain in a serializable transaction, use exact scoped VFS operations,
   and require callers to enforce grants and publication. Upload callers must
   enforce a configured size bound before buffering; there is not yet a public
   file route or a cover/header selection workflow.
   The release-credit version constraint upgrade rejects existing release
   credits with no version; operators must resolve those records using
   verified release history before retrying the migration.
5. [ ] Add the scoped page editor and reader preview, followed by VFS upload,
   picture-only ZIP import, authorization-checked serving, and delete flows.
6. [ ] Materialize and persist versioned release ZIPs through `IModuleFiles`;
   validate size-bound failures, stale-artifact handling, and access checks.
7. [ ] Implement the two reader modes and authorization-filtered header widget.
8. [ ] Install FanSub in selected site catalogs and their host Tools/database
   migrators; verify sites without FanSub remain unchanged.

## 11. Remaining decisions

Before freezing the reader or management UI contracts, decide:

- Reading direction and whether it is inferred per work or selected per
  reader/session.
- Page navigation controls and whether reader preferences are persisted.
- The operator workflow and evidence reference required to approve, expire,
  or withdraw distribution authorization.
- Whether restricted release downloads are limited to grants, or also need
  per-user/per-release assignments.

These decisions do not change the stated boundary that FanSub serves hosted
content only when distribution is explicitly authorized.
