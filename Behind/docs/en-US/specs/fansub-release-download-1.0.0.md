# FanSub published release archive download 1.0.0

Status: current. `GET /fansub/downloads/{fileId}` returns the materialized ZIP
archive for the latest Published release version that owns the requested file.
The [JSON Schema](../../schemas/fansub-release-download-1.0.0.schema.json)
describes the JSON size-limit response; successful archive content is binary,
not JSON.

The route requires `FanSubTranslationManagement.Read`. It checks that the release and its
work-unit, work, and intellectual-property owner chain are active and visible,
then verifies the exact archive file ID against the latest Published version.
A newer draft does not hide the previous published archive. Publishing a newer
version makes the previous archive ID unavailable through this route.

A successful response is `200 application/zip`; its download filename comes
from the scoped VFS metadata. The response is `Cache-Control: no-store`, and
the scoped file content is read using the configured `FanSub:MaxReleaseArchiveBytes`
limit. Missing, stale, inaccessible, or unavailable files return 404. Missing
authentication returns 401; insufficient grants return 403. If the stored
content exceeds the configured read limit, the route returns 413 with a JSON
body containing `maxBytes`, the configured byte limit.

## Compatibility and migration

This adds a FanSub-specific read route and does not change the ZIP contents,
existing APIs, or persisted data. Clients should treat archive IDs as valid
only while their release remains the latest published version. No data
migration is required.
