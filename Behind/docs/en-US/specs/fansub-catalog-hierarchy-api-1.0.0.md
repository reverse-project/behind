# FanSub catalog hierarchy HTTP API 1.0.0

Status: current while FanSub is under development. Management listing and
editing endpoints require `FanSubCatalogManagement.Write`, subject to the
lifecycle-specific grants below.

The intellectual-property and work management lists include each row's
`version`, `isDeleted` and `lifecycleToken`. The list reads the deletion state
and tokens in one serializable transaction; send both version fields as
`{expectedVersion,expectedLifecycleToken}` to the corresponding
`/delete/observed`, `/restore/observed` or `/hard/delete/observed` endpoint.
`GET /fansub/manage/intellectual-properties/{id}/lifecycle` and
`GET /fansub/manage/works/{id}/lifecycle` return the same
`{version,isDeleted,lifecycleToken}` snapshot. Set `deleted=true` on either
management list to view deleted rows; this requires `RawDatabase.Manage`.
Soft delete requires `FanSubCatalogManagement.Delete`; restore and permanent
delete require `RawDatabase.Manage`. Permanent deletion returns 409 when the
record is still referenced. A stale version or lifecycle token returns 409
without changing the record.

`GET /fansub/manage/catalog-aliases?ownerScope=0&ownerId={id}&page=1&pageSize=10`
returns `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,ownerScope,name,isDeleted,lifecycleToken}]}}`.
`ownerScope` is 0 for an intellectual property and 1 for a work; `search`
filters names before pagination. The management list reads lifecycle snapshots
in the same serializable transaction. Set `deleted=true` to list deleted
aliases; this requires `RawDatabase.Manage`. Alias delete, restore and permanent
delete use the observed lifecycle routes with
`{expectedVersion,expectedLifecycleToken}`. Soft delete requires
`FanSubCatalogManagement.Delete`; restore and permanent delete require
`RawDatabase.Manage`. Stale requests return 409 without changing the alias.

`GET /fansub/manage/works/{workId}/groups?page=1&pageSize=10` returns
`{workKind,items:{total,page,pageCount,pageSize,items:[{id,version,workId,name,position,totalUnits,coverImageUrl,hasFiller,hasNonFiller,isDeleted,lifecycleToken}]}}`.
The optional `search` parameter filters group names case-insensitively before pagination.
The list reads each group's deletion state and lifecycle token in one
serializable transaction. Set `deleted=true` to list deleted groups; this
requires `RawDatabase.Manage`. Group lifecycle snapshots and mutations use
`GET /fansub/manage/work-groups/{id}/lifecycle` and the observed
`/delete/observed`, `/restore/observed` and `/hard/delete/observed` routes with
`{expectedVersion,expectedLifecycleToken}`. Soft delete requires
`FanSubCatalogManagement.Delete`; restore and permanent delete require
`RawDatabase.Manage`. A group requires a visible owning work and IP for
lifecycle changes, and permanent deletion returns 409 while units or catalog
links still reference it.
The optional `isFiller` filter selects seasons containing at least one visible
episode with that value, before counting and paging. Mixed seasons match both
values; empty seasons match neither. The two boolean flags describe visible
current episodes and are both false for empty seasons and non-series works.
Filtering non-series groups returns an empty list.
`GET /fansub/manage/works/{workId}/units` also accepts `page`, `pageSize`, and
`search`, filtering unit names before pagination.
The optional `groupId` selects units in one visible group of this work;
`ungrouped=true` selects units without a visible group. Both filters apply before
counting and paging and can be combined with search. Supplying both filters or
an all-zero `groupId` returns 400.
The optional `isFiller=true` or `isFiller=false` selects anime-series episodes
before counting and paging, and combines with search and grouping. A filler
filter on a non-series work returns an empty list; omitting it preserves the
unfiltered list. Each unit includes its boolean `isFiller`.
Groups are manga, visual-novel or light-novel volumes, or anime-series seasons.
`totalUnits` is an optional non-negative chapter or episode count. Other kinds have no groups.
`coverImageUrl` is the nullable current management cover URL; cover mutations are
specified in [catalog covers](./fansub-catalog-covers-api-1.0.0.md).

Work creation and updates accept `status` (0 Active, 1 Closed, 2 Planned,
3 Rejected) and `translationProgress`, an array of `{locale,completedUnits,
totalUnits,completedGroups,totalGroups}`. Counts are independently nullable;
each language needs at least one non-negative count, and a known completed
count cannot exceed its known total. Locale codes must be unique ignoring case.
On creation omitted fields default to Active and an empty array; on update
omitted or null fields preserve existing values, while an empty array clears
progress. Updates require `expectedVersion`. Existing works migrate as Active
with no progress. The status is informational and does not change publishing
or visibility. Work kind `5` denotes a light novel. Releases still support
image pages only; ebook upload is not supported.

`POST /fansub/manage/works/{workId}/groups` creates a group from
`{name,position,totalUnits}`. `POST /fansub/manage/works/{workId}/groups/{id}` saves a
new version from `{name,position,expectedVersion,totalUnits}`. An omitted total
preserves the existing value on update; explicit null clears it.
Legacy manual work progress remains stored but does not determine public counts.

`POST /fansub/manage/works/{workId}/units/{id}/group` assigns a unit to a
group, or removes its assignment when `groupId` is null, using
`{expectedVersion,groupId}`. The group must belong to the same visible work.
The existing unit list includes `groupId` and `groupName`; ordinary unit
edits preserve its group. Saves use versioned results and stale versions
produce a conflict.

Unit creation accepts `{name,position,isFiller}` and version-checked updates
accept `{name,position,expectedVersion,isFiller}`. The optional or null
`isFiller` defaults to false on creation and preserves the current value on
update, including grouping changes. Only anime-series episodes may be marked
true. A work with current filler episodes, including hidden or deleted ones,
cannot change to another kind until their filler flags are cleared. Existing
unit versions migrate with `isFiller=false`.

The unit management list includes `isDeleted` and `lifecycleToken` in each
response. It reads lifecycle snapshots in the same serializable transaction as
the list. Set `deleted=true` to list deleted units; this requires
`RawDatabase.Manage`. Use `POST /fansub/manage/work-units/{id}/delete/observed`
with `{expectedVersion,expectedLifecycleToken}` to soft-delete a unit;
`FanSubCatalogManagement.Delete` is required. The corresponding
`/restore/observed` and `/hard/delete/observed` routes require
`RawDatabase.Manage`. All lifecycle actions require the owning work and IP to
remain visible. Permanent deletion returns 409 while release or catalog-link
history references the unit and removes the unit's scoped cover metadata in
the same serializable transaction. A stale version or lifecycle token returns
409 without changing the unit.

Existing ungrouped units and release identities are preserved. Public
hierarchy browsing is described in the
[catalog index API](./fansub-catalog-index-api-1.0.0.md).

`GET /fansub/manage/works/{workId}/relationships` accepts `page`, `pageSize`,
`search`, `kind` and `deleted`. Search matches either visible work name
case-insensitively; `kind` selects adaptation (0), prequel (1), sequel (2),
spin-off (3), source work (4) or related (5). Both filters apply
before counting and pagination. Unknown kind values return 400.
Each item contains `{id,version,sourceWorkId,sourceWorkName,targetWorkId,targetWorkName,kind,isDeleted,lifecycleToken}`.
The lifecycle snapshot is read in the same serializable transaction as the
management list. Set `deleted=true` to view deleted relationships; this
requires `RawDatabase.Manage` in addition to the management-list grant. Delete
with `POST /fansub/manage/work-relationships/{id}/delete/observed` using
`{expectedVersion,expectedLifecycleToken}`; soft delete requires
`FanSubCatalogManagement.Delete`. Restore and permanent deletion use the
corresponding `/restore/observed` and `/hard/delete/observed` routes and require
`RawDatabase.Manage`. Both related works must remain active for lifecycle
mutations. Stale versions or lifecycle tokens return 409 without changing the
relationship.
The JSON Schema is `docs/schemas/fansub-catalog-hierarchy-api-1.0.0.schema.json`.
