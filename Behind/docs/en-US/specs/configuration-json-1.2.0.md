# Configuration JSON and settings 1.0.0

Status: current. This release extends the published
[configuration 1.1.0](./configuration-json-1.1.0.md) contract for runtime
validation. The complete [JSON Schema](../../schemas/configuration-1.2.0.schema.json)
retains the released definitions and covers the changes described below.

## Sign-in email template

The SMTP `Email.Templates` dictionary accepts `EmailSignInAlert`, an HTML
template with `{{RemoteIp}}` and `{{UserAgent}}` placeholders. Values are
HTML-encoded before substitution. `GET /settings/email` includes the built-in
template in `defaultTemplates`, and `PUT /settings/email` accepts its name in
`smtp.templates`. An absent or empty override uses the existing built-in alert.
Existing configuration requires no migration. Older versions do not use this
override and their settings endpoint may reject it; upgrade the backend and
frontend together before configuring it.

## Inbox and Web Push

`backend.json` adds `Backend.Notifications`. `Enabled` defaults to true,
`PollIntervalSeconds` to 60, `PageSize` to 20 and `MaxPageSize` to 100.
All numeric settings must be positive; `PageSize` must not exceed `MaxPageSize`.
The inbox is available without push configuration.

`Backend.Notifications.WebPush.Enabled` defaults to false. Enabling delivery
requires a VAPID P-256 key pair (`PublicKey`, `PrivateKey`) in base64url form
and a valid `Subject` contact URI (`mailto:` or HTTPS). Keep the private key
secret; Settings masks it and requires Configuration.Manage for changes.
Keys and subject default to empty strings. The browser receives only the
public key. Rotate keys only with a plan to renew browser subscriptions.

`AllowedHosts` defaults to Google FCM, Mozilla, Apple and Windows push services,
as enumerated in the schema. Custom providers must be explicitly listed.
Endpoints require HTTPS and public addresses; redirects, credentials, local
networks and metadata destinations are rejected. `EndpointMaxLength` defaults
to 2048; `DeliveryTimeoutSeconds` to 15; delivery `BatchSize` and
`SubscriptionBatchSize` to 100; `MaxAttempts` to 3; `RetryDelaySeconds` to 60.
These settings reload. Startup generation includes every default in backend.json,
which is already mounted by the container example.

This is additive: omitted sections retain existing behavior and do not enable
Web Push. Run the Core database migrator to add notification, receipt, device
subscription and push delivery tables. Existing content and email delivery
queues are unchanged; in-app events start with new activity after upgrade.
See [notification API 1.0.0](./notifications-1.0.0.md) for subscription contracts.

## Covered configuration

The schema covers Backend (accounts, modules, comments, downloads, scheduler,
forwarded headers, content restrictions and audit budgets), Frontend (site,
sites, galleries, carousels and static files), Security (accounts, notifications,
JWT, magic links, elevation, data protection and OIDC), Database, Caching,
ConnectionStrings, Email, Serilog minimum levels, OpenTelemetry, Forum and
MarkdownViewer. Converted values retain their existing JSON shapes and existing
domain validation remains authoritative. Additional custom properties remain
supported.

## Module switches

`backend.json` accepts an optional `Backend.Modules` object whose lowercase
descriptor keys map to JSON booleans:

```json
{
  "Backend": {
    "Modules": {
      "contact": true,
      "quotes": true,
      "sport": true,
      "forum": false,
      "markdownviewer": true
    }
  }
}
```

Missing switches, a missing section and a null section mean enabled. Core is
required and ignores attempts to disable it. Settings only offers installed
optional module keys and rejects unknown or Core switch updates.

Switches reload without a server restart. Every module API is identified by
`ModuleEndpoint` metadata; disabled requests and module frontend assets return
404 before invoking their handlers, with no-store caching. Reloading a switch
to false cancels active module request tokens. Completed operations are not
undone; cancellation remains cooperative.

`GET /modules` keeps its existing response shape but omits disabled descriptors.
Their routes, administration pages, styles and widgets are not discovered.
Public menu links, including localized and nested links, and layout widgets
are filtered. Shared report evidence, content-locale/age editing and raw table
entrypoints also enforce availability.

The installed catalog and flattened EF model do not change. Tables, files,
versions, audit history, grants and configuration remain intact. Module settings
remain accessible to authorized developers so modules can be re-enabled.
Saving switches refreshes the current browser; other open browsers must reload
to remove already rendered content. Server access is blocked on configuration
reload regardless of browser state.

## Complete settings discovery and updates

`GET /settings` requires Configuration.Read and returns the
[settings discovery 1.0.0 schema](../../schemas/settings-response-1.0.0.schema.json):

```json
{
  "readOnly": false,
  "files": [{
    "name": "backend.json",
    "editor": null,
    "fields": [{
      "path": "Backend:Scheduler:Enabled",
      "type": "boolean",
      "value": "true",
      "sensitive": false,
      "editable": true,
      "action": null,
      "options": null
    }]
  }]
}
```

Every known property of an existing configuration file is included even when
absent or null. Displaying defaults never writes them to disk. Unknown populated
scalar fields remain available. Dedicated email, logging/OpenTelemetry, OIDC and
forwarded-header editors retain their validation and secret handling.

Field types are `string`, `number`, `boolean`, `array` or `object`. Values remain
strings in the discovery response; arrays and maps contain JSON text and have
validated JSON editors. Optional choices use `{ value, label }` options.
`action` is null, `generate` or `rotate`; action-managed secrets cannot be typed.
Existing property casing is preserved without introducing duplicate paths.

`PUT /settings/{file}` requires Configuration.Manage and accepts
`{ "values": { "<colon-separated path>": <typed JSON value> } }`.
Only changed values are written. Known missing fields can be created; unknown
missing fields, wrong value types, overlapping paths and case-equivalent
duplicate paths are rejected with 400. Full candidate documents are validated
before replacing the file. Unknown existing array entries remain editable.
The appsettings editor submits its existing logging/OpenTelemetry payloads
together with additional scalar changes, without allowing those scalar changes
to overwrite the dedicated editor sections.

Secrets are masked. Connection maps preserve unchanged masked values and blank
secret replacements; removing an entry or explicitly setting it to null clears
it. Empty new connections retain the existing fallback semantics. Duplicate
case-equivalent connection names are rejected. Generating a missing JWT signing
key creates it; rotating an absent magic-link secret initializes it while
preserving configured limits. Automatic rotation still skips unconfigured links.

Read-only configuration rejects all writes and secret actions with 403. File
and permission errors retain their existing status codes. Invalid JSON editors
show a localized error and do not send an update.

## Defaults, compatibility and migration

Core defaults come from configuration records; module-specific defaults are
declared in the schema (Forum moderation `Post`, Documentation title
`Documentation`, default document `README.md`). Startup generation includes
module switches and the default compressed MIME-type list.
`Frontend.StaticFiles.CompressedMimeTypes` now replaces, rather than appends to,
the default list; an explicit empty array disables compression for all types.
Previously omitted lists retain the defaults. Installations that relied on
implicit appending must list every desired MIME type.

Configuration changes alone require no database migration. Run the service-user
migrations before enabling MCP. Existing files can omit all new keys.
Deploy the backend and frontend together: older clients do not have array/map
editors. Startup-only database, caching, certificate, OIDC and telemetry settings
still require their documented restarts; module switches do not.

Regression tests cover missing defaults, type checks, collection updates, secret
preservation, initialization, all actual module endpoints and assets, cancellation,
public navigation/layout filtering and installed database-model retention.

## MCP and service users

The new `Backend.Accounts.ServiceUser` and `Backend.Mcp.Enabled` switches default to false. MaxRequestBytes and MaxResponseBytes are positive integers defaulting to 1048576. AllowedOrigins is a string array defaulting to empty. Switches reload without restart. ServiceUser is an independent User subtype with an EF shadow key and its own access, never creator delegation. The User Administration page manages credentials and access with permission checks and read-only protection; Settings retains the configuration switches. Full contract: [MCP and service users](./mcp-service-users-1.0.0.md). Run the new user migrations before enabling the feature; all previous configuration fields remain unchanged.

## Runtime and compatibility

Common embeds the published schemas; `JsonSchemas` caches compiled validators and
never fetches schemas from user-provided URLs. `ConfigurationSchema` validates a
candidate document before the shared file writer replaces any bytes, inside its
existing write gate. Startup generation also validates before writing.
Generic Settings, email, logging/OpenTelemetry, OIDC, secret generation and
automatic magic-link rotation all use that shared writer. Settings APIs return
400 and log a value-free warning on schema rejection; internal writers throw
an explicit `ConfigurationSchemaException`. No rejected candidate changes a file.

Validation uses case-insensitive configuration property names without changing
the stored document or dictionary keys. Missing properties keep existing defaults.
Optional records and values accept null where the existing binders do. Additional
properties stay allowed because the configuration system and module extensions
already preserve them. Where no tighter constraint is documented, numbers remain
JSON numbers, including negative values and fractions, matching the generic
Settings editor. Existing runtime fallback/clamping policies remain.
Domain validation, locale discovery, permissions, read-only rules, secret masking
and dedicated editor validation remain authoritative and are not replaced.

The schema checks known record shapes; it does not claim that every syntactically
valid string is a usable URI, secret, installed locale, cron expression or provider.
These contextual checks remain in existing converters and application validators.
Custom module sections outside this schema remain extensible; adding a known
record requires a schema definition and coverage tests in the same change.

## Audit search resource budgets

`backend.json` adds two optional numeric properties under `Backend`:

| Property | Default | Meaning |
| --- | --- | --- |
| `AuditSearchMaxEntries` | 10000 | Maximum audit entries scanned by a label search. |
| `AuditSearchMaxCandidates` | 10000 | Maximum candidate window retained for a requested label-search page. |

Both values are read through configuration for each search and clamped to at least
1 at runtime. A search exceeding its scan budget or requesting a page beyond the
candidate budget returns HTTP 400 rather than an incomplete successful result.
The schema accepts 32-bit signed integers for both budgets. Values that cannot
be read as integers at runtime use the corresponding default.

This is an additive configuration change: files omitting these properties retain
the defaults, and existing installations require no file migration. Startup
generation includes both defaults. Configuration 1.0.0 documents and schemas
remain unchanged; runtime validation uses configuration 1.2.0. Deployments
that previously searched larger audit sets must narrow the search or deliberately
increase the configured budgets. This bounded-search behavior is a security repair.

## Gallery pixel budget

The signed Int64 validation and write normalization for `Frontend:Galleries:MaxDecodedPixels` carry forward from [configuration 1.0.2](./configuration-json-1.0.2.md). Missing or nonpositive values still use the existing default.

## Trusted forwarders

The optional `Backend:ForwardedHeaders` object in `backend.json` contains `Enabled` (default false), `KnownForwarders` (default empty string array), and `ForwardLimit` (positive integer, default 1). No migration is required. Settings reads and writes the section through `GET` and `PUT /settings/forwarded-headers` using the JSON fields `enabled`, `knownForwarders`, and `forwardLimit`. Changes take effect on reload.

## Account families

In `security.json`, `Security.Accounts.Subaccounts` defaults to true. Setting it to false disables family management and switching. `Security.Accounts.LinkUnlink` defaults to false. Enable both to allow invitations, confirmation and release. Existing files can omit the entire Accounts object. Disabling a feature preserves stored relationships.

`Backend.Accounts.SubaccountSwitch` in `backend.json` independently enables switching and defaults to true. Settings exposes it even when absent. Disabling it rejects switch requests with 404 and leaves family management and existing sessions unchanged. `GET /accounts/settings` exposes `subaccountSwitch`; the client reads it at startup and hides the switch control when disabled. Reload an open browser to refresh its control after a configuration change. The broader `Security.Accounts.Subaccounts` gate still applies.

The optional `Security.Accounts.SwitchPinMaxLength` setting accepts positive 32-bit integers and defaults to 128. The limit applies to both PINs on creation, to PIN updates and to switching. Settings rejects invalid values; a nonpositive manually configured value causes PIN requests to fail with 500 and logs an error. Lowering the limit preserves stored PINs, but switching with a longer PIN returns 400. Raise the limit to use a longer stored PIN again. Full sign-in remains available. No data migration is needed.

## Sign-in notification delivery deadline

`Security.SignInNotificationTimeoutMilliseconds` in `security.json` sets the
maximum time spent waiting for a post-commit sign-in security alert. It defaults
to 10000 milliseconds and accepts positive 32-bit integers. Timeout cancels
cancellable email providers and bounds waiting for providers that expose only
the basic email sender interface. Delivery failures and timeouts are logged;
they do not undo a committed sign-in. Existing files may omit the property,
and startup generation includes its default. No data migration is needed.
