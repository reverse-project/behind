# Első lépések

Gyorsindítási útmutató a Behind projekt beállításához és az azon végzett fejlesztéshez.

## Előfeltételek

A Test Explorer és a VS Code lefedettségi feladatai ugyanazt a tesztassembly-szintű
Podman-felderítést használják, mint a `dotnet test`: először a kifejezett DOCKER_HOST,
majd a CONTAINER_HOST vagy helyi Podman socket érvényesül, ha nincs Docker socket.
Docker CLI-alias nem szükséges. A devcontainer átadja a DOCKER_HOST értékét,
a csatolt Podman socket címét a konténerbeli útvonalra cseréli, és minden VS Code-
futtatónak átadja a rootless Ryuk-beállítást és a portok gazdagépét. A DOCKER_HOST
módosítása után építse újra a devcontainert. Ha a host.containers.internal nem éri el
a közzétett portokat, a TESTCONTAINERS_HOST_OVERRIDE értéke elérhető motorgazdacím
legyen. A kifejezett felülírások megmaradnak. Lásd a
[gyökér tesztútmutatót](../../../../README.md#build-and-test).

### SDK-választás az ügynökkörnyezetekben

A tároló [global.json](../../../../global.json) fájlja a 11.0.101 SDK-t vagy
újabb kompatibilis SDK-t igényel. A telepített SDK-k közül választ, nem tölt
le újat. Kizárólag 11.0.100 SDK-val a projekt nem fordítható és nem tesztelhető.
Az SDK-ellenőrzéseket és teszteket a tároló gyökeréből vagy annak `Behind`
alkönyvtárából futtassa, hogy a választás megtalálja ezt a fájlt. A hibás
környezetben ellenőrizze a `command -v dotnet`, `dotnet --list-sdks` és
`dotnet --version` eredményét, ne csak a saját munkaállomásán.

A [Copilot beállítási workflow](../../../../.github/workflows/copilot-setup-steps.yml)
a `global.json` alapján telepíti az SDK-t a GitHub Actions-alapú Copilot
kódolási és kódellenőrzési munkamenetek előtt. Az ilyen munkamenetek csak az
alapértelmezett ágba történő beolvasztás után használják. Nem állítja be a
Copilot felhőbeli sandboxait vagy a CodeRabbitet. A devcontainer a 11.0.101
SDK-képet rögzíti; meglévő konténer frissítéséhez húzza le a képet és építse
újra a konténert.

CodeRabbit kódolási feladatokhoz a
[Coding environments](https://docs.coderabbit.ai/code/environments) felületen
állítson be **Custom** környezet-előkészítést, rendelje hozzá a tárolót, és
építse újra a környezet pillanatképét. Például:

```bash
set -euo pipefail
installer="$(mktemp)"
trap 'rm -f "$installer"' EXIT
curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$installer"
bash "$installer" --version 11.0.101 --install-dir "$HOME/.dotnet"
"$HOME/.dotnet/dotnet" --version
```

A feladat indítási utasításaiban írja elő a `"$HOME/.dotnet/dotnet"` közvetlen
használatát, vagy minden parancshéjban exportálja a
`DOTNET_ROOT="$HOME/.dotnet"` értéket, és tegye ezt a könyvtárat a `PATH` elejére.
Nem feltételezhető, hogy az előkészítő script exportjai a későbbi ügynökhéjakban
is megmaradnak. A `global.json` módosításakor frissítse a telepítő verzióját is.
A CodeRabbit szolgáltatói kódellenőrző környezete különbözik a kódolási
környezetektől; ha az ellenőrző futtató nem tartalmazza a szükséges SDK-t és
nem kínál eszközlánc-beállítást, használjon támogatott egyéni környezetet vagy
jelezze a korlátozást a CodeRabbitnek, ne csökkentse a tároló SDK-követelményét.
A teljes integrációs tesztkészlethez a fent leírt Docker-kompatibilis motor
is szükséges.

### Gyorsítótárazás

A Core modult használó gazdaalkalmazások regisztrálják a `HybridCache`
szolgáltatást; a meglévő lekérdezések nem kerülnek automatikusan a gyorsítótárba.
A `CachingConfiguration` kizárólag `Provider` és `Key` mezőt tartalmaz az
adatbázis-konfiguráció mintájára. Helye a `caching.json` `Caching` szakasza.
A `startup create` alapértékei:

```json
{
  "Caching": {
    "Provider": "Memory",
    "Key": "CachingConnection"
  },
  "ConnectionStrings": {
    "CachingConnection": ""
  }
}
```

A `RedisCompatible` szolgáltató és a `Caching:Key` által kiválasztott
`ConnectionStrings` bejegyzés (például `valkey:6379`) elosztott L2 gyorsítótárat
kapcsol be. A kapcsolati karakterlánc soha nem része a `CachingConfiguration`
rekordnak. A memória helyi L1 gyorsítótár. `Memory`, illetve hiányzó vagy üres
kulcs vagy kapcsolati karakterlánc esetén csak memóriát használ; az utóbbi esetben a gazda
induláskor figyelmeztetést naplóz. A megadott, de elérhetetlen kiszolgáló nem
számít hiányzó konfigurációnak: a Redis-kliens és a HybridCache szokásos
hibadiagnosztikája érvényesül. A módosítások újraindítást igényelnek.
A titkokat tartalmazó kapcsolati karakterláncot védeni kell. A Beállítások
`caching.json` lapján ellenőrzött szolgáltatóválasztó, szerkeszthető kapcsolati kulcs
és maszkolt kapcsolati mezők jelennek meg. A `Configuration.Read` és
`Configuration.Manage` jogosultságok, valamint az írásvédelem érvényesek.
Az üres titkos mező megtartja a tárolt értéket; a `Caching:Key` törlése csak
memóriát használ. Elkülönített telepítésekhez külön Valkey logikai adatbázist
használjon. Alkalmazásadatok tárolása előtt
tervezze meg a kulcsokat, a jogosultsági határokat és az érvénytelenítést.
Az elosztott törlés más gazdák meglévő L1-bejegyzéseit nem távolítja el.

A nyersadatbázis-táblák listázása kizárólag számszerű sorszámokat tárol a
gyorsítótárban. Soradatok, felhasználói szövegek, azonosítók, keresések,
munkamenetek és jogosultsági eredmények nem kerülnek bele. A metaadatokat és az
írásvédelmi szabályokat az aktuális EF-modell adja; a jogosultságellenőrzés és a
`no-store` HTTP-fejléc változatlan. Más adatlekérdezések nem gyorsítótárazottak,
mert a nyilvános tartalom is tartalmazhat személyes adatot. A parancsok mindig
végrehajtják az ellenőrzést, a módosítást és a naplózást.

Minden olvasás először lekéri a véglegesített auditbejegyzések számát. Ez a csak
bővülő revízió része az adatbázis/modell szerint SHA-256-tal elkülönített kulcsnak.
A naplózott módosítások, nyers írások, törlések és visszaállítások új kulcsot
választanak minden gazda L1/L2 gyorsítótárában; egy régi olvasó nem írhatja felül az
új generációt. Feltöltés előtt újraellenőrizzük a revíziót. Explicit és környezeti
tranzakciók, valamint függő módosítások esetén nincs gyorsítótár-olvasás vagy -írás.
Megosztott gyorsítótár-factory nem futtat adatbázisműveletet. A HybridCache
alapértelmezett lejárata a régi generációk élettartamát korlátozza, nem a frissességet
biztosítja. Csak rögzített alakú összesítések tárolhatók, támadó által megadott
keresőkulcsok és hibás eredmények nem.

Minden írónak meg kell őriznie a tranzakciós auditálást. Naplózatlan SQL,
adatbázis-visszaállítás vagy auditnapló-tisztítás után a kérések kiszolgálása előtt
törölni kell a telepítés gyorsítótárát.
A Valkey legyen privát, hitelesített és TLS-sel védett; az összesítések személyes
adat nélkül is üzemeltetési metaadatok.

A tesztek parancsa:
`dotnet test tests/Behind.Tests/Behind.Tests.csproj --filter "FullyQualifiedName~Caching"`.
A Docker/Podman környezet beállítása a gyökér README-ben található.
Az integrációs teszt ideiglenes Valkey-konténerrel ellenőrzi a gazdák közötti
L2-olvasást és törlést, majd eltávolítja a konténert. A képfájl beállítása:
`tests/Behind.Tests/caching.testsettings.json`.

A formátumot a [gyorsítótár-konfiguráció 1.0.0 specifikációja](../specs/caching-configuration-1.0.0.md)
írja le. A korábbi fejlesztői `Backend:Caching` alakról áttérve helyezze át a
beállításokat a `caching.json` fájlba, a kapcsolatot a `ConnectionStrings` alá,
és válassza ki a `Caching:Key` mezővel. Törölje a régi `Backend:Caching`,
`InstanceName` és `QueryExpiration` mezőket. Hiányzó `caching.json` esetén
memóriaalapú működés marad; a `startup create --skip-existing` létrehozza az új
fájlt, majd újraindítás szükséges.

A Compose példánál új telepítés és frissítés esetén is hozza létre a konfigurációt
a webes konténer indítása előtt:

```bash
cd Behind/examples/container-compose
docker compose --profile init run --rm core-tools
docker compose --profile init run --rm web-database-migrator
docker compose up -d web
```

Podman használatakor a `docker compose` helyett a `podman compose` parancsot
használja. A tools konténer a `startup create --skip-existing` parancsot futtatja,
megőrzi a meglévő konfigurációt és létrehozza a hiányzó fájlokat. Ha valamelyik
konfigurációs útvonal már könyvtár, tartalmának ellenőrzése után helyezze át,
majd futtassa újra a tools konténert. A többi szolgáltatás előtt futtassa a tools
konténert: hiányzó konfigurációs fájloknál a bind csatolás hibával leáll, nem
hoz létre könyvtárat.

### Rendszerkövetelmények

| Követelmény | Konténerek futtatása | Fejlesztés |
|---|---|---|
| RAM | Konténerenként 500 MB | Legalább 8 GB, 16 GB ajánlott |
| CPU | Konténerenként 1 mag | Nincs megadott rögzített minimum |
| Operációs rendszer | Linux-konténerek x64 vagy ARM64 architektúrán | Windows 10+, Ubuntu 20.04+, macOS 11+ |
| .NET SDK | Nem szükséges; a konténerek önálló futtatókörnyezetet tartalmaznak | 11.0.101 vagy újabb, a repository `global.json` fájljával kompatibilis verzió |
| Git | Nem szükséges | 2.25+ |
| Konténermotor | Docker vagy Podman Compose szolgáltatóval | Docker 20.10+ vagy Podman konténerizált fejlesztéshez |

A konténerek erőforrásigénye nem tartalmazza a gazdagép operációs rendszerét,
a konténermotort és a külön adatbázis- vagy gyorsítótár-szolgáltatásokat.
A fejlesztési követelmények az alkalmazás építésére és tesztelésére vonatkoznak,
nem a közzétett konténerek futtatására.

### Fejlesztői környezet

#### 1. lehetőség: Dev container (ajánlott)

Előre meghatározott fejlesztői környezetet használ:

```bash
# Clone repository
git clone https://github.com/your-org/behind.git
cd behind

# VS Code will prompt to reopen in container
# Or manually: Ctrl+Shift+P > Dev Containers: Reopen in Container
```

**A dev container tartalma**:
- Előre telepített .NET 11 SDK
- Node.js és npm
- ESLint
- Git, curl, wget, gpg
- Minden szükséges eszköz

#### 2. lehetőség: Helyi telepítés

```bash
# Install .NET 11 SDK
# https://dotnet.microsoft.com/download/dotnet/11.0

# Verify installation
dotnet --version  # Should show 11.0.x

# Restore dependencies
cd Behind
dotnet restore

# Verify build
dotnet build Behind.slnx
```

## Projektstruktúra

```
Behind/
├── src/
│   ├── Common/              # Megosztott könyvtárak
│   │   ├── Behind.Common
│   │   ├── Behind.Common.Database
│   │   └── Behind.Common.WebApi
│   ├── Core/                # Domain és üzleti logika
│   │   ├── Behind.Core.Common
│   │   ├── Behind.Core.Domain
│   │   ├── Behind.Core.Database
│   │   ├── Behind.Core.Database.Migrator
│   │   ├── Behind.Core.WebApi
│   │   └── Behind.Core.Tools
│   └── Web/                 # Webalkalmazás
└── tests/
    └── Behind.Tests/        # Egységtesztek
```

## Fordítás és építés

### A megoldás fordítása

```bash
cd Behind

# Restore packages and build
dotnet build Behind.slnx

# Build specific project
dotnet build src/Core/Behind.Core.WebApi/Behind.Core.WebApi.csproj

# Release build (optimized)
dotnet build Behind.slnx -c Release

# Verbose output
dotnet build Behind.slnx --verbosity detailed
```

### Hibák ellenőrzése

```bash
# Run static analysis
dotnet build Behind.slnx /t:Analyzers

# List all compiler warnings
dotnet build Behind.slnx /p:TreatWarningsAsErrors=false
```

## Tesztek futtatása

### Az összes teszt futtatása

```bash
cd Behind

# Execute all tests
dotnet test tests/Behind.Tests/Behind.Tests.csproj

# Verbose output
dotnet test tests/Behind.Tests/Behind.Tests.csproj --verbosity normal

# Run single test class
dotnet test tests/Behind.Tests/Behind.Tests.csproj \
    --filter "FullyQualifiedName~UserRepositoryTests"

# Run with coverage
dotnet test tests/Behind.Tests/Behind.Tests.csproj
```

A lefedettséget alapértelmezés szerint a `coverlet.msbuild` gyűjti, a generált kódot (EF Core migrációk, az `obj/` alatti Roslyn source generator kimenet, valamint a `[GeneratedCode]`/`[CompilerGenerated]` attribútumú típusok) pedig automatikusan kizárja. A teljes tesztkészlet futtatása legalább 90% összesített áglefedettséget követel meg; a szűrt futtatásokra ez a küszöb nem vonatkozik. A lefedettség beállításait lásd a [Behind.Tests.csproj](../../../tests/Behind.Tests/Behind.Tests.csproj) fájlban.

**Megjegyzés:** Ha a Test Explorer lefedettségi nézete elavult generált fájlokat mutat, zárja be és nyissa meg újra a VS Code-ot, vagy futtassa a `dotnet clean` parancsot a build gyorsítótár törléséhez.

### Figyelő mód (folyamatos tesztelés)

```bash
dotnet watch --project tests/Behind.Tests/Behind.Tests.csproj test
```

## Adatbázis beállítása

### Adatbázis létrehozása

```bash
cd Behind

# Using SQLite (development)
# Database automatically created on first run

# Using PostgreSQL: set "Provider": "Postgres" and an Npgsql connection string in database.json,
# then run Behind.Core.Database.Migrator to create the schema

# If needed, manually initialize
dotnet ef database update \
    --project src/Core/Behind.Core.Database.Sqlite \
    --startup-project src/Core/Behind.Core.Database.Migrator \
    --context CoreContextSqlite
```

A migrátor a verziózási kontextus (`VersioningContextSqlite`) migrációit is alkalmazza, és lefuttatja a VFS régi adatokat átalakító migrációját, ezért az adatbázis frissítésének előnyben részesített módja a `Behind.Core.Database.Migrator` futtatása.

### Migrációk létrehozása

```bash
cd Behind

# Create new migration (core context)
dotnet ef migrations add "AddUserTable" \
    --project src/Core/Behind.Core.Database.Sqlite \
    --startup-project src/Core/Behind.Core.Database.Migrator \
    --context CoreContextSqlite \
    --output-dir Migrations

# Create new migration (versioning context)
dotnet ef migrations add "AddSomething" \
    --project src/Core/Behind.Core.Database.Sqlite \
    --startup-project src/Core/Behind.Core.Database.Migrator \
    --context VersioningContextSqlite \
    --output-dir Migrations/Versioning

# Remove last migration (before applied)
dotnet ef migrations remove \
    --project src/Core/Behind.Core.Database.Sqlite \
    --startup-project src/Core/Behind.Core.Database.Migrator \
    --context CoreContextSqlite
```

Az eszközt egyszer telepítse a `dotnet tool install --global dotnet-ef` paranccsal.

PostgreSQL esetén ugyanezeket a parancsokat futtassa a `--project src/Core/Behind.Core.Database.Postgres` kapcsolóval és a `CoreContextPostgres` / `VersioningContextPostgres` kontextusokkal, a migrációt pedig mindkét szolgáltatói projekthez adja hozzá.

### Kapcsolati karakterláncok

**Fejlesztés** (appsettings.Development.json):
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=app.db"
  }
}
```

**Éles környezet** (appsettings.json):
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=db.example.com;Port=5432;Database=behind;User=postgres;******"
  }
}
```

## Az alkalmazás futtatása

### 1. lehetőség: Közvetlen futtatás

```bash
cd Behind

# Run the API service
dotnet run \
    --project src/Core/Behind.Core.WebApi/Behind.Core.WebApi.csproj

# Application runs at https://localhost:5001
```

### 2. lehetőség: Docker

```bash
# Build Docker image
docker build -t behind:latest .

# Run container
docker run -p 5001:5001 \
    -e ConnectionStrings__DefaultConnection="Data Source=/data/app.db" \
    -v behind-data:/data \
    behind:latest
```

## API-hozzáférés

### OpenAPI dokumentáció

```
https://localhost:5001/openapi/v1.json  # OpenAPI specification
https://localhost:5001/scalar/v1         # Scalar UI
https://localhost:5001/swagger/v1        # Swagger UI (if enabled)
```

### Példa API-hívások

```bash
# Get user (requires auth)
curl -X GET https://localhost:5001/api/users/123 \
    -H "Authorization: ******"

# Create user (public)
curl -X POST https://localhost:5001/api/users \
    -H "Content-Type: application/json" \
    -d '{
      "email": "user@example.com",
      "displayName": "John Doe",
      "password": "Secure@Pass123"
    }'

# Health check
curl https://localhost:5001/health
```

## Naplózás és hibakeresés

### Naplók megtekintése

```bash
# Real-time log output
dotnet run --project src/Core/Behind.Core.WebApi/Behind.Core.WebApi.csproj

# Structured logging
export ASPNETCORE_ENVIRONMENT=Development
dotnet run
```

### Hibakeresés a VS Code-ban

**Indítási konfiguráció** (.vscode/launch.json):
```json
{
    "version": "0.2.0",
    "configurations": [
        {
            "name": ".NET Core Launch (web)",
            "type": "coreclr",
            "request": "launch",
            "program": "${workspaceFolder}/Behind/bin/Debug/net11.0/Behind.Core.WebApi.dll",
            "args": [],
            "cwd": "${workspaceFolder}/Behind",
            "stopAtEntry": false,
            "serverReadyAction": {
                "pattern": "\\bNow listening on:\\s+(https?://\\S+)",
                "uriFormat": "{0}",
                "action": "openExternally"
            }
        }
    ]
}
```

## Fejlesztési munkafolyamat

### 1. Feature ág létrehozása

```bash
git checkout -b feature/user-authentication
```

### 2. Módosítások elvégzése

```bash
# Edit files following CODING_STANDARDS.md
# Create tests in tests/Behind.Tests/
# Update documentation if needed
```

### 3. Tesztek futtatása

```bash
dotnet test tests/Behind.Tests/Behind.Tests.csproj
```

### 4. Build ellenőrzése

```bash
dotnet build Behind.slnx
dotnet build Behind.slnx -c Release
```

### 5. Commit és push

```bash
git add .
git commit -m "feat: add user authentication"
git push origin feature/user-authentication
```

### 6. Pull request létrehozása

- Hivatkozzon a kapcsolódó hibajegyekre
- Írja le a változtatásokat és azok indokát
- Győződjön meg arról, hogy a CI/CD sikeresen lefut
- Kérjen átnézést a csapattól

## Kódminőség

### Statikus elemzés

```bash
# Run code analyzers (built-in)
dotnet build Behind.slnx /t:Analyzers

# Format code
dotnet format Behind.slnx

# Check formatting only
dotnet format Behind.slnx --verify-no-changes
```

### Tesztlefedettség

```bash
dotnet test tests/Behind.Tests/Behind.Tests.csproj
```

A lefedettséget a `coverlet.msbuild` automatikusan gyűjti. A generált kódot (EF Core migrációk, fordító által vagy source generatorral generált fájlok) a [Behind.Tests.csproj](../../../tests/Behind.Tests/Behind.Tests.csproj) fájlban található MSBuild-tulajdonságok zárják ki. Ha a Test Explorer elavult lefedettségi adatokat mutat, futtassa a `dotnet clean` parancsot, és nyissa meg újra a VS Code-ot.

### Kódellenőrzési (code review) ellenőrzőlista

- [ ] Megfelel a CODING_STANDARDS.md fájlnak
- [ ] Nincsenek megjegyzések (a kód önmagát dokumentálja)
- [ ] Bővítő tagokat használ (`extension(Type)`, C# 14+ szintaxis)
- [ ] Megváltoztathatatlan rekordok/objektumok
- [ ] Async/await az I/O-hoz
- [ ] Funkcionális minták (Option, Try, Validation)
- [ ] Tesztek a nyilvános metódusokhoz
- [ ] Nincs kódduplikáció
- [ ] Egyetlen felelősség
- [ ] SOLID elvek alkalmazása

## Gyakori feladatok

### Új végpont hozzáadása

1. **DTO létrehozása** (a Behind.Core.WebApi-ban):
```csharp
public record CreateUserDto(string Email, string DisplayName);
```

2. **Domain entitás létrehozása** (a Behind.Core.Domain-ben):
```csharp
public sealed record HumanUser : User { }
```

3. **Repository létrehozása** (a Behind.Core.Database-ben):
```csharp
public class UserRepository : IRepository<User> { }
```

4. **Validátor létrehozása** (a Behind.Core.Database-ben):
```csharp
public static class UserValidation
{
    public static Validation<HumanUser> ValidateNew(...) { }
}
```

5. **Vezérlőművelet létrehozása** (a Behind.Core.WebApi-ban):
```csharp
[HttpPost]
public async Task<IActionResult> CreateAsync(CreateUserDto dto) { }
```

6. **Tesztek hozzáadása**:
```csharp
public class UserControllerTests { }
```

### Adatbázis-migráció hozzáadása

```bash
cd Behind

dotnet ef migrations add "AddUserTable" \
    --project src/Core/Behind.Core.Database.Sqlite \
    --startup-project src/Core/Behind.Core.Database.Migrator \
    --context CoreContextSqlite \
    --output-dir Migrations
```

A migráció alkalmazásához futtassa a `Behind.Core.Database.Migrator` programot.

### Szolgáltatásfüggőség hozzáadása

**Regisztráció a Startupban**:
```csharp
extension(IServiceCollection)
{
    public IServiceCollection AddMyService(this IServiceCollection services)
    {
        services.AddScoped<IMyService, MyService>();
        return services;
    }
}
```

**Injektálás a felhasználó osztályban**:
```csharp
public class MyController
{
    private readonly IMyService service;
    
    public MyController(IMyService service)
    {
        this.service = service;
    }
}
```

## Hibaelhárítás

### A fordítás sikertelen

```bash
# Clean build
dotnet clean Behind.slnx
dotnet restore Behind.slnx
dotnet build Behind.slnx

# Check SDK version
dotnet --version

# Verify no corrupted packages
rm -r ~/.nuget/packages
dotnet restore
```

### A tesztek sikertelenek

```bash
# Run with verbose output
dotnet test tests/Behind.Tests/Behind.Tests.csproj --verbosity normal

# Run single test
dotnet test tests/Behind.Tests/Behind.Tests.csproj \
    --filter "TestClassName.TestMethodName"

# Check test database
# SQLite in-memory used for tests
```

### Adatbázis-problémák

```bash
# View current migrations
dotnet ef migrations list \
    --project src/Core/Behind.Core.Database.Sqlite \
    --startup-project src/Core/Behind.Core.Database.Migrator \
    --context CoreContextSqlite

# Revert to previous migration
dotnet ef database update "LastGoodMigration" \
    --project src/Core/Behind.Core.Database.Sqlite \
    --startup-project src/Core/Behind.Core.Database.Migrator \
    --context CoreContextSqlite

# Start from scratch: delete the SQLite file (see database.json) and run the migrator
dotnet run --project src/Core/Behind.Core.Database.Migrator
```

### A port már használatban van

```bash
# Specify different port
ASPNETCORE_URLS="https://localhost:5002" dotnet run

# Or in launchSettings.json
{
  "applicationUrl": "https://localhost:5002"
}
```

## Teljesítménytippek

### A buildidők optimalizálása
```bash
# Use incremental builds
dotnet build --incremental

# Parallel build
dotnet build -m -j 4

# Skip unnecessary projects
dotnet build src/Core/Behind.Core.WebApi
```

### A tesztvégrehajtás optimalizálása
```bash
# Run tests in parallel
dotnet test --parallel

# Filter to specific category
dotnet test --filter "Category=UnitTest"

# Run only tests in specific file
dotnet test tests/Behind.Tests/UserRepositoryTests.cs
```

## Környezeti változók

**Fejlesztés**:
```bash
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS="https://localhost:5001"
```

**Éles környezet**:
```bash
export ASPNETCORE_ENVIRONMENT=Production
export ASPNETCORE_URLS="https://0.0.0.0:80"
export ConnectionStrings__DefaultConnection="Host=db;Database=behind"
```

## CI/CD integráció

### GitHub Actions példa

```yaml
name: Build and Test

on: [push, pull_request]

jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v6
      - uses: actions/setup-dotnet@v6
        with:
          global-json-file: global.json
      - run: dotnet restore Behind/Behind.slnx
      - run: dotnet build Behind/Behind.slnx --no-restore
      - run: dotnet test Behind/tests/Behind.Tests/Behind.Tests.csproj --no-build
```

## Dokumentáció

- [PROJECT_OVERVIEW.md](./PROJECT_OVERVIEW.md) - Architektúra és stack
- [CODING_STANDARDS.md](./CODING_STANDARDS.md) - Kötelező szabványok
- [DESIGN_PATTERNS.md](./DESIGN_PATTERNS.md) - Architekturális minták
- [FUNCTIONAL_PROGRAMMING.md](./FUNCTIONAL_PROGRAMMING.md) - Monádminták
- [DATABASE_ARCHITECTURE.md](./DATABASE_ARCHITECTURE.md) - Adatréteg
- [WEBAPI_CONVENTIONS.md](./WEBAPI_CONVENTIONS.md) - API-tervezés
- [DOMAIN_MODEL.md](./DOMAIN_MODEL.md) - Entitástervezés
- [LIMITATIONS_AND_ISSUES.md](./LIMITATIONS_AND_ISSUES.md) - Ismert hibák

## Segítségkérés

1. **Nézze meg a dokumentációt** - Kezdje a fenti megfelelő útmutatóval
2. **Keressen a hibajegyek között** - Keressen hasonló problémákat
3. **Tegyen fel kérdéseket** - Nyisson vitaindító hibajegyet
4. **Hibakeresés helyben** - Használja a VS Code hibakeresőjét
5. **Ellenőrizze a naplókat** - Tekintse át a részletes hibaüzeneteket

## Gyors referencia

```bash
# Build and Test
dotnet build Behind.slnx
dotnet test tests/Behind.Tests/Behind.Tests.csproj

# Run Application
dotnet run --project src/Core/Behind.Core.WebApi/Behind.Core.WebApi.csproj

# Database
dotnet ef migrations add "MigrationName" --project src/Core/Behind.Core.Database.Sqlite --startup-project src/Core/Behind.Core.Database.Migrator --context CoreContextSqlite --output-dir Migrations
dotnet run --project src/Core/Behind.Core.Database.Migrator

# Format Code
dotnet format Behind.slnx

# View API Docs
# Open https://localhost:5001/scalar/v1
```

---

**Következő lépések**:
1. Olvassa el a CODING_STANDARDS.md fájlt a projekt konvenciók megismeréséhez
2. Tekintse át a FUNCTIONAL_PROGRAMMING.md fájlt a monádok megértéséhez
3. Ismerje meg a kódbázis szerkezetét
4. Hozzon létre feature ágat az első hozzájárulásához
5. Nyújtson be pull requestet az irányelvek szerint

Jó kódolást! 🚀
