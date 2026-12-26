# FanSub operations

## Deployment and configuration

Enable FanSub only in a host that includes the module, and apply the provider's
FanSub database migrations through the deployment's normal migration process
before exposing its routes. Keep the module disabled in hosts that do not
install FanSub.

FanSub's `FanSub` configuration section controls upload and image limits. The
defaults are:

| Setting | Default | Validated maximum |
| --- | ---: | ---: |
| `MaxPageImageBytes` | 10 MiB | 128 MiB |
| `MaxReleaseArchiveBytes` | 128 MiB | 128 MiB |
| `MaxReleaseImportBytes` | 64 MiB | 128 MiB |
| `MaxReleaseImportExpandedBytes` | 128 MiB | 256 MiB |
| `MaxReleaseImportPages` | 500 | 1,000 |
| `MaxDecodedPagePixels` | 4,000,000 pixels | 100,000,000 pixels |

Values must be positive and within the validated maximum. The application
returns the relevant configured limit in `413` responses; use those response
values when configuring clients and any request-size limits in front of the
application. Import limits apply separately to the compressed archive,
expanded content, each page image, and page count.

## Grant assignment

Grant access through the normal access-management interface and assign only
the actions required by each role:

| Grant area | Typical responsibility |
| --- | --- |
| `FanSubCatalogManagement.Read/Write/Delete` | Browse or manage catalog records. |
| `FanSubTeamManagement.Read/Write/Delete` | Browse or manage teams and team profiles. |
| `FanSubTranslationManagement.Read/Write/Delete` | Read published translations; edit drafts and deliverables; delete draft content. |
| `FanSubWikiManagement.Read/Write/Delete` | Read or manage wiki pages. |
| `FanSubTeamRegistrationModeration.Manage` | Review team-registration submissions. |
| `FanSubTeamMemberAccountModeration.Manage` | Review team member/account changes. |
| `FanSubReleaseSubmissionModeration.Manage` | Review translation release submissions and access their submitted delivery files. |
| `RawDatabase.Manage` | Access deleted-record lists, restore records, or permanently delete them where those routes are available. |

Moderation grants are separate from ordinary write grants. Do not assign
`RawDatabase.Manage` to routine editors: it exposes deleted data and enables
irreversible operations.

## Release moderation

Use the release-submission management list to filter and review submissions.
Review requests must include the observed submission version; stale or
non-current submissions cannot be reviewed successfully. The supported
decisions are ChangesRequested, Approved, and Rejected; Pending is the initial
unreviewed status. Only the release-submission moderation grant authorizes
review. A submission refers to the exact release/team versions submitted, not
later edits.

## Lifecycle recovery

For soft-deleted records, use the relevant deleted-record list and the observed
delete/restore/permanent-delete action exposed by the management UI. Requests
that include an observed version and lifecycle token reject stale state with
`409`. On conflict, refresh the list or lifecycle observation, verify the
record and owner are still appropriate, and have the operator choose whether
to retry. Do not automatically replay a stale destructive request.

Permanent deletion is irreversible and can be rejected while records remain
referenced, published, archived, or otherwise retained. In particular, keep
release history and files intact when a release has published versions.
Permanent deletion only cleans up scoped file metadata after the ownership and
reference checks succeed; it is not a recovery mechanism for a failed upload.

## VFS cleanup

FanSub stores uploaded content through Core's VFS. Do not remove content files
directly from the storage backend: that bypasses VFS metadata and can break
live releases. Failed or rolled-back uploads may leave unreferenced physical
content for reconciliation.

Core registers the `core.vfs-cleanup` scheduled action. Configure or invoke it
through the host's normal schedule-management process. The reconciler uses
per-file locking, removes recognized stored paths that have no corresponding
VFS metadata, and leaves unrecognized paths untouched. Review the scheduled
action result (`Examined`, `Removed`, and `Unrecognized`) when diagnosing
storage cleanup; reconciliation requires its own transaction and must not be
invoked inside an existing database transaction.
