# Getting Started

Quick start guide for setting up and developing in the Behind project.

## Prerequisites

Test Explorer and VS Code coverage tasks use the same test-assembly Podman
discovery as `dotnet test`: explicit DOCKER_HOST first, then CONTAINER_HOST or a
local Podman socket when no Docker socket exists. No Docker CLI alias is needed.

The devcontainer forwards DOCKER_HOST, translating the mounted Podman socket to
its container path, and exports the rootless Ryuk setting and mapped-port host
to VS Code runners. Rebuild it after changing DOCKER_HOST. Set
TESTCONTAINERS_HOST_OVERRIDE to a reachable engine-host address if
host.containers.internal cannot reach published ports. Explicit overrides are
preserved. See the [root test instructions](../../../../README.md#build-and-test).

### SDK selection in agent environments

The repository's [global.json](../../../../global.json) requires SDK 11.0.101
or a newer compatible SDK. It selects an installed SDK; it does not download
one. An environment with only 11.0.100 cannot build or run the tests.
Run SDK checks and tests from the repository root or its `Behind` subdirectory
so SDK selection finds this file. Check `command -v dotnet`,
`dotnet --list-sdks`, and `dotnet --version` in the failing environment, not
only on your workstation.

The [Copilot setup workflow](../../../../.github/workflows/copilot-setup-steps.yml)
installs the SDK from `global.json` before GitHub Actions-hosted Copilot coding
and code-review sessions. It must be merged into the default branch before
those sessions use it. It does not configure Copilot cloud sandboxes or
CodeRabbit. The devcontainer pins the SDK image to 11.0.101; rebuild and pull
the image to update an existing container.

For CodeRabbit coding tasks, configure a **Custom** setup in
[Coding environments](https://docs.coderabbit.ai/code/environments),
assign this repository, and rebuild its environment snapshot. For example:

```bash
set -euo pipefail
installer="$(mktemp)"
trap 'rm -f "$installer"' EXIT
curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$installer"
bash "$installer" --version 11.0.101 --install-dir "$HOME/.dotnet"
"$HOME/.dotnet/dotnet" --version
```

In the task's startup instructions, require commands to use
`"$HOME/.dotnet/dotnet"` explicitly, or export `DOTNET_ROOT="$HOME/.dotnet"`
and prepend that directory to `PATH` in every command shell. Setup-script
exports alone must not be assumed to persist into later agent shells.
Update the installer version when `global.json` changes. CodeRabbit's hosted
review environment is separate from its coding environments; if that review
runner lacks the required SDK and exposes no toolchain setup, use a supported
custom environment or report the limitation to CodeRabbit rather than lowering
the repository's SDK requirement. Full integration tests additionally require
the Docker-compatible engine described above.

### Caching

All hosts using Core register `HybridCache` for dependency injection. Existing
queries are not cached automatically. `CachingConfiguration` has only `Provider`
and `Key`, following the database configuration pattern. It is stored under
`Caching` in **caching.json**; `startup create` generates:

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

Set `Caching:Provider` to `RedisCompatible`; `Caching:Key` selects a value from
`ConnectionStrings` (for example `ConnectionStrings:CachingConnection` set to
`valkey:6379`) to add a distributed L2 cache. Never put a connection string inside
`CachingConfiguration`. Memory remains the local L1 cache. With `Memory`, or with
`RedisCompatible` but a missing/blank key or named connection,
HybridCache uses memory only; the latter logs a warning on host startup.
An explicitly configured but unreachable server is not treated as unconfigured:
the Redis client and HybridCache retain their standard failure diagnostics.
Configuration changes require a host restart. Protect connection strings containing
secrets. Settings has a `caching.json` tab with a validated provider selector, an
editable connection key and masked named-connection fields. It uses the existing
`Configuration.Read`/`Configuration.Manage` permissions and read-only protection.
Blank secret inputs preserve stored values; clear `Caching:Key` to use memory only.
Use a distinct Valkey logical database for installations that need separate cache
namespaces.
Cache keys, authorization boundaries and invalidation must be designed explicitly
before caching application data; distributed invalidation does not evict other
hosts' already-cached L1 entries.

The existing raw-database table listing caches **only numeric row counts**. Row
contents, names entered by users, identifiers, search strings, sessions, grants
and authorization results are never cached by this query. Table metadata and
read-only policies are rebuilt from the current EF model; authorization and
`no-store` HTTP headers remain unchanged. Other data queries remain uncached:
free-text content and apparently public profile fields can contain PII.
Commands always execute, including authorization, validation and auditing.

Every aggregate lookup first reads the committed audit-row count from the database.
That append-only revision is part of a SHA-256 database/model-partitioned key, so
committed audited commands (including raw writes, deletes and restores) select a
new key across all hosts, including their L1 caches. This prevents a slow old reader
from repopulating the current generation. Cache misses recheck the revision before
publishing, and explicit/ambient transactions and pending tracked writes bypass
both cache reads and writes. No database work runs in a shared cache factory.
HybridCache's default expiration bounds retention of obsolete generations;
it is not the freshness guarantee. Only fixed-shape aggregates are allowed, not
attacker-controlled search keys. Failures are not cached as successful results.

This policy requires all writers to preserve the existing transactional auditing
contract. Direct unaudited SQL, database restore/replacement or audit-log pruning
requires flushing the installation's cache namespace
before serving requests. Use a private, authenticated/TLS-protected Valkey deployment;
aggregates are operational metadata even though they contain no PII.

Run `dotnet test tests/Behind.Tests/Behind.Tests.csproj --filter "FullyQualifiedName~Caching"`
with the Docker/Podman environment described in the root README. The integration
test starts and disposes Valkey, verifying cross-host L2 reads and invalidation.
Its image is configured in `tests/Behind.Tests/caching.testsettings.json`.

The [caching configuration 1.0.0 specification](../specs/caching-configuration-1.0.0.md)
defines the format. Upgrade from the earlier development-only `Backend:Caching`
shape by moving settings to `caching.json`, moving the inline connection into
`ConnectionStrings`, and replacing it with `Caching:Key`. Remove the obsolete
`Backend:Caching`, `InstanceName` and `QueryExpiration` fields. Missing `caching.json`
is allowed for existing installations and uses memory-only defaults; run
`startup create --skip-existing` to generate it, then restart.

For the Compose example, generate configuration for both fresh installations and
upgrades before starting the web container:

```bash
cd Behind/examples/container-compose
docker compose --profile init run --rm core-tools
docker compose --profile init run --rm web-database-migrator
docker compose up -d web
```

Use `podman compose` instead of `docker compose` when using Podman. The tools
container runs `startup create --skip-existing`, preserving existing configuration
and generating missing files. If a configuration path is already a directory,
move it aside after inspecting its contents, then rerun the tools container. Run
the tools container before the other services: missing configuration file bind
mounts fail instead of creating directories.

### System Requirements

| Requirement | Running containers | Development |
|---|---|---|
| RAM | 500 MB per container | 8 GB minimum, 16 GB recommended |
| CPU | 1 core per container | No fixed minimum specified |
| OS | Linux containers on x64 or ARM64 | Windows 10+, Ubuntu 20.04+, macOS 11+ |
| .NET SDK | Not required; containers are self-contained | 11.0.101 or later, compatible with the repository's `global.json` |
| Git | Not required | 2.25+ |
| Container engine | Docker or Podman with a Compose provider | Docker 20.10+ or Podman for containerized development |

Container resource requirements exclude the host OS, container engine and any
separate database or cache services. Development requirements apply to building
and testing the application, not to running the published containers.

### Development Environment

#### Option 1: Dev Container (Recommended)

Uses predefined development environment:

```bash
# Clone repository
git clone https://github.com/your-org/behind.git
cd behind

# VS Code will prompt to reopen in container
# Or manually: Ctrl+Shift+P > Dev Containers: Reopen in Container
```

**Dev Container Includes**:
- .NET 11 SDK pre-installed
- Node.js and npm
- ESLint
- Git, curl, wget, gpg
- All required tooling

#### Option 2: Local Installation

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

## Project Structure

```
Behind/
├── src/
│   ├── Common/              # Shared libraries
│   │   ├── Behind.Common
│   │   ├── Behind.Common.Database
│   │   └── Behind.Common.WebApi
│   ├── Core/                # Domain & business logic
│   │   ├── Behind.Core.Common
│   │   ├── Behind.Core.Domain
│   │   ├── Behind.Core.Database
│   │   ├── Behind.Core.Database.Migrator
│   │   ├── Behind.Core.WebApi
│   │   └── Behind.Core.Tools
│   └── Web/                 # Web application
└── tests/
    └── Behind.Tests/        # Unit tests
```

## Build and Compilation

### Build Solution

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

### Check Errors

```bash
# Run static analysis
dotnet build Behind.slnx /t:Analyzers

# List all compiler warnings
dotnet build Behind.slnx /p:TreatWarningsAsErrors=false
```

## Running Tests

### Run All Tests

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

Coverage is collected by default via `coverlet.msbuild`, and generated code (EF Core migrations, Roslyn source-generator output under `obj/`, and types with `[GeneratedCode]`/`[CompilerGenerated]`) is automatically excluded. Full-suite runs require at least 90% total branch coverage; filtered runs do not enforce this threshold. See [Behind.Tests.csproj](../../../tests/Behind.Tests/Behind.Tests.csproj) for coverage configuration.

**Note:** If Test Explorer's coverage view shows stale generated files, close and reopen VS Code or run `dotnet clean` to clear the build cache.

### Watch Mode (Continuous Testing)

```bash
dotnet watch --project tests/Behind.Tests/Behind.Tests.csproj test
```

## Database Setup

### Create Database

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

The migrator also applies the migrations of the versioning context (`VersioningContextSqlite`) and runs the VFS legacy migration, so running `Behind.Core.Database.Migrator` is the preferred way to update the database.

### Create Migrations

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

Install the tool once with `dotnet tool install --global dotnet-ef`.

For PostgreSQL run the same commands with `--project src/Core/Behind.Core.Database.Postgres` and the `CoreContextPostgres` / `VersioningContextPostgres` contexts, and add the migration to both provider projects.

### Connection Strings

**Development** (appsettings.Development.json):
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=app.db"
  }
}
```

**Production** (appsettings.json):
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=db.example.com;Port=5432;Database=behind;User=postgres;Password=***"
  }
}
```

## Running the Application

### Option 1: Direct Execution

```bash
cd Behind

# Run the API service
dotnet run \
    --project src/Core/Behind.Core.WebApi/Behind.Core.WebApi.csproj

# Application runs at https://localhost:5001
```

### Option 2: Docker

```bash
# Build Docker image
docker build -t behind:latest .

# Run container
docker run -p 5001:5001 \
    -e ConnectionStrings__DefaultConnection="Data Source=/data/app.db" \
    -v behind-data:/data \
    behind:latest
```

## API Access

### OpenAPI Documentation

```
https://localhost:5001/openapi/v1.json  # OpenAPI specification
https://localhost:5001/scalar/v1         # Scalar UI
https://localhost:5001/swagger/v1        # Swagger UI (if enabled)
```

### Example API Calls

```bash
# Get user (requires auth)
curl -X GET https://localhost:5001/api/users/123 \
    -H "Authorization: Bearer <token>"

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

## Logging and Debugging

### View Logs

```bash
# Real-time log output
dotnet run --project src/Core/Behind.Core.WebApi/Behind.Core.WebApi.csproj

# Structured logging
export ASPNETCORE_ENVIRONMENT=Development
dotnet run
```

### Debug in VS Code

**Launch Configuration** (.vscode/launch.json):
```json
{
    "version": "0.2.0",
    "configurations": [
        {
            "name": ".NET Core Launch (web)",
            "type": "coreclr",
            "request": "launch",
            "program": "${workspaceFolder}/Behind/bin/Debug/net10.0/Behind.Core.WebApi.dll",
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

## Development Workflow

### 1. Create Feature Branch

```bash
git checkout -b feature/user-authentication
```

### 2. Make Changes

```bash
# Edit files following CODING_STANDARDS.md
# Create tests in tests/Behind.Tests/
# Update documentation if needed
```

### 3. Run Tests

```bash
dotnet test tests/Behind.Tests/Behind.Tests.csproj
```

### 4. Build Verification

```bash
dotnet build Behind.slnx
dotnet build Behind.slnx -c Release
```

### 5. Commit and Push

```bash
git add .
git commit -m "feat: add user authentication"
git push origin feature/user-authentication
```

### 6. Create Pull Request

- Reference relevant issues
- Describe changes and rationale
- Ensure CI/CD passes
- Request review from team

## Code Quality

### Static Analysis

```bash
# Run code analyzers (built-in)
dotnet build Behind.slnx /t:Analyzers

# Format code
dotnet format Behind.slnx

# Check formatting only
dotnet format Behind.slnx --verify-no-changes
```

### Test Coverage

```bash
dotnet test tests/Behind.Tests/Behind.Tests.csproj
```

Coverage is collected automatically via `coverlet.msbuild`. Generated code (EF Core migrations, compiler/source-generated files) is excluded via MSBuild properties in [Behind.Tests.csproj](../../../tests/Behind.Tests/Behind.Tests.csproj). If Test Explorer shows stale coverage data, run `dotnet clean` and reopen VS Code.

### Code Review Checklist

- [ ] Follows CODING_STANDARDS.md
- [ ] No comments (code is self-documenting)
- [ ] Uses extension members (`extension(Type)`, C# 14+ syntax)
- [ ] Immutable records/objects
- [ ] Async/await for I/O
- [ ] Functional patterns (Option, Try, Validation)
- [ ] Tests for public methods
- [ ] No code duplication
- [ ] Single responsibility
- [ ] SOLID principles applied

## Common Tasks

### Add New Endpoint

1. **Create DTO** (in Behind.Core.WebApi):
```csharp
public record CreateUserDto(string Email, string DisplayName);
```

2. **Create Domain Entity** (in Behind.Core.Domain):
```csharp
public sealed record HumanUser : User { }
```

3. **Create Repository** (in Behind.Core.Database):
```csharp
public class UserRepository : IRepository<User> { }
```

4. **Create Validator** (in Behind.Core.Database):
```csharp
public static class UserValidation
{
    public static Validation<HumanUser> ValidateNew(...) { }
}
```

5. **Create Controller Action** (in Behind.Core.WebApi):
```csharp
[HttpPost]
public async Task<IActionResult> CreateAsync(CreateUserDto dto) { }
```

6. **Add Tests**:
```csharp
public class UserControllerTests { }
```

### Add Database Migration

```bash
cd Behind

dotnet ef migrations add "AddUserTable" \
    --project src/Core/Behind.Core.Database.Sqlite \
    --startup-project src/Core/Behind.Core.Database.Migrator \
    --context CoreContextSqlite \
    --output-dir Migrations
```

Run `Behind.Core.Database.Migrator` to apply it.

### Add Service Dependency

**Register in Startup**:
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

**Inject in Consumer**:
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

## Troubleshooting

### Build Fails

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

### Tests Fail

```bash
# Run with verbose output
dotnet test tests/Behind.Tests/Behind.Tests.csproj --verbosity normal

# Run single test
dotnet test tests/Behind.Tests/Behind.Tests.csproj \
    --filter "TestClassName.TestMethodName"

# Check test database
# SQLite in-memory used for tests
```

### Database Issues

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

### Port Already in Use

```bash
# Specify different port
ASPNETCORE_URLS="https://localhost:5002" dotnet run

# Or in launchSettings.json
{
  "applicationUrl": "https://localhost:5002"
}
```

## Performance Tips

### Optimize Build Times
```bash
# Use incremental builds
dotnet build --incremental

# Parallel build
dotnet build -m -j 4

# Skip unnecessary projects
dotnet build src/Core/Behind.Core.WebApi
```

### Optimize Test Execution
```bash
# Run tests in parallel
dotnet test --parallel

# Filter to specific category
dotnet test --filter "Category=UnitTest"

# Run only tests in specific file
dotnet test tests/Behind.Tests/UserRepositoryTests.cs
```

## Environment Variables

**Development**:
```bash
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS="https://localhost:5001"
```

**Production**:
```bash
export ASPNETCORE_ENVIRONMENT=Production
export ASPNETCORE_URLS="https://0.0.0.0:80"
export ConnectionStrings__DefaultConnection="Host=db;Database=behind"
```

## CI/CD Integration

### GitHub Actions Example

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

## Documentation

- [PROJECT_OVERVIEW.md](./PROJECT_OVERVIEW.md) - Architecture and stack
- [CODING_STANDARDS.md](./CODING_STANDARDS.md) - Mandatory standards
- [DESIGN_PATTERNS.md](./DESIGN_PATTERNS.md) - Architectural patterns
- [FUNCTIONAL_PROGRAMMING.md](./FUNCTIONAL_PROGRAMMING.md) - Monad patterns
- [DATABASE_ARCHITECTURE.md](./DATABASE_ARCHITECTURE.md) - Data layer
- [WEBAPI_CONVENTIONS.md](./WEBAPI_CONVENTIONS.md) - API design
- [DOMAIN_MODEL.md](./DOMAIN_MODEL.md) - Entity design
- [LIMITATIONS_AND_ISSUES.md](./LIMITATIONS_AND_ISSUES.md) - Known issues

## Getting Help

1. **Check Documentation** - Start with relevant guide above
2. **Search Issues** - Look for similar problems
3. **Ask Questions** - Open discussion issue
4. **Debug Locally** - Use VS Code debugger
5. **Check Logs** - Review detailed error messages

## Quick Reference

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

**Next Steps**:
1. Read CODING_STANDARDS.md for project conventions
2. Review FUNCTIONAL_PROGRAMMING.md to understand monads
3. Explore codebase structure
4. Create feature branch for first contribution
5. Submit pull request following guidelines

Happy coding! 🚀
