# Docker Compose telepítés

A Compose-példák alapértelmezés szerint a Behind-képek `latest` címkéjét
használják. Állítsa be a `BEHIND_VERSION` változót, ha más közzétett
képverziót szeretne használni a példa tools, adatbázis-migrátor és alkalmazás
szolgáltatásaihoz.

Például az `1.0.5` verzió webes példával való futtatásához először lépjen a
`Behind/examples/container-compose` könyvtárba:

```bash
BEHIND_VERSION=1.0.5 docker compose pull
BEHIND_VERSION=1.0.5 docker compose --profile init run --rm core-tools
BEHIND_VERSION=1.0.5 docker compose --profile init run --rm web-database-migrator
BEHIND_VERSION=1.0.5 docker compose up -d web
```

A webhelypéldák saját webhelyükhöz tartozó tools, adatbázis-migrátor és
alkalmazás szolgáltatásneveket használnak; az egyenértékű parancsokban ezeket
használja. Podman esetén a `docker compose` helyett a `podman compose`
parancsot használja.

Ha nem szeretné minden parancs előtt megadni a verziót, hozzon létre egy
`.env` fájlt a Compose-példa könyvtárában:

```dotenv
BEHIND_VERSION=1.0.5
```

Az értéket módosítsa a képekhez közzétett bármely verziócímkére. Ha a változó
nincs beállítva vagy üres, a Compose a `latest` címkét használja. A beállítás
csak a Behind-képekre vonatkozik; a példában szereplő más képek, például a
PostgreSQL, megtartják saját rögzített címkéjüket.
