# Configuration JSON and settings 1.4.0

This contract extends [configuration 1.3.0](./configuration-json-1.3.0.md).
The complete [schema](../../schemas/configuration-1.4.0.schema.json) adds
`OpenTelemetry.Logging.Filter`:

```json
{
  "OpenTelemetry": {
    "Logging": {
      "Filter": {
        "Default": "Warning",
        "Overrides": [
          { "Source": "Example.Component", "Level": "Error" }
        ]
      }
    }
  }
}
```

`Default` may be null; an absent filter or default adds no minimum. Levels are
`Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical` and `None`.
Overrides match categories case-insensitively on a complete dot-separated
prefix; the longest match wins. `None` suppresses logs. Existing Serilog and
provider thresholds still apply, and other sinks are unaffected.

All OpenTelemetry settings reload without an application restart when an
accepted `appsettings.json` change is applied. This includes enabled flags,
exporters, endpoints, protocols, service name, instrumentations, log options
and this filter. Replacing providers may briefly overlap collection and can
interrupt in-flight telemetry. Failed reconfiguration retains the prior
provider and is logged. Saving does not guarantee that all provider changes
are complete immediately. The [settings update contract](./settings-1.1.0.md)
describes validation.
Existing configurations need no migration. Older versions do not support the
new filter; upgrade backend and frontend together.
