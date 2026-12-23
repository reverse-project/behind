# FanSub catalog links HTTP API 1.0.0

Status: current. The API is available only when FanSub is installed and enabled.
Links are informational; they do not grant rights to host or distribute files.

## Read links

| Method and route | Grant | Contract |
| --- | --- | --- |
| `GET /fansub/catalog/{kind}/{ownerId}/links?page=1&pageSize=20` | `FanSubCatalogManagement.Read` | Returns active links for a publicly visible owner, or `404` if the owner is unavailable. `kind` is `ip`, `work`, `unit`, or `group`. |
| `GET /fansub/manage/catalog-links?ownerScope=0&ownerId={id}&page=1&deleted=false&search=shop&kind=1` | `FanSubCatalogManagement.Write` | Returns a page of links for the selected owner. Listing deleted links also requires `RawDatabase.Manage`. |

Both responses use `{items:{total,page,pageCount,pageSize,items:[...]}}`.
A link is `{id,version,ownerScope,ownerId,kind,label,url,isDeleted,lifecycleToken}`.
The lifecycle token is a monotonically increasing generation for the specific
entity version; it is not an authorization credential.
`ownerScope` is `0` for an intellectual property, `1` for a work, and `2`
for a work unit, and `3` for a volume or season. `kind` is `0` for an external reference and `1` for a
purchase link. URLs are absolute HTTP or HTTPS URLs.
Labels are required and limited to 200 characters. URLs are limited to
2,048 characters and must not contain credentials or whitespace.
For managed lists, optional `search` matches label or URL case-insensitively
(trimmed and limited to 200 characters); optional `kind` selects `0` or `1`.
Invalid kinds return `400`. Filtering precedes counting and pagination and
applies to active and authorized deleted lists without changing owner visibility.
Omitting the filters preserves the original listing behavior.

Public reads check the owner's access, age, locale and deletion visibility.
Visible IP and group owners do not need a published release; work and unit owners must
have a visible published release. Groups and their work and IP owners must all
be visible. Deleted links are never exposed.

## Manage links

| Method and route | Grant | Contract |
| --- | --- | --- |
| `POST /fansub/manage/catalog-links` | `FanSubCatalogManagement.Write` | Creates a link from `{ownerScope,ownerId,kind,label,url}` and returns `{id,version}`. |
| `POST /fansub/manage/catalog-links/{id}` | `FanSubCatalogManagement.Write` | Saves a new version using the same fields plus `expectedVersion`; changing the owner is not allowed. |
| `POST /fansub/manage/catalog-links/{id}/delete/versioned` | `FanSubCatalogManagement.Delete` | Soft-deletes the observed version using `{expectedVersion}`. |
| `POST /fansub/manage/catalog-links/{id}/restore/versioned` | `RawDatabase.Manage` | Restores the observed deleted version using `{expectedVersion}`. |
| `POST /fansub/manage/catalog-links/{id}/hard/delete/versioned` | `RawDatabase.Manage` | Permanently deletes the observed deleted version using `{expectedVersion}`. |
| `POST /fansub/manage/catalog-links/{id}/delete/observed` | `FanSubCatalogManagement.Delete` | Soft-deletes using `{expectedVersion,expectedLifecycleToken}` and rejects stale lifecycle tokens. |
| `POST /fansub/manage/catalog-links/{id}/restore/observed` | `RawDatabase.Manage` | Restores using `{expectedVersion,expectedLifecycleToken}` and rejects stale lifecycle tokens. |
| `POST /fansub/manage/catalog-links/{id}/hard/delete/observed` | `RawDatabase.Manage` | Permanently deletes using `{expectedVersion,expectedLifecycleToken}` and rejects stale lifecycle tokens. |

Stale versions and rejected saves return `409`; inaccessible or absent records
return `404`. The server validates link content and the owner chain on writes.
The `/versioned` lifecycle routes remain for compatibility but check only
`expectedVersion`; only `/observed` routes also reject delete-restore-delete
ABA requests using the lifecycle token.
An owner with link history cannot be permanently deleted until its links are
permanently deleted. Restore a deleted owner before managing its links.
See `src/FanSub/Behind.FanSub.WebApi/FanSubCatalogLinks.http` for examples and
`docs/schemas/fansub-catalog-links-api-1.0.0.schema.json` for request and
response shapes.

## Work news groups

Work setup can create news groups or link existing ones. Creating a group or
changing its shared header uses the existing News API and requires `News.Write`;
the header belongs to the group and changes wherever that group is used.

| Method and route | Grant | Contract |
| --- | --- | --- |
| `GET /fansub/catalog/intellectual-properties/{ipId}/works/{workId}/news-groups` | `FanSubCatalogManagement.Read` | Returns visible linked groups for a visible work, including works with no releases. |
| `GET /fansub/manage/intellectual-properties/{ipId}/works/{workId}/news-groups` | `FanSubCatalogManagement.Write` | Returns visible linked groups for an active managed work. |
| `PUT /fansub/manage/intellectual-properties/{ipId}/works/{workId}/news-groups/{categoryId}` | `FanSubCatalogManagement.Write` | Links an active visible news group; `204` on success, `409` if the target is unavailable or the link limit is reached. |
| `DELETE /fansub/manage/intellectual-properties/{ipId}/works/{workId}/news-groups/{categoryId}` | `FanSubCatalogManagement.Write` | Removes only this association, not the group; `204` on success. |

Reads return an array of `{target:{moduleKey,resourceKind,resourceId,version},
title,url}` with `moduleKey` `core`, `resourceKind` `news-category` and a
news-filter hash URL. Targets are resolved against current visibility on each
read; unavailable groups are not displayed. Other links, including unavailable
ones, are preserved when an individual association changes. A wrong or
unavailable work owner returns `404`. Reads are not cacheable.

## Compatibility

This is the initial catalog-link HTTP contract. Existing catalog records are
preserved when the FanSub database migrations are applied.
