# FanSub latest catalog releases widget API 1.0.0

Status: current. Available when FanSub is installed and enabled.

`GET /fansub/widgets/releases` returns the newest visible, published FanSub
catalog releases for a site widget. It lists FanSub catalog releases, not
Core downloads.

## Request

The route requires `FanSubTranslationManagement.Read`. Anonymous requests
receive 401; authenticated requests without the grant receive 403. The
response is `Cache-Control: no-store`.

| Query parameter | Type | Default | Behavior |
| --- | --- | --- | --- |
| `limit` | integer | 10 | Number of results, clamped to 1–100 |

The selected content locale is supplied through the existing
`X-Content-Locale` request header. When no locale is selected, the endpoint
returns unlocalized content only.

## Visibility and ordering

Only active, latest published release versions are returned. The release's
work unit, work, and intellectual property must also be active and publicly
visible. The query honors the same content-age restrictions and exact content
locale scope as the public FanSub catalog and reader endpoints. Publication,
deletion, age, locale, and owner-visibility filters are applied before
ordering and limiting.

Results use the shared audit creation order (`IModuleCreationOrder.NewestFirst`),
based on each release's first-version audit creation time. `createdAt` is
batch-read from those audit entries and is `null` when the creation entry is
missing.

## Response

Successful requests return an object with an `items` array; an empty catalog
returns `{"items":[]}`. Each item contains:

| Field | Type | Meaning |
| --- | --- | --- |
| `id` | UUID | Published release identifier |
| `intellectualPropertyName` | string | Public catalog property name |
| `workName` | string | Public work name |
| `workUnitName` | string | Public chapter, episode, or other unit name |
| `locale` | string | Release locale |
| `createdAt` | date-time or null | First-version audit creation time |
| `href` | string | Safe hash route to the authorized FanSub reader |

`href` uses `#/fansub/reader/{id}`. The response does not expose delivery URLs;
the reader and its delivery endpoints enforce their own translation-read
authorization and publication checks. The JSON Schema is
[`fansub-release-widget-api-1.0.0.schema.json`](../../schemas/fansub-release-widget-api-1.0.0.schema.json).
