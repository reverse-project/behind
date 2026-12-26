# PostgreSQL for migrator testing

Start or recreate the database container after changing the port binding:

```sh
podman compose -f Behind/examples/container-compose-postgres-migrator/compose.yml up -d
```

From the devcontainer, use this connection string:

```text
Host=host.containers.internal;Port=15432;Database=behind_migrator;Username=behind;Password=behind_test_only
```

On the Podman host itself, use `Host=127.0.0.1` instead. If
`host.containers.internal` cannot reach published ports, substitute a reachable
Podman host address.

**Testing only:** by default port 15432 is published on all host interfaces, and
the credentials are public test values. Restrict access with a firewall or set
`POSTGRES_BIND_ADDRESS` to a host interface address reachable from the
devcontainer. Setting it to `127.0.0.1` restricts access to the host but prevents
connections from a separately networked devcontainer.
