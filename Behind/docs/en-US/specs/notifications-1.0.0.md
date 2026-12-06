# Notifications and Web Push 1.0.0

Status: current. New additive API; [JSON Schema](../../schemas/notifications-1.0.0.schema.json).
Previous APIs and email queues are unchanged. Core migrations add `Notifications`,
`NotificationReceipts`, `WebPushSubscriptions` and `WebPushDeliveries`, with
append-only composite Key/Version identities. Times come from audit entries.
Existing activity is not backfilled.

## Inbox

All operations require a valid signed-in user and return `Cache-Control: no-store`.
`GET /notifications?folder=inbox&page=1&pageSize=20` returns
`{items,total,page,pageSize,pageCount,unreadCount}`. Folder is `inbox` or
`archived`; page starts at 1. Default page size and its maximum are configured
in `Backend.Notifications`. Items contain `{id,version,titleKey,link,createdAt,
isRead,isArchived}`. `id` is a UUID, `version` is the user's receipt version
(0 before any action), `titleKey` is a localization key, `link` is a safe hash
route, and `createdAt` is an audit-derived ISO UTC timestamp or null.
Ordering is descending creation time, then UUID. Counts include only currently
visible items; unread counts exclude archived items.

`POST /notifications/{id}/read`, `/archive`, `/restore` require
`{"version":<observed receipt version>}`. Success is 204, missing/inaccessible
notification is 404, stale version is 409, and invalid input is 400.
Read does not archive; archive does not alter read state; restore returns an
archived notification to the inbox. State belongs to the user, not the role.
A disabled inbox returns 404; an unauthenticated request returns 401.

Notifications are recipient-specific or grant-targeted. Listing, counting,
actions and push recheck live grants, module availability and module-owned
visibility. Reading or archiving does not modify the original message, report,
moderation task or email queue. Deleted/inaccessible source records disappear
from the user's view without destroying receipt history.

## Module integration

Modules inject `IModuleNotifications` from Common.Database.Modules and call
`Raise(ModuleNotification, cancellationToken)` inside their content transaction.
The record contains `ModuleKey`, stable `EventKey`, `TitleKey`, `Link`,
`Option<Guid> RecipientId` and `Option<string> RequiredGrant`. At least one
audience is required; if both are supplied, both must match. Retry of the same
module/event/recipient is idempotent. Never put message bodies, email addresses,
private participant labels or secrets into the title or route.

Register Common.WebApi `IModuleNotificationAccess` in the owning module.
`CanRead(HttpContext,userId,notification,cancellationToken)` checks source
existence, parent, locale, age and deletion visibility without Core references.
The inbox checks module switches and audience grants before invoking it.
Versioned commands execute their `Saved` hook inside the save transaction.

Core emits private-message/reply, report, registration approval/approved and
schedule-run notices. Forum emits pending moderation and review outcome notices;
Contact emits new request notices. Private-message audiences match the existing
hidden-recipient, live-role and private-reply policy and do not require email.
Schedule notices respect Never/Always/Success/Failure and target active user
participants and live role members; external email-only participants receive
email, not inbox entries. Role membership is rechecked when viewing notices.
Publishing occurs after the run is saved; publishing failures are logged and
do not change the recorded action outcome.

Background delivery requires the adapter's explicit `CanReadForUser` opt-in
(the default denies access). It uses live access and a temporary visibility
scope with the user's birthday and saved locale, restoring the previous scope
afterwards. Missing locale is neutral and does not bypass locale isolation.

## Push subscriptions

Only human sessions can subscribe. All responses are no-store.
`GET /notifications/push/config` returns `{enabled,publicKey,pollIntervalSeconds}`.
`publicKey` is empty unless delivery is enabled with valid VAPID settings.
`GET /notifications/push/subscriptions` returns the user's enabled devices as
`[{id,version,endpoint}]`; encryption secrets are never returned.

`POST /notifications/push/subscriptions` accepts
`{endpoint,keys:{p256dh,auth}}`. Endpoint must be HTTPS on an allowed public push
service. Keys are base64url: an uncompressed P-256 public point and 16-byte auth
secret. Success returns 200 `{id,version}`, invalid input 400, unauthenticated
401, conflicting ownership 409, disabled/misconfigured push 503.
An endpoint belongs exclusively to one account; it cannot be reassigned to
another user through a client-supplied user ID.
`DELETE /notifications/push/subscriptions/{id}` disables one's own device,
returning 204 or 404. Browser account changes unsubscribe the local device.

Delivery uses encrypted `aes128gcm` Web Push and VAPID. The generic payload is
`{"title":"Behind","body":"You have a new notification","link":"#/notifications"}`.
It never includes source content or identities. Current session ownership,
refresh validity, access and source visibility are checked before sending.
Delivery claims persist before network I/O; failures are logged independently
of inbox state. Transient failures have configured bounded retries; 404/410
expires the subscription. Retries can cause duplicate generic alerts after
uncertain interruptions; they never mark a notification read.

HTTPS and explicit browser permission are required. Android supports browser
Web Push; iOS/iPadOS 16.4+ requires an installed Home Screen web app.
No native APNs/FCM app token API or private offline cache is introduced.
The root worker only handles push, notification clicks and local alert clearing.
Clicks can open only a same-origin hash route and require normal authorization.

See [configuration 1.2.0](./configuration-json-1.2.0.md) for defaults, VAPID keys,
allowed hosts, delivery budgets and migration requirements.
