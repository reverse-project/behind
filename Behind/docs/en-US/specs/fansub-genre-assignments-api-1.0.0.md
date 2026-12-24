# FanSub genre-assignment management HTTP API 1.0.0

Status: current. Routes require FanSub to be installed and enabled. Assignment
reads and writes require the `FanSubCatalogManagement.Write` grant.
Unauthenticated requests return `401`; requests without access return `403`.

## Read assignments

All three reads accept optional `page`, `pageSize`, `search` and `letter` query parameters and
return `200` with `Cache-Control: no-store`. The effective read returns only active results.
The two direct assignment reads accept `deleted=true`; deleted listings require
`RawDatabase.Manage` and return only deleted assignments.
An unavailable, hidden or deleted owner produces an empty page, not `404`.
Current live visibility filters apply.

`search` is a trimmed, case-insensitive genre-name substring (limited to 200
characters). `letter` selects the case-insensitive first-letter bucket `A`–`Z`
or `#` for other initial characters; empty or omitted means all. An invalid
nonempty bucket returns `400`. Search and bucket are combined before counting
and paging, including after direct and inherited genres are deduplicated.

| Method and route | Response |
| --- | --- |
| `GET /fansub/manage/intellectual-properties/{intellectualPropertyId}/genres` | `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,genreId,genreName,isDeleted,lifecycleToken}]}}` |
| `GET /fansub/manage/works/{workId}/genres` | `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,genreId,genreName,isDeleted,lifecycleToken}]}}` |
| `GET /fansub/manage/works/{workId}/genres/effective` | `{genres:{total,page,pageCount,pageSize,items:[{id,version,name,isDeleted}]}}` |

The first two routes list direct assignments. The effective list combines a
work's direct genres with genres inherited from its parent intellectual
property, deduplicating genres shared by both sources before paging.
`id` and `version` identify the assignment in direct lists and the genre in
the effective list.

## Manage shared genres

`GET /fansub/manage/genres` accepts `page`, `pageSize`, `search`, and
`deleted`. It returns `200` with `Cache-Control: no-store`; each row includes
`id`, `version`, `name`, `isDeleted`, and `lifecycleToken`. The `deleted=true`
view additionally requires `RawDatabase.Manage`.

The management list includes a lifecycle token from the same serializable
snapshot as the row version. Observed lifecycle requests require both values:

| Method and route | Grant | Result |
| --- | --- | --- |
| `GET /fansub/manage/genres/{id}/lifecycle` | `FanSubCatalogManagement.Write` | Current `{version,isDeleted,lifecycleToken}` snapshot. |
| `POST /fansub/manage/genres/{id}/delete/observed` | `FanSubCatalogManagement.Delete` | Soft-delete using `{expectedVersion,expectedLifecycleToken}`. |
| `POST /fansub/manage/genres/{id}/restore/observed` | `RawDatabase.Manage` | Restore using the observed lifecycle values. |
| `POST /fansub/manage/genres/{id}/hard/delete/observed` | `RawDatabase.Manage` | Permanently delete an unreferenced genre. |

Stale versions or lifecycle tokens return `409`. Permanent deletion returns
`409` while any genre assignment still references the genre. The UI confirms
each action and reloads the list after mutations.

## Assign a genre

| Method and route | Result |
| --- | --- |
| `POST /fansub/manage/intellectual-properties/{intellectualPropertyId}/genres/{genreId}` | Assigns a genre to an intellectual property. |
| `POST /fansub/manage/works/{workId}/genres/{genreId}` | Assigns a genre to a work. |

Neither request has a body. Success returns `200` with `{id,version}`. Rejected
or duplicate assignments, including references hidden by the current live
visibility filters, return `409` with `{reason}`. References are checked
against current live visibility filters.

## Assignment lifecycle

Direct assignments support lifecycle operations observed from the same
serializable snapshot as assignment rows:

| Method and route | Grant | Result |
| --- | --- | --- |
| `POST /fansub/manage/intellectual-property-genres/{id}/delete/observed` | `FanSubCatalogManagement.Delete` | Soft-delete using `{expectedVersion,expectedLifecycleToken}`. |
| `POST /fansub/manage/work-genres/{id}/delete/observed` | `FanSubCatalogManagement.Delete` | Soft-delete using `{expectedVersion,expectedLifecycleToken}`. |
| `POST /fansub/manage/intellectual-property-genres/{id}/restore/observed` | `RawDatabase.Manage` | Restore if the owner and genre remain visible and no active duplicate exists. |
| `POST /fansub/manage/work-genres/{id}/restore/observed` | `RawDatabase.Manage` | Restore if the owner chain and genre remain visible and no active duplicate exists. |
| `POST /fansub/manage/intellectual-property-genres/{id}/hard/delete/observed` | `RawDatabase.Manage` | Permanently delete a visible deleted assignment. |
| `POST /fansub/manage/work-genres/{id}/hard/delete/observed` | `RawDatabase.Manage` | Permanently delete a visible deleted assignment. |

Lifecycle mutations enforce the same owner/genre visibility rules and locale
and age restrictions as assignment reads and creation. Stale or lifecycle-
token mismatches return `409`; restoring a deleted duplicate of an active
assignment returns `409` and leaves the deleted row unchanged.

## Scope and compatibility

Genre lifecycle controls and observed routes use the existing data store; no
migration is required. Existing non-observed lifecycle routes remain for
compatibility, but the management UI uses observed requests.

Response schemas are in
[`fansub-genre-assignments-api-1.0.0.schema.json`](../../schemas/fansub-genre-assignments-api-1.0.0.schema.json):
`managedGenresResponse`, `lifecycleRequest`, `lifecycleSnapshot`,
`assignmentListResponse`, `effectiveGenresResponse`, `versionedSavedResponse`
and `conflictResponse`. Request examples are in
`src/FanSub/Behind.FanSub.WebApi/FanSubGenreAssignments.http`.
