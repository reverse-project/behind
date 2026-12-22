# FanSub catalog covers HTTP API 1.0.0

Status: current. Available when FanSub is installed and enabled.

IP, work and work-group covers are separate from each other and from the existing
IP header image. Management routes require `FanSubCatalogManagement.Write`;
public image routes require `FanSubCatalogManagement.Read`.

## Management

Upload or replace an IP cover:

`POST /fansub/manage/intellectual-properties/{id}/cover-image?expectedVersion=3&fileName=cover.png`

Upload or replace a work cover:

`POST /fansub/manage/intellectual-properties/{intellectualPropertyId}/works/{id}/cover-image?expectedVersion=3&fileName=cover.png`

Upload or replace a volume or season cover:

`POST /fansub/manage/works/{workId}/groups/{id}/cover-image?expectedVersion=3&fileName=cover.png`

These operations accept raw image bytes in the request body and return 201 with
`{id,version,imageId,url}`. The response location identifies the management
image route. The client supplies the observed owner version; a stale version
returns 409. Image size is limited by `FanSub:MaxPageImageBytes`, and the image
signature and decoded pixel count are validated before storage. Invalid images
return 415; oversized images return 413 with `{maxBytes}`.

Remove the current cover with
`POST /fansub/manage/intellectual-properties/{id}/cover-image/remove?expectedVersion=4`
or
`POST /fansub/manage/intellectual-properties/{intellectualPropertyId}/works/{id}/cover-image/remove?expectedVersion=4`
or `POST /fansub/manage/works/{workId}/groups/{id}/cover-image/remove?expectedVersion=4`.
Successful removal returns `{id,version}`. These mutations preserve the IP
header image and all unrelated catalog fields.

Management cover-image GET routes return bytes only when the image is still the
owner's current cover. They are non-cacheable. An absent, replaced, or
wrong-owner image returns 404.

## Public image routes

`GET /fansub/catalog/intellectual-properties/{id}/cover-images/{imageId}`
serves an IP cover only when it is still current and the IP is publicly visible.

`GET /fansub/catalog/intellectual-properties/{intellectualPropertyId}/works/{id}/cover-images/{imageId}`
serves a work cover only when it is still current, the work is active, and its
parent IP is publicly visible. A hidden or mismatched owner chain returns 404.

`GET /fansub/catalog/intellectual-properties/{intellectualPropertyId}/works/{workId}/groups/{id}/cover-images/{imageId}`
serves the current group cover only when the group, work and IP are visible
under the requested content locale and age restrictions. The management GET
is `/fansub/manage/works/{workId}/groups/{id}/cover-images/{imageId}`.
The nullable `coverImageUrl` appears on group management and public detail
responses. Ordinary group edits preserve the cover. Existing groups migrate
without covers.

The public IP index and detail response changes are documented in
[catalog index API 1.0.0](./fansub-catalog-index-api-1.0.0.md). Upload and
removal response schemas are in
`fansub-catalog-covers-api-1.0.0.schema.json`.
