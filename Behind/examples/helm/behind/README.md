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
string. Changes to the connection settings or source password Secret roll the
app pod so its init container refreshes `database.json`.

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
cache PVC in this mode. Protect the generated Secret and config volume; a
change to the source password Secret rolls the app pod so it refreshes
`caching.json`.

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

For private registries, set `image.repository` and configure
`image.pullSecrets`. The chart runs the containers as UID/GID 1000 by default;
set `podSecurityContext` and `containerSecurityContext` to match the
permissions required by your cluster's storage provider.
