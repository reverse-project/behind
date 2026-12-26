# Configuration JSON and settings 1.3.0

Status: current. This contract retains the complete
[configuration 1.2.0](./configuration-json-1.2.0.md) contract and its
[JSON Schema](../../schemas/configuration-1.2.0.schema.json), with the
following additive change.

## Custom homepage route

`frontend.json` accepts an application hash route, such as `#/news`, in
`Frontend.Sites.IndexSlug`, in addition to an existing published site slug.
Whitespace around the value is ignored. A non-root hash route selects the
corresponding application page at `#/` without changing the address. Normal
route authorization, module availability and content-locale rules apply.
The root route and routes that do not match the router fall back to the existing
homepage behavior. Single-segment paths that are not built-in or module routes
are treated as site slugs, not route aliases. Plain slugs continue to select a
published site; an empty value or an unpublished site displays the welcome page.

The public `GET /sites/index-route` returns HTTP 200 with a UTF-8 `text/plain`
body containing the configured non-root hash route, or an empty body when no
such route is configured. Responses use `Cache-Control: no-store`. The existing
`GET /sites/index` continues to return published sites and returns 404 for a
configured hash route. `GET /sites/settings` reports a null `indexSlug` for a
hash route because it does not identify a published site.

Existing configuration needs no migration. Upgrade the backend and frontend
together before configuring a hash route: older versions interpret this value
as a site slug. The schema is unchanged.
