# FanSub work-team assignment API 1.0.0

Status: current. The module must be enabled and the caller must have the
`FanSubCatalogManagement.Write` grant. The API manages active team assignments
for a work; assignment removal is versioned and retains history.

## List assignments

`GET /fansub/manage/works/{workId}/team-assignments?page=1&search={term}&teamStatus=active`
returns a paged `{items:{...}}` result. `page` and `pageSize` control paging;
`search` matches team names and short codes; `teamStatus` accepts `all`,
`active`, or `inactive` (default `all`). Each assignment identifies its work,
team, assignment version, and the team's current profile version. A deleted
team remains visible with `teamIsDeleted: true` so its assignment can be removed.

## Search teams

`GET /fansub/manage/works/{workId}/team-choices?page=1&search={term}` searches
active teams by name or short code and returns a paged `{items:{...}}` result.
The response includes each team's current profile version.

## Assign a team

`POST /fansub/manage/works/{workId}/team-assignments` accepts
`{teamId,expectedTeamVersion}`. The team and work must be active, the expected
team profile version must still be current, and the team must not already be
assigned. Success returns `{id,version}`. Unknown work or team returns `404`;
stale versions, duplicate assignments, and domain-level assignment conflicts
return `409`. Invalid request payloads return `400`.

## Remove an assignment

`POST /fansub/manage/works/{workId}/team-assignments/{assignmentId}/remove`
accepts `{expectedVersion}` and returns `{id,version}`. A stale assignment
version returns `409`; an unavailable or mismatched assignment returns `404`.
Removal preserves the assignment record as history.

## Upload authorization

Page uploads and picture-ZIP imports require the team to participate in the
exact release version. If the work has assignment history, the participating
team must also have an active assignment to the work. An `Approved` or
`RemovalPending` account link remains valid across profile updates while its
roster member remains present in every subsequent profile and the link is not
revoked or superseded. Removing the member, account link, or last work assignment
blocks subsequent uploads to existing drafts and does not restore the legacy fallback.

For a work with no assignment history, teams without managed account-link
history retain the legacy nonempty-roster fallback. Managed links are checked
across profile versions even for those works. Existing releases and their
release-level team snapshots are not changed by work assignments.

The matching JSON Schema is
`docs/schemas/fansub-work-team-assignments-api-1.0.0.schema.json`.
