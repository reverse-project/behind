# Behind

Behind is a modular, self-hosted web application built with ASP.NET Core and .NET 11. It brings site and content management together with user and access administration, and can be extended with modules such as Contact, FanSub, Forum, Quotes, Sport, and Markdown Viewer. SQLite and PostgreSQL are supported.

## Features

- Manage sites, news, articles, galleries, downloads, and menus.
- Manage users, roles, access, and audit history.
- Read and archive module notifications from the menu bell; optionally subscribe to browser and mobile Web Push.
- Add modules for contact forms, fan-sub catalogs, forums, quotes, sports data, and Markdown documentation.
- Choose SQLite or PostgreSQL for application data.

## Documentation

- [All documentation and available languages](./Behind/docs/README.md)
- [English user manual](./Behind/docs/en-US/user-manual/README.md)
- [English developer documentation](./Behind/docs/en-US/developer/README.md)
- [Getting started](./Behind/docs/en-US/developer/GETTING_STARTED.md)

## Build and test

Requires the .NET 11 SDK version 11.0.101 or later and .NET 11 runtime version 11.0.1 or later. Install a newer .NET 11 SDK, then rebuild and redeploy self-contained applications and container images to include its runtime patch; updating the host runtime does not patch existing self-contained deployments. From the repository root:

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

## Notification setup

Run the application's database migrator before enabling the new inbox.
Web Push is opt-in and disabled by default: serve the app over HTTPS and configure
`Backend.Notifications.WebPush` with a VAPID subject, public/private key pair and
allowed push-service hosts. Keep the private key in protected configuration.
Android browsers support Web Push; iOS/iPadOS 16.4+ requires installing the web app
on the Home Screen. See the [notification guide](./Behind/docs/en-US/user-manual/notifications.md).

## Contributing

The GitHub repository is now the active development repository. Contributions are accepted through GitHub, subject to the project's review and contribution process.

## Support the project

If Behind is useful to you, consider [sponsoring its development](https://github.com/sponsors/reverse-project).

## License

Behind is licensed under the [GNU General Public License v2.0 or later](./LICENSE).
