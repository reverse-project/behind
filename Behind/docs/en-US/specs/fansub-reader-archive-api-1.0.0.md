# FanSub reader archive HTTP API 1.0.0

Status: current. Available when FanSub is installed and enabled.

`GET /fansub/reader/releases/{releaseId}/archive` requires
`FanSubTranslationManagement.Read` and returns the materialized ZIP for the
latest published version of the release. A newer draft does not hide an older
published version. The release, its owner chain, and the scoped archive must
remain visible and active. Missing or unavailable content returns 404.

A successful response is `200 application/zip` with the stored filename and
`Cache-Control: no-store`. Missing authentication returns 401; insufficient
grants return 403. A file exceeding `FanSub:MaxReleaseArchiveBytes` returns
413 with the JSON body described by
[the schema](../../schemas/fansub-reader-archive-api-1.0.0.schema.json).

## Compatibility

This is an additive route; the existing file-ID download route and stored
archives are unchanged. No migration is required.
