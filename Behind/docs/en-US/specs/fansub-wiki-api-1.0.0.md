# FanSub wiki HTTP API 1.0.0

Status: current. The API is available only when the FanSub module is installed.
Every endpoint requires authentication and the grant shown below.

## Read pages

| Method and route | Grant | Contract |
| --- | --- | --- |
| `GET /fansub/wiki/pages?page=1&pageSize=20&search=guide` | `FanSubWikiManagement.Read` | Returns `{items:{total,page,pageCount,pageSize,items:[...]}}` with published pages only. |
| `GET /fansub/wiki/pages/{id}` | `FanSubWikiManagement.Read` | Returns a published page, or `404` when it is unpublished, deleted, hidden by content restrictions, or unavailable through its catalog references. |
| `GET /fansub/manage/wiki/pages?page=1&pageSize=20&search=guide&deleted=false` | `FanSubWikiManagement.Write` | Returns a paged management list. Set `deleted=true` to list removed records; this also requires `RawDatabase.Manage`. |
| `GET /fansub/manage/wiki/pages/{id}` | `FanSubWikiManagement.Write` | Returns an active page, or `404` when it is not available in the active management query. |

Page objects use camelCase: `{id,version,title,body,status,intellectualPropertyId,workId,coreArticleUrl,isDeleted}`. Nullable reference fields are JSON `null`. `status` is `0` for `Draft` and `1` for `Published`. Pagination uses the shared `PageResponse` fields `total`, `page`, `pageCount`, `pageSize`, and `items`.

Public queries expose only the latest published page version. They additionally require an active page and any referenced intellectual property or work to remain visible and backed by a published release. Draft, soft-deleted, age-restricted, hidden-locale, or unavailable-reference content is not returned publicly.

## Catalog choices

These endpoints require `FanSubWikiManagement.Write`, independently of catalog
management grants. They return active records visible to the caller's content
restrictions and locale, including records without published releases.
Responses use `Cache-Control: no-store`.

| Method and route | Contract |
| --- | --- |
| `GET /fansub/manage/wiki/catalog/properties?page=1&pageSize=20&search=name` | Paged choices `{id,name}`. |
| `GET /fansub/manage/wiki/catalog/properties/{id}` | One `{id,name}` choice, or `404`. |
| `GET /fansub/manage/wiki/catalog/works?page=1&pageSize=20&search=name&intellectualPropertyId={id}` | Paged choices `{id,name,intellectualPropertyId,intellectualPropertyName}`; the parent filter is optional. |
| `GET /fansub/manage/wiki/catalog/works/{id}` | One work choice of the same shape, or `404`. |

Search and pagination follow the shared management-list limits. Counts and
pages include only records visible to the caller.

## Manage pages

| Method and route | Grant | Contract |
| --- | --- | --- |
| `POST /fansub/manage/wiki/pages` | `FanSubWikiManagement.Write` | Creates a draft from `{title,body,intellectualPropertyId,workId,coreArticleUrl}` and returns `{id,version}`. |
| `POST /fansub/manage/wiki/pages/{id}` | `FanSubWikiManagement.Write` | Saves a new version using the same fields plus `expectedVersion`; stale versions return `409`. |
| `POST /fansub/manage/wiki/pages/{id}/publish` | `FanSubWikiManagement.Write` | Body `{expectedVersion}`. Publishes exactly that draft version; stale versions return `409`. |
| `POST /fansub/manage/wiki/pages/{id}/delete/versioned` | `FanSubWikiManagement.Delete` | Body `{expectedVersion}`. Soft-deletes only when the selected version is still current; stale versions return `409`. |
| `POST /fansub/manage/wiki/pages/{id}/restore/versioned` | `RawDatabase.Manage` | Body `{expectedVersion}`. Restores only when the selected deleted version is still current; stale versions return `409`. |
| `POST /fansub/manage/wiki/pages/{id}/hard/delete/versioned` | `RawDatabase.Manage` | Body `{expectedVersion}`. Permanently deletes only when the selected deleted version is still current; stale versions return `409`. |

Titles are required and limited to 200 characters. Bodies may be empty and are limited to 100,000 characters. Optional references are `null` or GUIDs and must resolve to active catalog records; a selected work must belong to a selected IP. `coreArticleUrl` may be `null` or a valid core article URL up to 2,048 characters. The persistence command validates these rules and returns a conflict response for rejected saves.

The visual editor stores formatted bodies as `fansub-wiki-delta-v1:` followed by a JSON Quill Delta document (`{"ops":[...]}`). Only text insertions, the `fansubWikiLink` and `fansubWikiCarriageReturn` embeds, and heading, bold, italic, underline, strike, list, blockquote and code-block formats are supported. Wiki link values are `[[page-id|label]]` tokens; backslashes and closing brackets in labels are escaped. Links cannot be inserted inside code blocks. The final insertion must end with a newline. Empty bodies may be empty strings. The 100,000-character limit applies to the complete serialized body, including the prefix and JSON. Other bodies are treated as plain text with wiki-link tokens. The API stores bodies as provided; clients must treat them as untrusted and reject malformed formatted documents rather than rendering arbitrary HTML or embeds.

Lifecycle mutations compare `expectedVersion` with the current active or deleted version inside a serializable transaction and return `409` rather than mutate a stale selection. Create, update, publish, and lifecycle mutations are guarded by exact-version checks. The management single-page query exposes only active records; use `deleted=true` to locate removed records and their versions before restore or permanent deletion.

`src/FanSub/Behind.FanSub.WebApi/FanSubWiki.http` contains request examples for all routes. The matching schema is `docs/schemas/fansub-wiki-api-1.0.0.schema.json`.

## Compatibility

This is the initial HTTP API contract over the existing FanSub wiki persistence model, including its catalog choice endpoints. No database migration or persisted-data conversion is required.
