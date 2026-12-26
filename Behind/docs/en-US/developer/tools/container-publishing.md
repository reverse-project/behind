# Container Publishing Scripts

The scripts in the repository's [`tools`](../../../../tools) directory build and publish the application's container images. The default destination prefix is `ghcr.io/reverse-project/behind`.

## Requirements

- The .NET SDK required by the projects (currently .NET 11)
- Podman
- Access to the destination container registry and credentials for `podman login`

Runtime configuration JSON files in project directories are copied to Debug build
output, but not Release build output or published packages and images. They are
not required to build or publish. Provide the appropriate configuration separately
when running a published application. Publishing fails if unexpected JSON files
remain in the publish directory; use a clean directory or remove the stale files.

The applications are published self-contained and require .NET runtime 11.0.1
or later. Rebuild and redeploy existing images after the security update for
[CVE-2026-128145](https://github.com/advisories/GHSA-jhxf-6qff-p2jg);
updating the host runtime or base image alone does not replace the runtime
embedded in an already published application.

## Running the scripts

Run an individual script from any directory:

```bash
cd tools
bash publish-web-container.sh
```

Pass a repository prefix as the first argument to use a different destination, for example:

```bash
bash publish-web-container.sh registry.example.com/reverse-project/behind
bash publish-all.sh registry.example.com/reverse-project/behind
```

The prefix must identify a container registry and repository namespace, without a URL scheme or trailing slash. Use a registry that supports container pushes; GitHub's container registry uses `ghcr.io`, not `github.com`.

Each individual script runs `podman login` for the registry in the prefix (including any port), prompting for credentials if needed. `publish-all.sh` logs in once and runs all container publishing scripts sequentially without further logins. Podman's normal credential storage and authentication options apply.

Each script logs its progress, publishes Linux x64 and ARM64 images, then pushes a multi-architecture manifest with `latest` and the project version tags. Errors stop publishing immediately; a locally created manifest is removed on failure when possible. A failed push may already have published earlier tags or images, which are not rolled back.

| Script | Image |
|---|---|
| [`publish-core-tools-container.sh`](../../../../tools/publish-core-tools-container.sh) | Core Tools CLI |
| [`publish-core-database-migrator-container.sh`](../../../../tools/publish-core-database-migrator-container.sh) | Core database migrator |
| [`publish-web-container.sh`](../../../../tools/publish-web-container.sh) | Web application |
| [`publish-web-database-migrator-container.sh`](../../../../tools/publish-web-database-migrator-container.sh) | Web database migrator |
| [`publish-web-tools-container.sh`](../../../../tools/publish-web-tools-container.sh) | Web Tools host (`web-tools`, used by Compose and the Helm chart) |
| [`publish-sites-fse-container.sh`](../../../../tools/publish-sites-fse-container.sh) | FSE site |
| [`publish-sites-fse-database-migrator-container.sh`](../../../../tools/publish-sites-fse-database-migrator-container.sh) | FSE database migrator |
| [`publish-sites-fse-tools-container.sh`](../../../../tools/publish-sites-fse-tools-container.sh) | FSE Tools CLI |
| [`publish-sites-rpdothu-container.sh`](../../../../tools/publish-sites-rpdothu-container.sh) | RP.hu site |
| [`publish-sites-rpdothu-database-migrator-container.sh`](../../../../tools/publish-sites-rpdothu-database-migrator-container.sh) | RP.hu database migrator |
| [`publish-sites-rpdothu-tools-container.sh`](../../../../tools/publish-sites-rpdothu-tools-container.sh) | RP.hu Tools CLI |
| [`publish-sites-behinddothu-container.sh`](../../../../tools/publish-sites-behinddothu-container.sh) | Behind.hu site |
| [`publish-sites-behinddothu-database-migrator-container.sh`](../../../../tools/publish-sites-behinddothu-database-migrator-container.sh) | Behind.hu database migrator |
| [`publish-sites-behinddothu-tools-container.sh`](../../../../tools/publish-sites-behinddothu-tools-container.sh) | Behind.hu Tools CLI |
| [`publish-all.sh`](../../../../tools/publish-all.sh) | Runs all publishing scripts |

## Refreshing deployments

Run a refresh script from the directory containing the deployment's Compose file. Podman Compose must support `config --images` with a service name, returning only that service's image. The scripts log in, verify the resolved Compose image names, pull the three `latest` images, run startup generation and the matching database migrator, then recreate the application service:

```bash
bash /path/to/Behind/tools/refresh-web.sh
bash /path/to/Behind/tools/refresh-site-fse.sh
bash /path/to/Behind/tools/refresh-site-rpdothu.sh
bash /path/to/Behind/tools/refresh-site-behinddothu.sh
```

The web Compose script uses `web-tools`, `web-database-migrator`, and `web`; the Helm chart uses the same dedicated `web-tools` image for web startup. Each site script uses its corresponding `site-<name>-tools`, `site-<name>-database-migrator`, and `site-<name>` services. Separate Compose examples are provided for [web](../../../../examples/container-compose), [FSE](../../../../examples/container-compose-site-fse), [RP.hu](../../../../examples/container-compose-site-rpdothu), and [Behind.hu](../../../../examples/container-compose-site-behinddothu). For example:

```bash
cd Behind/examples/container-compose-site-fse
bash ../../tools/refresh-site-fse.sh
```

Site examples keep configuration and data in their own `config` and `data` directories. FSE defaults to port 8081, RP.hu to 8082, and Behind.hu to 8083. Set `BEHIND_PORT` and `BEHIND_FRONTEND_URL` together when changing the port or public URL. Startup generation preserves existing settings; if the frontend URL changes later, update the existing `frontend.json` as well. Run the tools and migrator before starting a site: missing configuration file bind mounts fail instead of creating directories.

The optional arguments are the registry and repository prefix, respectively. The prefix defaults to `<registry>/reverse-project/behind` and must belong to that registry:

```bash
bash /path/to/Behind/tools/refresh-web.sh registry.example.com:5000 registry.example.com:5000/team/behind
```

The scripts export `BEHIND_REPOSITORY` to Compose. Use `${BEHIND_REPOSITORY:-ghcr.io/reverse-project/behind}` in each service's image name for custom prefixes, as in the bundled example. The scripts reject image mismatches before pulling or running containers.

`refresh-all.sh` logs in once and refreshes web, FSE, RP.hu, and Behind.hu sequentially using the same Compose project; all their services must be defined there. Errors stop the run, but completed migrations and refreshed deployments are not rolled back. Back up the database before running migrations and plan for any application downtime.
