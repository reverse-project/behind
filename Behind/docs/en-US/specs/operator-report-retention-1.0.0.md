# Operator report retention 1.0.0

The [schema](../../schemas/operator-report-retention-1.0.0.schema.json) describes
the optional `OperatorReportRetention` section of `operator.json`. Defaults are
`RetentionDays: 0` (disabled) and `MaxGroupsPerSweep: 100`. Retention days
must be 0–36500 and the batch size 1–10000. Settings reload; invalid startup
settings are rejected. No migration of existing snapshots is performed.

When enabled and the Operator module is available, a sweep runs at startup and
hourly. It uses audited root creation time, not the run clock. Only completed
protected groups older than the cutoff are considered. Running roots or
children, duplicate invocation paths and roots without a creation timestamp
are preserved. Each group is deleted atomically in a serializable transaction;
errors, including unreadable snapshots, are logged and leave the transaction
uncommitted.
