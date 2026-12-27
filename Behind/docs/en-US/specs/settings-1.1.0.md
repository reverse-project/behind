# Settings discovery and updates 1.1.0

Status: current. This release extends [settings 1.0.0](./settings-1.0.0.md)
alongside the [configuration 1.4.0](./configuration-json-1.4.0.md) contract.

## Discovery

`GET /settings` requires `Configuration.Read` and returns the
[settings response schema](../../schemas/settings-response-1.0.0.schema.json).
It lists existing configuration files and fields, including defaults for
missing known settings. Field values are strings; `array` and `object` values
contain JSON text. Displayed defaults are not written until changed.

For `appsettings.json`, `Serilog:Using`, `Serilog:Enrich` and
`Serilog:WriteTo`, `Serilog:AuditTo`, `Serilog:Filter` and
`Serilog:Destructure` are array fields rather than flattened array leaves.
Missing or null arrays show the embedded defaults, or an empty array when
there is no embedded default. A non-array section
remains available as its existing scalar leaves. Unknown properties are retained.
Nested values with sensitive property names are masked in collection responses;
the containing field's `sensitive` flag does not describe every child.
The existing logging and OpenTelemetry editors remain authoritative for their
own sections.

## Updates

`PUT /settings/{file}` requires `Configuration.Manage`; its request follows the
[settings update schema](../../schemas/settings-update-1.1.0.schema.json), with
`OrdinaryFileUpdateRequest` for ordinary files and `AppSettingsUpdateRequest`
for `appsettings.json`.
The `values` map contains typed changed values by colon-separated path.
For appsettings, `logging` and `openTelemetry` are also required. Full file
schema validation, read-only protection and atomic replacement remain in effect.

`openTelemetry.logging.filter` is optional or null. Otherwise it contains an
optional `default` level and an `overrides` array of `{source, level}` objects.
Category names are trimmed, nonempty and unique ignoring case; levels must be
one of the names in configuration 1.4.0. All OpenTelemetry settings reload
without a restart when the accepted configuration is applied, including
enabled flags, exporters, endpoints, protocols, service name, instrumentations,
log options and filter. Replacing providers may briefly overlap collection and
can interrupt in-flight telemetry. Failed reconfiguration retains the prior
provider and is logged. Older clients may omit the filter; as with other
OpenTelemetry fields, a full update replaces the section.

For the Serilog array fields, unknown entries, properties and JSON types
are preserved when submitted. Unchanged masked sensitive values are restored
from the prior file using the sensitive property name and mask, including when
entries move. A blank sensitive replacement is retained only when the original
entry has the same position and a unique unchanged name; ambiguous cases are
rejected. If different existing secrets share the same name and mask,
the request is rejected rather than guessing; replace the conflicting values
explicitly before editing that collection. Removing an entry or property
removes it, including its secret. Connection-string maps also preserve a
uniquely masked value when its key is renamed and reject ambiguous masks.
Removing a map entry or assigning null explicitly clears it.

## VAPID key generation

The `Backend:Notifications:WebPush:PrivateKey` field remains editable and
sensitive, and advertises the `generate` action. `POST /settings/backend.json/generate`
with `{"path":"Backend:Notifications:WebPush:PrivateKey"}` requires
`Configuration.Manage` and writable configuration. It creates a matching P-256
public/private VAPID pair, writes both values together, and returns the existing
`{path,otpUri:null}` response without either key. The private key remains masked
in discovery and must not be logged. Other configuration is preserved.

Generating again replaces both keys immediately. Existing subscriptions were
created for the old public key and users must disable and re-enable device
notifications. The Settings UI warns before generation and requires other
pending edits to be saved or discarded first.

## Compatibility and migration

The response envelope and field types are unchanged, but clients must handle
the Serilog arrays instead of assuming individual indexed scalar paths.
Deploy matching backend and frontend versions together. Existing configuration
files need no migration. A client must allow a field to be both editable and
have an action. Log-level changes retain their existing reload
behavior; restart the application after changing sinks, enrichers, filters,
destructuring or assemblies.
