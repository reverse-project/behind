# Docker Compose Deployment

The Compose examples use the `latest` tag for Behind images by default. Set
`BEHIND_VERSION` to use another published image version across the example's
tools, database migrator, and application services.

For example, to run version `1.0.5` with the web example, first change to
`Behind/examples/container-compose`:

```bash
BEHIND_VERSION=1.0.5 docker compose pull
BEHIND_VERSION=1.0.5 docker compose --profile init run --rm core-tools
BEHIND_VERSION=1.0.5 docker compose --profile init run --rm web-database-migrator
BEHIND_VERSION=1.0.5 docker compose up -d web
```

Site examples provide site-specific tools, database migrator, and application
service names; use those service names in the equivalent commands. Use
`podman compose` instead of `docker compose` with Podman.

To keep using a version without prefixing each command, create a `.env` file in
the Compose example directory:

```dotenv
BEHIND_VERSION=1.0.5
```

Change the value to any version tag published for the images. If it is unset
or empty, Compose uses `latest`. This setting applies to Behind images only;
other images in an example, such as PostgreSQL, keep their own pinned tags.
