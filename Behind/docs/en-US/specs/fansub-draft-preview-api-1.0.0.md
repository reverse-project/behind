# FanSub draft-page preview URL API 1.0.0

Status: current. Available when FanSub is installed and enabled.

`GET /fansub/manage/releases/{releaseId}/pages/{pageId}/preview-url?releaseVersion={version}`
requires authentication and the `FanSubTranslationManagement.Write` grant. The
release must be the current active draft at the requested version, and the page
and its image must belong to that release. A successful response is
`200 application/json` with a page-specific `imageUrl` and its `expiresAt`;
the response shape is defined by
[the schema](../../schemas/fansub-draft-preview-api-1.0.0.schema.json).

The URL is a protected bearer link that expires 60 seconds after issuance.
Opening `GET /fansub/pages/draft-preview/{token}` does not require a session,
so anyone holding the link can view that page until it expires. The endpoint
revalidates the draft version, page-to-image relationship, and scoped file.
Issuance resolves the draft's effective content locale, including inherited
assignments. It does not depend on the management request's selected locale.
The URL includes the effective locale as the `contentLocale` query parameter
when one is assigned, and redemption is restricted to that same locale.
Both issuance and image responses use `Cache-Control: no-store`; the image
response also uses `Referrer-Policy: no-referrer`. Invalid, expired, changed,
or unavailable previews return 404. The authenticated issuance endpoint
returns 400 for an invalid release version and 403 when the caller lacks the
required grant.

## Compatibility

This adds an issuance endpoint and a short-lived image endpoint. The existing
authenticated draft-page image route remains available to existing clients.
No database migration is required.
