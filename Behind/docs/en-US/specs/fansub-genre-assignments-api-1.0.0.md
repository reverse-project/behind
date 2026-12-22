# FanSub genre-assignment management HTTP API 1.0.0

Status: current. All routes require FanSub to be installed and enabled and the
`FanSubCatalogManagement.Write` grant. Unauthenticated requests return `401`;
requests without access return `403`.

## Read assignments

All three reads accept optional `page`, `pageSize`, `search` and `letter` query parameters and
return `200` with `Cache-Control: no-store`. They return only active results.
An unavailable, hidden or deleted owner produces an empty page, not `404`.
Current live visibility filters apply.

`search` is a trimmed, case-insensitive genre-name substring (limited to 200
characters). `letter` selects the case-insensitive first-letter bucket `A`–`Z`
or `#` for other initial characters; empty or omitted means all. An invalid
nonempty bucket returns `400`. Search and bucket are combined before counting
and paging, including after direct and inherited genres are deduplicated.

| Method and route | Response |
| --- | --- |
| `GET /fansub/manage/intellectual-properties/{intellectualPropertyId}/genres` | `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,genreId,genreName,isDeleted}]}}` |
| `GET /fansub/manage/works/{workId}/genres` | `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,genreId,genreName,isDeleted}]}}` |
| `GET /fansub/manage/works/{workId}/genres/effective` | `{genres:{total,page,pageCount,pageSize,items:[{id,version,name,isDeleted}]}}` |

The first two routes list direct assignments. The effective list combines a
work's direct genres with genres inherited from its parent intellectual
property, deduplicating genres shared by both sources before paging.
`id` and `version` identify the assignment in direct lists and the genre in
the effective list.

## Assign a genre

| Method and route | Result |
| --- | --- |
| `POST /fansub/manage/intellectual-properties/{intellectualPropertyId}/genres/{genreId}` | Assigns a genre to an intellectual property. |
| `POST /fansub/manage/works/{workId}/genres/{genreId}` | Assigns a genre to a work. |

Neither request has a body. Success returns `200` with `{id,version}`. Rejected
or duplicate assignments, including references hidden by the current live
visibility filters, return `409` with `{reason}`. References are checked
against current live visibility filters.

## Scope and compatibility

This contract introduces no update, removal or deleted-list operations, and
no lifecycle concurrency guarantee. It uses the existing data store; no
migration is required.

Response schemas are in
[`fansub-genre-assignments-api-1.0.0.schema.json`](../../schemas/fansub-genre-assignments-api-1.0.0.schema.json):
`assignmentListResponse`, `effectiveGenresResponse`, `versionedSavedResponse`
and `conflictResponse`. Request examples are in
`src/FanSub/Behind.FanSub.WebApi/FanSubGenreAssignments.http`.
