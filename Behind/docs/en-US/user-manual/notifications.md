# Notifications

When signed in, the menu bell shows how many unread notifications you have.
Open the bell preview or **Notifications** to see the inbox. Open an item to
read it and visit its source, mark it read without opening it, or archive it.
The **Archived** folder lets you restore items. These actions affect only your
notification list, not the original message or moderation task.

Notifications cover private messages/replies, new reports, registration approvals,
forum moderation and review results, FanSub team-registration, account-link and
release submissions and decisions, contact requests and completed schedule runs.
Subscribe on a FanSub work or reader page to receive an alert when a release is
published, including revisions.
Wiki changes do not generate these alerts; unsubscribe to stop future alerts.
Account-link moderators can review link and removal requests from the
**Team account-link moderation** tab in FanSub administration.
You only see notices for content you can currently access. Existing email
notifications still work independently. Activity before the upgrade is not imported.

## Device notifications

Choose **Enable notifications on this device** in Notifications and accept
the browser permission prompt. This is optional and requires HTTPS plus an
administrator-configured Web Push service. Desktop and Android browsers support
Web Push; on iOS/iPadOS 16.4 or newer, add the website to the Home Screen first
and enable notifications from the installed app.

Alerts say only that you have a new notification; private message text and
identities do not appear on the lock screen. Opening an alert goes to the inbox
and still requires your account's current access.
**Disable on this device** unsubscribes this browser. Signing out or switching
accounts removes the device subscription; enable it again after signing in.
Expired/revoked sessions stop delivery, but an expired short-lived access token
does not stop it while the refresh session remains valid. Browser or OS settings
can also block alerts; delivery is best effort and may be delayed.

Administrators configure `Backend.Notifications` in Settings. Under
`backend.json` → `Backend › Notifications › WebPush`, select **Generate**
beside `PrivateKey` to create and save both VAPID keys. Enter a contact URI
such as `mailto:admin@example.com`, enable Web Push and save. Save or discard
other changes before generating. The private key stays masked. Replacing an
existing pair requires users to disable and re-enable notifications on every
device. Web Push is disabled by default. See
[configuration](../specs/configuration-json-1.2.0.md) for limits and supported
push services. The in-app inbox does not require Web Push.
