# FanSub catalog releases HTTP API 1.0.0

Status: current. Available when FanSub is installed and enabled.

`GET /fansub/catalog/intellectual-properties/{id}/releases?page=1&pageSize=10`
requires `FanSubTranslationManagement.Read`. It returns
`{items:{total,page,pageCount,pageSize,items:[{id,workName,workUnitName,locale}]}}`.
The ID identifies a release and links to `#/fansub/reader/{id}`. Page size
defaults to 10 and is capped at 100. Results are ordered by case-insensitive
work name, work ID, case-insensitive unit name, unit ID, locale, and release ID.

The IP must be active and publicly visible under age and content-locale rules
or the endpoint returns 404. A visible IP without published translations
returns an empty page. Only the latest published version of each active
release with a visible active IP, work, and unit is included; newer drafts do
not replace published versions. Filters apply before counting and paging. The
response is not cacheable (`Cache-Control: no-store`).
The optional `teamId` parameter restricts the result to releases with that
exact visible participating team before counting and paging.

`GET /fansub/catalog/intellectual-properties/{propertyId}/works/{workId}/contributors`
requires `FanSubCatalogManagement.Read` and returns
`{teams:[{id,name,shortCode}],credits:[{personName,position,accountId?}]}`.
The property and work must be active, visible and related, otherwise the response
is 404. A visible work without published releases returns empty arrays.
Teams are deduplicated by ID and use their current visible active names;
credits are deduplicated by exact name, position and explicit account ID.
`accountId` is omitted unless explicitly set on the credit. Team authorization
assignments and team member lists are not contributors.

Only active, visible release credits and team memberships on the exact latest
published release version are included. A newer draft does not replace that
published version and contributes nothing itself. The complete property, work,
unit and release chain must pass deletion, age and content-locale filters.
Participating teams must be active. The response is `Cache-Control: no-store`.

The JSON Schema is
`docs/schemas/fansub-catalog-releases-api-1.0.0.schema.json`; the contributor
response is described by `#/$defs/workContributors`.

## Compatibility

This additive endpoint does not change existing routes or stored data; no
migration is required.
