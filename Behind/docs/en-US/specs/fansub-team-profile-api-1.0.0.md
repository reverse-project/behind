# FanSub public team profile API 1.0.0

Status: current. Available when FanSub is installed and enabled.

`GET /fansub/catalog/teams/{id}` requires `FanSubCatalogManagement.Read` and
returns the public profile and published-release statistics for one active,
visible team:

```json
{
  "id": "00000000-0000-0000-0000-000000000001",
  "name": "Example Team",
  "shortCode": "ET",
  "description": "A team description.",
  "members": [
    { "name": "Alice", "status": "Active", "profileUrl": "#/user/00000000-0000-0000-0000-000000000002" },
    { "name": "Bob", "status": "Inactive", "profileUrl": null }
  ],
  "websiteUrl": null,
  "logoImageUrl": null,
  "releaseCount": 4,
  "workCount": 2,
  "languages": ["en-US", "hu-HU"]
}
```

The team must be publicly visible under its current approved profile version.
Missing, inactive, deleted or unapproved profiles return `404`. Each member's
required `status` is `Active` or `Inactive`. Each member's
`profileUrl` is the in-app public profile link only when that roster entry has
an approved account link for the current team profile version (a link pending
removal remains active until removal is approved). A link from an earlier
profile version continues to apply when the roster member remains present and
active in every intervening version; removing and later re-adding a name, or
reactivating an inactive member, does not restore an old link. A later profile
version's approved link to another account for the same member supersedes the
older link, even when the member remains present and active. Otherwise it is
null. Pending and rejected account links never produce profile links. A
`profileUrl` includes the account ID in `#/user/{id}`; there is no separate
account-ID field. Link statuses and registration workflow details are not
returned.
`websiteUrl` and `logoImageUrl` are nullable. The logo URL serves only the
team's current visible logo.

Counts and languages are derived from publicly visible published releases.
Drafts, deleted releases, hidden owners, inaccessible memberships and missing
pinned team versions are excluded. `workCount` counts distinct translated
works. Languages are distinct and sorted. Content-locale, age and deletion
visibility rules apply. Responses are not cacheable (`Cache-Control: no-store`).

Use the returned team ID with
`GET /fansub/catalog/intellectual-properties?teamId={id}` to page through
public catalog entries with visible releases credited to the team. The JSON
Schema is `docs/schemas/fansub-team-profile-api-1.0.0.schema.json`.
