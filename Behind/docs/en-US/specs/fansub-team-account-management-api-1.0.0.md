# FanSub team account management API 1.0.0

Status: current. The module must be enabled and the caller must have the
`FanSubTeamManagement.Write` grant. Account search returns public labels only.
All responses are uncached.

## Search accounts

`GET /fansub/manage/team-accounts?query={query}` accepts 2–100 trimmed
characters and returns at most 20 public account labels:
`{accounts:[{id,label}]}`. Unknown and non-public account data is not exposed.

## List account links

`GET /fansub/manage/teams/{teamId}/account-links?page=1` lists the latest
version of each account link across the team's profile versions. Each item
includes its roster index, name and profile version, account ID and public
label when available, status, and request/review/removal audit fields. This
lets managers find active links attached to older profile snapshots.
Optional `search` (trimmed and truncated to 200 characters) matches the linked roster
name, the snapshot's team name or short code, or account ID, case-insensitively;
it does not search account labels. Optional `status` selects one numeric status.
Filtering applies to the complete result before `page` and `pageSize`.
The nested team editor exposes these controls and keeps filters while paging.
For compatibility with the existing account-link API, status is the numeric
enum: `0` Pending, `1` Approved, `2` Rejected, `3` RemovalPending, and `4`
Removed.

The moderator-only `GET /fansub/manage/team-member-account-links` accepts the
same `page`, `pageSize`, `search` and `status` parameters, plus an optional
`teamId` UUID. The ID selects the exact team, even when short codes collide.
It requires `FanSubTeamMemberAccountModeration.Manage`; neither list exposes
additional account data through searching.

## Assign an account directly

`POST /fansub/manage/teams/{teamId}/account-links/assign` accepts
`{teamVersion,memberIndex,accountId}`. The account must exist, the selected
team profile version must still be current, and the roster index must exist.
The signed-in manager is recorded as both requester and reviewer. The link is
created as `Approved`, so access is granted immediately. An exact pending
self-service request is promoted in place, retaining its original requester
and link ID. Success returns
`{id,version}`. Invalid input returns `400`, an unknown team or account
returns `404`, and stale versions or duplicate assignments return `409`.

## Remove an account immediately

`POST /fansub/manage/teams/{teamId}/account-links/{id}/remove` accepts
`{teamVersion,expectedVersion}`. `teamVersion` must identify the current team
profile; `expectedVersion` must match the selected link, which may be attached
to an older profile snapshot. The manager is recorded as reviewer. The operation writes a
new `Removed` version for each active assignment of that account to the team,
including links attached to older team-profile versions. Therefore the
account immediately loses upload access to drafts that still reference those
older snapshots. Historical link versions, release participation, and
published credits are retained. The response is `{id,version}` for the
selected link. A stale version returns `409`; unavailable links return `404`.

An approved, removal-pending, or removed link puts the team into managed access
mode across its profiles: only accounts with a current approved or
removal-pending membership can upload. Membership survives profile updates
only while its roster member remains continuously present and the link is
not revoked or superseded. This prevents a final direct removal from
re-enabling the legacy open-roster fallback. Teams with no such link history
retain the existing nonempty-roster fallback. Self-service requests and
moderator review remain available through their existing routes; a
self-service removal request is not immediate.

The matching JSON Schema is
`docs/schemas/fansub-team-account-management-api-1.0.0.schema.json`.
