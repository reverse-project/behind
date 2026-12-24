# FanSub catalog index HTTP API 1.0.0

Status: current. Available when FanSub is installed and enabled.

`GET /fansub/catalog/intellectual-properties?page=1&pageSize=10&search=title`
requires `FanSubCatalogManagement.Read`. It returns
`{items:{total,page,pageCount,pageSize,items:[{id,name,description,coverImageUrl,languages,teams:[{id,name,shortCode}]}]}}`.
The optional search matches IP names case-insensitively after trimming and is
limited to 200 characters. Results are ordered by name and then ID. Page size
defaults to 10 and is capped at 100.

Optional filters combine with `search` using AND:

| Parameter | Accepted values / matching |
| --- | --- |
| `team` | Trimmed, case-insensitive substring of a participating team's current active full name or short code, or the historical name/code pinned by the published membership, at most 200 characters. |
| `teamId` | Exact stable ID of a participating team. |
| `genre` | Trimmed, case-insensitive substring of an active genre name assigned to the IP or a visible work, at most 200 characters. |
| `kind` | `Manga`, `AnimeSeries`, `AnimeFilm`, `OriginalVideoAnimation`, `VisualNovel`, `LightNovel`. |
| `status` | `Active`, `Closed`, `Planned`, `Rejected`. |

Enum names are trimmed and case-insensitive. Empty or whitespace-only filters
are absent. Invalid enum names (including numbers and comma-separated names)
and overlong `team`/`genre` terms return `400` validation Problem Details with
errors keyed by query parameter; they are not silently ignored or truncated.
Existing `search` normalization and pagination behavior are unchanged.

When `team`, `teamId`, `kind` or `status` is supplied, the same visible work must match
all supplied work-related filters, including `genre`. IP-level genres are
inherited by every visible work. With only `genre` supplied, an IP-level genre
can also match a visible IP with no works. A team must participate in an
actually visible published release of the matching work,
not merely be assigned to a work. Memberships are matched to the exact selected
published release version and referenced team version; a newer draft neither
replaces that release nor supplies its memberships. The referenced team version
must still exist, and the team must currently be active and visible.
Soft-deleted releases are excluded even if an older published version exists.
Deleted or inaccessible
teams, memberships, genres, assignments and owners do not match.
Owner visibility, deletion, age and content-locale rules apply to all involved
entries before filtering, counting and paging. Multiple matching works or
releases never duplicate an IP.

All active IPs visible under the current owner, age and content-locale rules
are included, whether or not they have a published release. These filters
apply before counting and paging. `coverImageUrl` is null when no current
cover is available. Each card's deduplicated `languages` and `teams` aggregate
all visible published releases across its visible works, irrespective of which
work matched the filters. Teams come from release participation, not upload
assignments; exact published release and referenced team versions must exist,
and team labels are from the current active visible version. A newer draft does
not replace the last published version, but a deleted latest release is excluded.
Age, locale and deletion visibility apply to all related entities. Both arrays
are empty when no qualifying data exists. Languages are ordered ordinally and
teams by current name (case-insensitive), then ID. The response is not
cacheable (`Cache-Control: no-store`).

`GET /fansub/catalog/filter-Choices` requires `FanSubCatalogManagement.Read`
and returns `{teams:[string],genres:[string],teamItems:[{id,name,shortCode}]}` for the catalog's selectors.
Teams are current names of active visible participants in visible published
releases; genres are active genres assigned to visible IPs or works. Choices
are distinct and sorted. The UI selects team IDs; the legacy name filter remains available.

`GET /fansub/catalog/teams?page=1&pageSize=10&search=name&language=en`
requires the same grant and returns `{items:{total,page,pageCount,pageSize,
items:[{id,name,shortCode,description,websiteUrl,logoImageUrl,releaseCount,
workCount,languages}]}}`. It lists active visible teams, including teams with
no published releases. Search matches names or short codes case-insensitively;
language matches a published release locale case-insensitively. A two-letter
language also matches regional variants (for example `en` matches `en-US`);
longer locale filters continue to match exactly. Results are
ordered by name then ID. Counts are distinct visible published releases and
works, and languages are distinct and sorted. Drafts, deleted or restricted
owners, releases and memberships, and missing pinned versions are excluded.
The nullable logo URL serves only the team's current visible logo. These
responses are not cacheable.

Submitted team profiles appear only after their exact current version is
approved. Catalog-managed teams without a registration request remain visible.

`GET /fansub/catalog/intellectual-properties/{id}` returns the public IP
details and its browseable catalog: `{id,name,description,headerImageUrl,
coverImageUrl,aliases,genres,works}`. Each work includes its `id`, nullable
`coverImageUrl`, name, description,
kind, aliases, effective genres (direct plus inherited from the IP), visible
relationships, ordered work units, and links to available published releases.
`units` retains the complete flat list. `groups` contains ordered manga
volumes or anime-series seasons and their units, and `ungroupedUnits` contains
the remaining units. Light novels and visual novels also have volumes. Each group and unit has an `id` for its catalog links. Works of other kinds have no groups.
Every unit includes `isFiller`; public pages can filter the already returned,
unpaged episode lists locally without changing release or progress counts.
Each group has a nullable `coverImageUrl`; the image follows the same group,
work and IP visibility, age and content-locale restrictions as the catalog.
Each work unit includes `coverImageUrl` only when it has a current cover; the
image requires an active unit and a publicly visible owner chain.
Each work includes informational `status` (`Active`, `Closed`, `Planned` or
`Rejected`) and `translationProgress`, an array of per-language release counts.
Each entry contains `locale`, `completedUnits`, `totalUnits`,
`completedGroups` and `totalGroups`. A chapter or episode counts once per
language if it has at least one visible published release, regardless of how
many releases it has. The optional `totalUnits` on each group is entered by
editors; the work total is their sum only if every visible group has a total
and every visible unit has a group. Otherwise it is null. Group completion
counts are null. Unknown counts are null. These values do
not determine visibility or publishing; releases remain independently scoped.
Release links include their content locale and reader route. A relationship is
included only when both work owners are visible; its link points to the related
IP's public catalog page. Drafts and hidden or deleted catalog entries are
never included.

The optional `teamId` parameter restricts works and their published release
links and progress to the exact participating team. Without it, the full
visible catalog remains unchanged.

Work posters link to `#/fansub/catalog/{id}/works/{workId}`. This page loads the
same visible IP catalog and selects the work by its ID; an unavailable or
nonmatching work is not shown. Work cover URLs use the work-specific public
cover endpoint and remain subject to its visibility checks. The work page
previews up to five volumes or seasons in descending position order and links
to the complete searchable browser.

`headerImageUrl` is the separate IP header artwork. Both image URLs identify
the current image and are available only while the IP is publicly visible.
Cover upload and removal are described by the
[catalog covers API](./fansub-catalog-covers-api-1.0.0.md). The JSON Schema is
`docs/schemas/fansub-catalog-index-api-1.0.0.schema.json`; the team page and
filter choices are described by its `teamPage` and `filterChoices` definitions.

## Compatibility

The flat `units` list remains available to existing consumers. Existing
ungrouped units and their release identities are preserved.
