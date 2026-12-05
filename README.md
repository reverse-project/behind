# Behind

Behind is a modular, self-hosted web application built with ASP.NET Core and .NET 11. It brings site and content management together with user and access administration, and can be extended with modules such as Forum, Quotes, Sport, and Markdown Viewer. SQLite and PostgreSQL are supported.

## Features

- Manage sites, news, articles, galleries, downloads, and menus.
- Manage users, roles, access, and audit history.
- Read and archive module notifications from the menu bell; optionally subscribe to browser and mobile Web Push.
- Add modules for forums, quotes, sports data, and Markdown documentation.
- Choose SQLite or PostgreSQL for application data.
- Develop and orchestrate services with .NET Aspire.

## Documentation

- [All documentation and available languages](./Behind/docs/README.md)
- [English user manual](./Behind/docs/en-US/user-manual/README.md)
- [English developer documentation](./Behind/docs/en-US/developer/README.md)
- [Getting started](./Behind/docs/en-US/developer/GETTING_STARTED.md)

## Build and test

Requires the .NET 11 SDK. From the repository root:

```sh
cd Behind
dotnet restore Behind.slnx
dotnet build Behind.slnx
dotnet test tests/Behind.Tests/Behind.Tests.csproj
```

The test suite includes disposable PostgreSQL and Valkey integration tests using Testcontainers
and requires a running Docker-compatible engine. To run just these tests:

```sh
dotnet test tests/Behind.Tests/Behind.Tests.csproj --filter "Category=Integration"
```

To verify Operator's domain, graph schema, SQLite persistence and real PostgreSQL
migrations together, use the same container setup with:

```sh
dotnet test tests/Behind.Tests/Behind.Tests.csproj --filter "FullyQualifiedName~Behind.Tests.Operator"
```

For rootless Podman, start its API socket (`systemctl --user start podman.socket`)
and set `DOCKER_HOST=unix://$XDG_RUNTIME_DIR/podman/podman.sock`.
The test assembly also discovers `CONTAINER_HOST`, the mounted Podman socket, or
the rootless `$XDG_RUNTIME_DIR/podman/podman.sock` before Testcontainers initializes.
This applies equally to `dotnet test`, Test Explorer and both VS Code coverage
tasks, without a Docker CLI or a Docker alias. An explicit `DOCKER_HOST` wins;
an existing Docker socket keeps standard Docker discovery.
Inside the devcontainer, use `DOCKER_HOST=unix:///run/podman/podman.sock` and
`TESTCONTAINERS_HOST_OVERRIDE=host.containers.internal` so mapped ports are reachable.

The devcontainer forwards the host `DOCKER_HOST`, translating the mounted rootless
Podman socket to its container path. It exports the endpoint and defaults to VS Code
and terminals. Rebuild the devcontainer to refresh the endpoint. If the Podman host's
mapped ports are not reachable through `host.containers.internal`, set
`TESTCONTAINERS_HOST_OVERRIDE` to a reachable engine-host address (not the container
IP). The host environment's override is forwarded when creating the devcontainer;
no machine-specific IP is checked into the repository.
Set `TESTCONTAINERS_RYUK_DISABLED=true` when using rootless Podman; tests still dispose
their containers on completion or assertion failure, but an interrupted test process
may require manual cleanup. Leave Ryuk enabled with Docker.
Podman auto-discovery supplies this setting only when it is absent; explicit
Ryuk and host overrides are preserved. When setting `DOCKER_HOST` yourself outside
the devcontainer, also configure the appropriate Ryuk and mapped-port options.
The PostgreSQL image is configured in
[postgresql.testsettings.json](./Behind/tests/Behind.Tests/postgresql.testsettings.json)
and defaults to `postgres:latest`. An unavailable engine fails the integration tests
rather than silently skipping them. To run without containers, use
`--filter "Category!=Integration"`.
The HybridCache tests use the Valkey image from
[caching.testsettings.json](./Behind/tests/Behind.Tests/caching.testsettings.json).

For configuration and instructions to run the application, see the [Getting Started guide](./Behind/docs/en-US/developer/GETTING_STARTED.md).

## Operator database migrator

The [standalone Operator migrator](./Behind/src/Operator/Behind.Operator.Database.Migrator)
applies only Operator's SQLite/PostgreSQL migrations to your configured installation
database. From the repository root:

```sh
dotnet run --project Behind/src/Operator/Behind.Operator.Database.Migrator -- --config /path/to/installation/database.json
```

Use the existing `Database:Provider`, `Database:Key`, and `ConnectionStrings`
configuration. Environment/command-line settings override the JSON; no default
connection is shipped. Run from the installation directory for relative SQLite
paths, or configure an absolute data-source path. The command exits after completion,
supports safe reruns, and fails on missing configuration or migration errors.
It does not run Core/versioning migrations, seed built-in users, or install Operator
into the web host.

## Notification setup

Run the application's database migrator before enabling the new inbox.
Web Push is opt-in and disabled by default: serve the app over HTTPS and configure
`Backend.Notifications.WebPush` with a VAPID subject, public/private key pair and
allowed push-service hosts. Keep the private key in protected configuration.
Android browsers support Web Push; iOS/iPadOS 16.4+ requires installing the web app
on the Home Screen. See the [notification guide](./Behind/docs/en-US/user-manual/notifications.md).

## Contributing

This GitHub repository is a mirror. To contribute, reach out to me to request access to the private Git repository.

## Support the project

If Behind is useful to you, consider [sponsoring its development](https://github.com/sponsors/reverse-project).

## License

Behind is licensed under the [GNU General Public License v2.0 or later](./LICENSE).
