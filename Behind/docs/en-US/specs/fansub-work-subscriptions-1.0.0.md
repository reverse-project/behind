# FanSub work subscriptions API 1.0.0

The authenticated user's subscription to a work is managed at
`/fansub/work-subscriptions/{workId}`. All operations require
`FanSubCatalogManagement.Read` and a signed-in user. Endpoint responses include
`Cache-Control: no-store`.

* `GET` returns `200` with `{"isSubscribed":true}` or `false`, as defined by
  the [JSON Schema](../../schemas/fansub-work-subscriptions-1.0.0.schema.json).
* `PUT` subscribes to a currently visible work and returns `204`.
* `DELETE` unsubscribes and returns `204`, including when the work is no longer visible.

`GET` and `PUT` return `404` for inaccessible or missing works. Unauthenticated
requests return `401`; missing grants return `403`. Mutations are idempotent.
Concurrent PostgreSQL changes can return `409` on a serialization conflict; clients can
read the current state and retry the desired mutation.
Each successful release publication, including a revision or a release in another
language, creates a notification for subscribers at publication time. Wiki changes
do not create these notifications. Notification access
and push delivery recheck the user's current permissions, locale, age and the
published release's visibility. Unsubscribing stops future notifications without
deleting existing inbox history.

The SQLite and PostgreSQL module migrations add subscription storage; no prior
data is changed and existing favourites do not create subscriptions.
