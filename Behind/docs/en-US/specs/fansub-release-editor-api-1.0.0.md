# FanSub release editor API 1.0.0

Status: current. All routes below require an authenticated identity with
`FanSubTranslationManagement.Write`. No FanSub catalog/team management,
PrivateMessage, or Users grants are required for editor discovery.
Draft discard additionally requires `FanSubTranslationManagement.Delete`.
The existing draft-page deletion route separately requires that delete grant.
The versioned JSON Schema for the page and delivery payloads below is
[`fansub-release-editor-api-1.0.0.schema.json`](../../schemas/fansub-release-editor-api-1.0.0.schema.json).

## Publishing submitted drafts

`POST /fansub/manage/releases/{id}/publish` accepts `{"expectedVersion": 1}`.
An approved submission can be published by a translation editor. If the
submission is pending, a moderator who is a current linked member of at least
one participating team can approve and publish it in one transaction. Other
review states are not automatically approved. If publication fails, the
automatic approval is rolled back.

For direct publication, an approved or removal-pending account link from an
older team profile remains eligible when the linked roster name is present in
every subsequent profile through the current one. A removed link, a later
removal of the account, an intervening roster departure, or reassignment of
the member to another account prevents reliance on the older link.

## Completing a draft

`POST /fansub/manage/releases/{releaseId}/complete` accepts
`{submitterTeamId,releaseVersion}` and requires the translation-write grant
and a signed-in account. It submits the exact current draft. If the caller
also has `FanSubReleaseSubmissionModeration.Manage` and current linked
membership in a participating team, it approves and publishes in the same
transaction. Otherwise it creates a Pending submission without publishing.
Success returns `200` with `{id,version,published}`: the ID and version identify
the publication when `published` is true, or the submission otherwise.
Failed approval or publication rolls back the submission as well.

The checklist response's `canPublishImmediately` reports that
moderation-and-membership eligibility; it is not a promise that draft
validation or publication will succeed. All draft, team-registration,
checklist, file, and observed-version checks still apply. Stale or rejected
operations return `409`; configured file-size failures return `413` with
`{maxBytes}`. The original `/submit` route only submits and remains available.

## Discarding a draft

`POST /fansub/manage/releases/{id}/discard` accepts
`{"expectedVersion": 1}` and returns `{id,version}`. It atomically verifies
the current draft version, including when submitted. A stale version returns
`409`; a missing release returns `404`. The old submission remains in review
history as stale and cannot be reviewed or used for publication.

If a previous publication exists, it and its original pages and archive remain
public. Management shows the publication with the new concurrency version; a
new draft starts from that publication. Otherwise the discarded draft disappears
from management and another draft for the same part and language can be
created. Discard does not permanently erase historical data or files.

## Lifecycle concurrency

`GET /fansub/manage/releases/{id}/lifecycle` returns the current
`{version,isDeleted,lifecycleToken}` observation. Use all three fields to
build observed lifecycle requests:

| Method and route | Grant | Contract |
| --- | --- | --- |
| `POST /fansub/manage/releases/{id}/delete/observed` | `FanSubTranslationManagement.Delete` | `{expectedVersion,expectedLifecycleToken}` |
| `POST /fansub/manage/releases/{id}/restore/observed` | `RawDatabase.Manage` | `{expectedVersion,expectedLifecycleToken}` |
| `POST /fansub/manage/releases/{id}/hard/delete/observed` | `RawDatabase.Manage` | `{expectedVersion,expectedLifecycleToken}` |
| `GET /fansub/manage/release-credits/{id}/lifecycle` | `FanSubTranslationManagement.Write` | Returns the current credit observation. |
| `POST /fansub/manage/release-credits/{id}/delete/observed` | `FanSubTranslationManagement.Write` | `{expectedVersion,expectedLifecycleToken}` |

Observed operations reject a stale version or lifecycle token with `409`.
The original id-only lifecycle routes remain compatible but do not protect
against delete-restore-delete ABA requests.

## Managed release list

`GET /fansub/manage/releases?page=1&pageSize=20` returns paged release
listings. The optional `workUnitId` and `locale` filters scope the list;
`deleted=true` lists deleted releases and requires `RawDatabase.Manage`.
Each listing includes `id`, `version`, `isDeleted`, and `lifecycleToken` in
addition to the release and work-unit labels. The lifecycle token is read with
the release version in a serializable snapshot and is required by the observed
delete, restore, and permanent-delete routes above. A release with an active
submission cannot be soft-deleted.

## Release teams and checklist

| Method and route | Contract |
| --- | --- |
| `GET /fansub/manage/releases/{releaseId}/teams?releaseVersion=1&page=1&pageSize=20` | Returns the page of team memberships attached to that exact release version. |
| `POST /fansub/manage/releases/{releaseId}/teams` | Body: `{teamId,releaseVersion,teamVersion}`. Adds the selected active team-profile version; returns `201` and `{id,version}`. |
| `POST /fansub/manage/releases/{releaseId}/teams/{membershipId}/delete` | Body: `{releaseVersion,expectedVersion}`. Removes only that membership version from that exact release version; returns `204`. |
| `GET /fansub/manage/releases/{releaseId}/checklist-items?releaseVersion=1&page=1&pageSize=20` | Returns `{items,progress,isSubmitted,canPublishImmediately}` for the exact release version. `progress` is `null` when the checklist is empty; `isSubmitted` indicates that the version is frozen for review. |
| `POST /fansub/manage/releases/{releaseId}/checklist-items` | Body: `{releaseVersion,text,locale,completed}`. Adds an item to the current draft; returns `201` and `{id,version}`. |
| `POST /fansub/manage/releases/{releaseId}/checklist-items/{itemId}` | Body: `{releaseVersion,text,locale,completed,expectedVersion}`. Creates a new item version only when both the item and release versions are current. |
| `POST /fansub/manage/releases/{releaseId}/checklist-items/{itemId}/delete` | Body: `{releaseVersion,expectedVersion}`. Soft-deletes the exact item version only while the matching release draft is mutable; returns `204`. |
| `POST /fansub/manage/releases/{releaseId}/submit` | Body: `{submitterTeamId,releaseVersion}`. The submitter identity is taken from the signed-in session and cannot be supplied by the caller. |

Checklist writes and membership changes are rejected after submission or when
the release is no longer the current draft. Update/delete operations check the
release key/version and child key/version inside a serializable transaction.
Checklist items cannot be moved between releases or release versions. Stale
versions return `409`; missing or mismatched route resources return `404`.

The teams, checklist and `GET /fansub/manage/releases/{releaseId}/credits`
lists accept an optional `search` query (up to 100 characters). Search matches
team name or short code, checklist text, or credit name or position,
respectively, without case sensitivity. Checklist lists also accept
`completed=true|false`; credit lists accept `scope=0|1|2|3` for intellectual
property, work, work unit or release. Invalid filters return `400`. Filtering
precedes pagination and affects list totals only: checklist progress remains
the total progress across the entire release version. Omitting filters retains
the previous behavior.

## Page-order concurrency

The legacy reorder route remains compatible:

`POST /fansub/manage/releases/{releaseId}/pages/reorder`

```json
{
  "releaseVersion": 1,
  "pageIds": ["page-guid-2", "page-guid-1"]
}
```

It still checks the exact release version and requires every active page ID
exactly once, but it does not detect stale per-page edits. Existing clients
can continue using this contract.

New editors should use the exact-version route:

`POST /fansub/manage/releases/{releaseId}/pages/reorder/versioned`

```json
{
  "releaseVersion": 1,
  "pages": [
    { "id": "page-guid-1", "expectedVersion": 2 },
    { "id": "page-guid-2", "expectedVersion": 1 }
  ]
}
```

`pages` must include every active page in the draft exactly once, with the
version observed by the editor. The server checks the release version, page
membership, and every page version in one serializable transaction before
writing positions. A stale page returns `409` without applying any part of
the requested order.

Draft-page deletion remains backward compatible at
`POST /fansub/manage/releases/{releaseId}/pages/{pageId}/delete` with
`FanSubTranslationManagement.Delete` and `{"releaseVersion":1}`. It checks
the release version but not the observed page version.

New editors can use
`POST /fansub/manage/releases/{releaseId}/pages/{pageId}/delete/versioned`
with the same grant and
`{"releaseVersion":1,"expectedPageVersion":2}`. Both values are checked
atomically; stale page versions return `409`. Restore keeps its existing body
and permission contract.

For ABA protection, the management page list now includes `lifecycleToken`.
`GET /fansub/manage/releases/{releaseId}/pages?releaseVersion=1&deleted=true`
lists deleted pages and requires `RawDatabase.Manage`. Use
`{releaseVersion,expectedPageVersion,expectedLifecycleToken}` with the additive
`/delete/observed`, `/restore/observed`, and `/hard/delete/observed` routes.
Delete still requires `FanSubTranslationManagement.Delete`; restore and
permanent delete require `RawDatabase.Manage`. Stale observations return `409`.
The original page lifecycle routes remain compatible but are not ABA-safe.

The draft delivery list similarly includes `lifecycleToken`; append
`deleted=true` to list deleted items with `RawDatabase.Manage`. The additive
`/deliveries/{itemId}/delete/observed` route accepts
`{releaseVersion,expectedVersion,expectedLifecycleToken}` and requires
`FanSubTranslationManagement.Delete`. The additive
`/deliveries/{itemId}/restore/observed` route accepts the same body and
requires `RawDatabase.Manage`. The
`/deliveries/{itemId}/hard/delete/observed` route accepts
`{expectedVersion,expectedLifecycleToken}` and requires `RawDatabase.Manage`.
These routes check the token atomically with the release/item state, and
restoration is limited to the current unfrozen draft and verifies any delivery
file remains in its release scope. Permanent deletion preserves the existing
scoped-file cleanup.

## Page and delivery files

| Method and route | Contract |
| --- | --- |
| `GET /fansub/manage/releases/{releaseId}/pages?releaseVersion=1` | Returns `{pages}`. Each page contains `id`, `version`, `releaseId`, `releaseVersion`, `imageId`, `fileName`, `position`, and `lifecycleToken`. Append `deleted=true` to list removed pages; that requires `RawDatabase.Manage`. |
| `POST /fansub/teams/{teamId}/releases/{releaseId}/pages?releaseVersion=1&fileName=page.jpg` | Upload one image as the raw request body. Returns `201` and `{id,version,imageId,fileName,position}`. Unsupported image data returns `415`; an oversized image returns `413` and `{maxBytes}`. |
| `POST /fansub/teams/{teamId}/releases/{releaseId}/pages/import?releaseVersion=1` | Import a picture-only ZIP as the raw request body. Directory entries are ignored; all file entries must be supported images. The current draft must be empty. Returns `201` and `{pages}` using the page-list shape. Invalid archives return `400`, unsupported archive/image content returns `415`, and size/count limits return `413` with `{maxArchiveBytes,maxExpandedBytes,maxPageBytes,maxPages}`. |
| `POST /fansub/manage/releases/{releaseId}/deliveries/links` | Body: `{releaseVersion,teamId,name,address}`. Adds an HTTP(S) or magnet link; `name` is limited to 200 characters and `address` to 2048. Returns `201` and `{id,version}`. |
| `POST /fansub/teams/{teamId}/releases/{releaseId}/deliveries/files?releaseVersion=1&fileName=archive.zip` | Upload a file as the raw request body. Returns `201` and `{id,version}`. Oversized content returns `413` and `{maxBytes}`. |
| `GET /fansub/manage/releases/{releaseId}/deliveries?releaseVersion=1` | Returns `{items,release}`. Draft lists include the items' `id`, `version`, numeric `kind` (`0` file, `1` web link, `2` magnet), `name`, nullable `address`, nullable `downloadUrl`, and `lifecycleToken`; `release` is `null`. Append `deleted=true` to list removed items; that requires `RawDatabase.Manage`. |
| `GET /fansub/reader/releases/{releaseId}/deliveries` | Returns the same `{items,release}` envelope for the latest public release. `release` contains its listing; file entries have `downloadUrl`, and links have `address`. |
| `GET /fansub/moderation/release-submissions/{submissionId}/deliveries` | Returns the same envelope for the exact submitted release version; `release` is `null`. |
| `GET /fansub/manage/releases/{releaseId}/deliveries/{itemId}/file?releaseVersion=1` | Downloads the file from the current draft. Requires `FanSubTranslationManagement.Write`. Missing/non-file items return `404`. |
| `GET /fansub/reader/releases/{releaseId}/deliveries/{itemId}/file` | Downloads a file in the latest published release. Requires `FanSubTranslationManagement.Read`. |
| `GET /fansub/moderation/release-submissions/{submissionId}/deliveries/{itemId}/file` | Downloads a file in the exact submitted version. Requires the release-submission moderation grant. |

Page upload/import and delivery-file upload also require
`FanSubTranslationManagement.Write`; the team ID in the route is used for
team-scoped authorization. File downloads return `application/octet-stream`.
Links are represented in delivery list responses and do not have file-download
routes. All file writes enforce configured byte, decoded-image, archive
expansion, and page-count limits; server limit values are returned in `413`
responses.

## Editor discovery

| Method and route | Contract |
| --- | --- |
| `GET /fansub/translation/work-units?search=episode&page=1&pageSize=20` | Returns active work units whose work and intellectual-property parents are also active. Search is limited to 100 characters and matches unit, work, or property names. |
| `GET /fansub/translation/teams?search=example&page=1&pageSize=20` | Returns active team choices as `{id,version,fullName,shortCode}`. Search is limited to 100 characters. |
| `GET /fansub/translation/accounts?query=alex` | Requires a 2–100 character query. Returns at most 20 `{id,label}` entries for human accounts matching the public display name. |

Account labels use the existing public `displayName#tag` format. This lookup
returns no email addresses, profile-picture identifiers, roles, private profile
fields, or service-user credentials. It is backed by the module-neutral
`IModuleUsers` public-label lookup, not PrivateMessage or user-management
services. Account IDs remain optional credit links and should be resolved only
through this endpoint when editing credits.

`src/FanSub/Behind.FanSub.WebApi/FanSubReleaseEditor.http` contains example
requests for each route.

## Compatibility

The exact-version reorder and page-delete routes are additive. Existing
`/pages/reorder` `{releaseVersion,pageIds}` and `/pages/{pageId}/delete`
`{releaseVersion}` payloads remain supported with their prior page-level
last-write-wins behavior. The shared user-profile lookup interface has one
additive method. Lifecycle tokens are stored by the shared Core lifecycle
state migration; no FanSub entity data is rewritten.
