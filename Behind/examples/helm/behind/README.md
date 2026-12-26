# Behind Helm chart

This chart installs one Behind application per Helm release. Choose the app and
matching startup-tools and database-migrator images with `workload.image`:

| `workload.image` | Application image |
|---|---|
| `web` | `web` |
| `site-fse` | `sites/fse` |
| `site-rpdothu` | `sites/rpdothu` |
| `site-behinddothu` | `sites/behinddothu` |

The image bundle mappings are in `image.options` and can be overridden. The
web workload uses its dedicated `web-tools` image for startup configuration.
Set `image.tag` to a published Behind version to use that version for the app,
startup tools, and database migrator.

The startup tools and matching database migrator run sequentially as init
containers before the app starts. Startup creates configuration only when it
is missing, so generated settings, keys, and site data persist across pod
restarts. The default generated database configuration uses SQLite stored in
the release's data volume.

PostgreSQL and Valkey can be enabled as optional in-chart StatefulSets. When
enabled, the chart generates persistent credentials in a Kubernetes Secret,
configures the app to use the services, and waits for them before running the
database migrator or app. SQLite and in-memory caching remain the defaults
when both services are disabled.

## Install

Install the web application:

```sh
helm install behind ./Behind/examples/helm/behind \
  --set image.tag=latest \
  --set workload.ingress.enabled=true \
  --set workload.ingress.host=behind.example.com \
  --set workload.ingress.tls.enabled=true \
  --set workload.ingress.tls.secretName=behind-tls
```

Install a site as a separate release by selecting its image option:

```sh
helm install behind-fse ./Behind/examples/helm/behind \
  --set workload.image=site-fse \
  --set image.tag=latest \
  --set workload.ingress.enabled=true \
  --set workload.ingress.host=fse.example.com \
  --set workload.ingress.tls.enabled=true \
  --set workload.ingress.tls.secretName=fse-tls
```

Each release has one Deployment, Service, optional Ingress, and its own config
and data storage.

Enable the bundled PostgreSQL and Valkey services for a release with:

```sh
helm upgrade --install behind ./Behind/examples/helm/behind \
  --set postgresql.enabled=true \
  --set valkey.enabled=true
```

PostgreSQL and Valkey passwords are generated on first install and kept stable
on upgrades. Treat the chart's generated Secret as sensitive. Configure
`postgresql.persistence` and `valkey.persistence` to size or select storage;
set either persistence `enabled` to `false` only for disposable environments.
For bundled services, `postgresql.service.port` and `valkey.service.port`
configure normal client-facing Services. PostgreSQL and Valkey keep their fixed
container ports (5432 and 6379); separate headless Services keep StatefulSet
discovery stable.

To connect to an existing PostgreSQL server instead of installing one, enable
`postgresql.existing` and supply its address and database credentials. For
example, use a Kubernetes Secret named `production-postgres-auth` with a
`password` key:

```sh
helm upgrade --install behind ./Behind/examples/helm/behind \
  --set postgresql.existing.enabled=true \
  --set postgresql.existing.host=postgres.example.com \
  --set postgresql.existing.database=behind \
  --set postgresql.existing.username=behind \
  --set postgresql.existing.passwordSecret.name=production-postgres-auth \
  --set postgresql.existing.passwordSecret.key=password \
  --set postgresql.existing.sslMode=Require
```

The Secret must be in the release namespace, and the Helm identity needs
permission to read it. The chart creates `database.json` from these settings
and copies it into the workload config volume before startup and migration.
No PostgreSQL StatefulSet or database PVC is created for this mode. The
database must already exist and be reachable from the cluster. Protect the
chart-generated Secret and config volume because both contain the connection
string. After changing connection settings or the source password Secret, run a
Helm upgrade to regenerate `database.json` and restart the app; changing a
Kubernetes Secret alone does not roll the pod.

To connect to an existing Valkey server, set
`valkey.existing.enabled=true`, its host and port, and either a password or a
same-namespace Kubernetes Secret reference:

```sh
helm upgrade --install behind ./Behind/examples/helm/behind \
  --set valkey.existing.enabled=true \
  --set valkey.existing.host=valkey.example.com \
  --set valkey.existing.port=6379 \
  --set valkey.existing.passwordSecret.name=production-valkey-auth \
  --set valkey.existing.passwordSecret.key=password
```

The Helm identity needs permission to read the referenced Secret. The chart
generates `caching.json` with the Redis-compatible provider and copies it into
the config volume before startup. It does not create a Valkey StatefulSet or
cache PVC in this mode. Protect the generated Secret and config volume. After
changing the source password Secret, run a Helm upgrade to regenerate
`caching.json` and restart the app; changing a Kubernetes Secret alone does not
roll the pod.

After changing either referenced password Secret, run `helm upgrade --install`
again with the same release and values (for example, with `--reuse-values`).
Kubernetes does not automatically rerender this chart when a referenced Secret
changes. The upgrade updates the generated backend configuration and restarts
the workload. Restarting pods alone still uses the old chart-generated Secret.
The chart tracks only backend files it generated; operator-edited
files are preserved, and an ambiguous backend configuration makes the init
container fail rather than overwrite it.

The chart records the bundled PostgreSQL host, port, database and username and
rejects changes while its persisted identity exists. It also rejects switching
the application to a new password unless the stored Secret has first been
reconciled. Changing `postgresql.password` alone does not change the password
of a role in an initialized database. For password rotation, change the role
first (for example, use `\password <username>` in an interactive `psql`
session), update the `postgres-password` key in the release's backend Secret,
and then run a Helm upgrade with `postgresql.password` unset. If that value is
explicitly managed, update it through the protected values workflow and make
sure the Secret key matches before upgrading. Keep the old credential available
until the SQL password and Secret updates have both succeeded. Avoid putting
credentials in shell history or public command output. Changing the database,
username or service identity requires a deliberate data migration rather than
changing chart values.

## Configuration and storage

`workload.frontendUrl` is generated from the ingress host and TLS setting when
ingress is enabled. Otherwise, it defaults to the workload's in-cluster
Service URL. Set it explicitly if the application has a different public URL,
particularly when using an external ingress or proxy. Startup preserves
existing configuration, so update `frontend.json` on the config volume and
restart the workload if its public URL changes later.

The chart creates persistent claims for configuration (`1Gi`) and application
data (`10Gi`). Change sizes and storage classes with
`workload.persistence.config` and `workload.persistence.data`, or provide an
existing claim with `existingClaim`. Configuration volumes contain generated
security keys and credentials and must be protected accordingly.

The init containers generate a local SQLite configuration by default. Enabling
PostgreSQL and/or Valkey writes the corresponding connection settings from the
chart's Secret to the config volume before startup. Use durable storage for
application, config, and enabled service data; disabling persistence causes
that volume's contents to be lost when its pod is replaced.

On upgrade, chart-generated backend files are updated when their recorded
contents still match. Startup records the generated SQLite and memory defaults
before writing them, so an interrupted startup can verify their ownership on
retry. Use matching tools images that support
`--track-generated-backend-configuration`; older images cannot start this chart.
The chart also compares unmarked files with the prior
release's generated Secret content to recognize files from earlier chart
versions. Files edited by an operator are never replaced or removed. A
persisted file without a matching ownership marker or prior generated content
causes the init container to fail closed, even when its provider matches the
chart's default. Back up and reconcile the backend settings manually, or remove
the file only after confirming it is chart-generated, then restart the release.
This avoids overwriting unrelated connection strings or deleting operator
configuration during backend transitions.

Before disabling bundled PostgreSQL, back up and migrate any required database
data and verify the new database is usable. The bundled PostgreSQL StatefulSet
and its chart-managed PVC are removed when the service is disabled. If the
chart-owned `database.json` is recognized, it is removed and startup creates
the default SQLite configuration; the application then uses a new or existing
SQLite database, not the former PostgreSQL data. Do not disable PostgreSQL as a
way to migrate data automatically. If PostgreSQL is later re-enabled, the chart
replaces that generated SQLite file only while its recorded contents still
match; edited or unverified configuration fails closed.

For private registries, set `image.repository` and configure
`image.pullSecrets`. The chart runs the containers as UID/GID 1000 by default;
set `podSecurityContext` and `containerSecurityContext` to match the
permissions required by your cluster's storage provider.
