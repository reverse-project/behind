# FanSub team logos HTTP API 1.0.0

Status: current. The API requires an installed, enabled FanSub module.
Management routes require authentication and `FanSubTeamManagement.Write`;
the public logo route requires `FanSubCatalogManagement.Read`.

## Upload or replace a logo

`POST /fansub/manage/teams/{id}/logo?expectedVersion=4&fileName=team.png`
accepts the image bytes as the request body. Uploads require an active team and
its currently observed profile version. A successful request updates only the
logo and returns `201` with `{id,version,logoId,url}`. The response URL is the
management-only route
`/fansub/manage/teams/{id}/logos/{logoId}`.

The server detects image content from its bytes, applies the configured
`FanSub:MaxPageImageBytes` and `FanSub:MaxDecodedPagePixels` limits, and stores
the image in the team's `FanSubTeamLogos` file scope. Empty or malformed
requests return `400`; a stale version returns `409`; an oversized image
returns `413` with `{maxBytes}`; an unsupported or invalid image returns `415`.
The uploaded image is removed if the versioned profile update is rejected.

## Remove a logo and preview it

`POST /fansub/manage/teams/{id}/logo/remove?expectedVersion=4` removes the
current logo without changing other profile fields and returns `{id,version}`.
The operation is version-checked; stale versions return `409`. A missing,
inactive, or logo-less team returns `404`.

`GET /fansub/manage/teams/{id}/logos/{logoId}` serves only the team's current
scoped logo. Management image responses use `Cache-Control: no-store`.

`GET /fansub/catalog/teams/{id}/logos/{logoId}` serves the current scoped logo
of an active, publicly visible team. Its current profile must pass registration,
age, content-locale and deletion visibility checks. Missing, replaced or
wrong-team logos return `404`. Responses use `Cache-Control: no-store`.
Public team list and profile responses expose this route through their
nullable `logoImageUrl`; they never use the management-only URL.

The matching JSON Schema is
`docs/schemas/fansub-team-logos-api-1.0.0.schema.json`.

## Persistence

The existing nullable `LogoId` and `FanSubTeamLogos` file scope are reused.
No database migration or persisted-data conversion is required.
