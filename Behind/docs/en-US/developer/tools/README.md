# Behind Core Tools

Behind Core Tools is a command-line application for generating startup and data protection configuration, managing TOTP secrets, and rendering release notes. The project is in [`src/Core/Behind.Core.Tools`](../../../../src/Core/Behind.Core.Tools). The bundled host CLI is [`src/Web/Behind.Web.Tools`](../../../../src/Web/Behind.Web.Tools); its container image is published by `tools/publish-core-tools-container.sh`.

## Run from the repository

The tool targets .NET 11. From the repository root, run a command with `dotnet run`:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- --help
```

The `--` separates `dotnet run` options from arguments passed to `behind-core`. If no command is provided, the tool displays help.

## Commands

### Startup configuration

Generate startup configuration files, a data protection certificate, and keys from the bundled host:

```bash
dotnet run --project Behind/src/Web/Behind.Web.Tools -- startup create
```

For a site installation, use its own tools host so the generated module switches and configuration match the site:

```bash
dotnet run --project Behind/src/Sites/Behind.Sites.FSE.Tools -- startup create
dotnet run --project Behind/src/Sites/Behind.Sites.RPDotHu.Tools -- startup create
dotnet run --project Behind/src/Sites/Behind.Sites.BehindDotHu.Tools -- startup create
```

Defaults are `data` for the data directory and `.` for the configuration directory. The bundled host supplies its installed module descriptors to startup generation. Optional `Backend:Modules:<key>` switches and module configuration files are generated from those descriptors and their fields. A module field's regular default remains the Settings default; an optional startup-default factory can use the data-directory path to choose generated paths (Markdown Viewer supplies its `docs` and `docs-site` paths). These startup-specific defaults do not change existing module configuration values. Standalone Core Tools has an empty module catalog and therefore generates no optional module switches or module configuration files:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- startup create
```

Use `--help` to see options for the data and configuration directories, JWT issuer and audience, public site URL (`--frontend-url`, default `http://localhost:8080/`), email confirmation, certificate password prompting, overwriting files, and preserving existing files with `--skip-existing`.

The Helm chart passes `--track-generated-backend-configuration` to record newly generated `database.json` and `caching.json` content for safe reconciliation after interrupted startup. Existing files are not recorded or modified by this option.

To run BehindDotHu locally, generate its configuration, migrate its database and start the site from its project directory:

```bash
cd Behind/src/Sites/Behind.Sites.BehindDotHu
dotnet run --project ../Behind.Sites.BehindDotHu.Tools -- startup create --skip-existing --frontend-url http://localhost:5003/
dotnet run --project ../Behind.Sites.BehindDotHu.Database.Migrator
dotnet run --project .
```

`--skip-existing` retains an existing `Frontend:Url`; update `frontend.json` to change it. Set the site title and default locale in `frontend.json` or Settings. The legacy mockups are design references: content, menus, layouts and access permissions are managed in the application and are not imported. FanSub catalog and release widgets require a signed-in user with the corresponding read grants.

When no saved layout exists, BehindDotHu provides a home layout with a FanSub catalog header, recent catalog releases, news, navigation and chat. Edit and save it in the layout manager; existing saved layouts are never replaced.

Configuration and certificate files are written directly, including when `--force` overwrites existing files, so file bind mounts remain intact. Writes are not atomic; stop readers during forced regeneration and rerun if a write fails. A directory at an expected file path must be moved aside after inspecting its contents.

### Database migrator module

The optional `database-migrator` module provides Administration > Database migrator and requires `RawDatabase.Manage`. Its `databasemigrator.json` settings select named source and target connection keys plus independent SQLite/PostgreSQL provider types, enable incremental copying and list excluded migration histories and tables. Exclusions are explicit and do not imply one another. Full copies replace target rows; incremental runs persist table checkpoints and the sequence-column mapping must be reset when that mapping changes. Incremental copying only inserts rows whose configured sequence value is greater than the saved checkpoint; it does not propagate updates or deletions and misses rows inserted later with a value at or below the checkpoint. Only tables listed in `IncrementalMappings` are copied incrementally, so every table that should participate needs its own mapping. Use an increasing integer-valued sequence column.

The module exposes status, start and abort endpoints; the scheduler can also invoke the `database-migrator.incremental` action. The action is a no-op while the module is disabled or while another migration is running. The module's migration UI and scheduled action do not replace the provider migrator: run the application database migrator container/project to align EF schemas before a data copy.

Any tools host that registers its `ModuleCatalog` with `AddTools` can run the same scheduled incremental operation; provider contexts are discovered from the catalog's module descriptors. The following bundled Web Tools example runs from the repository root and uses the configuration generated there by `startup create` above. Before running it, add a valid PostgreSQL connection string as `ConnectionStrings:PostgresConnection` in `database.json`:

```bash
dotnet run --project Behind/src/Web/Behind.Web.Tools -- database-migrator \
  --source DefaultConnection --source-provider Sqlite \
  --target PostgresConnection --target-provider Postgres \
  --config-directory .
```

`--source` and `--target` name entries in `ConnectionStrings`; use the corresponding `--source-connection-string` or `--target-connection-string` option instead to provide a raw connection string. Both providers are required and accept `Sqlite` or `Postgres`. The command runs incrementally, so `databasemigrator.json` must enable incremental copying and define a mapping for every table to copy (each mapping names the table and its increasing integer-valued sequence column). Unmapped tables are not copied incrementally. The configuration directory must include `database.json`, `backend.json`, and `email.json`. Keep connection strings in configuration when possible: literal command-line values may be visible in shell history or process listings. The command loads the application's configuration files from `--config-directory` (the current directory by default).

### Data protection certificate

Create a data protection certificate and its `security.json` configuration:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- dataprotection create
```

The defaults are `dataprotection.pfx`, `DataProtection-Keys`, and `security.json`. Use `--help` to see options for custom paths, prompting for a certificate password, and overwriting existing files.

### TOTP secrets

Generate a TOTP secret and authenticator URI (the default secret size is 20 bytes):

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- secret generate --type totp
```

Print an authenticator URI for an existing TOTP secret:

```bash
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:d86601e09b928510704e9797a50e580e1fac2389e516bce0e200d3db928c535b -->

dotnet run --project Behind/src/Core/Behind.Core.Tools -- secret uri --account admin

<!-- /coderabbit-ai-generated:v1 -->
```

The `--account` option defaults to `admin`. The output includes a configuration value suitable for `security.json` and the full URI to add to an authenticator app.

### Release notes

Render Markdown release notes from the changelog:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- release-notes
```

By default, the command selects the first (latest) release in the repository changelog. Select another version or changelog file with `--version` and `--changelog`:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- release-notes --version 1.0.0 --changelog path/to/changelog.json
```

The generated Markdown is written to standard output.
