# Operator implementation handoff

## Contexts

- Repository: `/workspaces/behind`; project: `/workspaces/behind/Behind`
- Branch: `feature/operator`
- The worktree contains extensive existing changes. Do not reset, unstage, revert, or commit them without instruction.
- The user requested a complete Operator tool suite and asked to continue until implemented, including fixing unrelated failing tests.
- Keep Operator schema and specification versions at **1.0.0**.
- Batch uploads must start **one graph run per batch**, with ordered file IDs supplied as a `TextList`.

## Implemented

- Text/list and classification tools.
- CSV, TSV and fixed-length parsing.
- JSON, YAML and XML tools, including DTD validation.
- Archive tools and scoped graph/job VFS operations.
- Scheduled, journal-free VFS orphan reconciliation.
- Authenticated upload sites:
  - `GET /operator/upload-sites`
  - `POST /operator/upload-sites/{id}/runs`
- Batch files and the protected initial run are committed together before execution.
- Sites pin a graph revision and execute under a configured, reauthorized service user.
- Upload sites and limits are editable through **Settings > operator.json**. Site objects are edited as JSON.
- English and Hungarian documentation, upload UI, multipart OpenAPI metadata, and MCP exclusion are present.

## Key files

- [OperatorUploadEndpoints.cs](/workspaces/behind/Behind/src/Operator/Behind.Operator.WebApi/Endpoints/OperatorUploadEndpoints.cs): multipart parsing, limits and authorization.
- [OperatorRunExecutor.cs](/workspaces/behind/Behind/src/Operator/Behind.Operator.WebApi/OperatorRunExecutor.cs): transactional batch startup.
- [OperatorUploadConfiguration.cs](/workspaces/behind/Behind/src/Operator/Behind.Operator.WebApi/OperatorUploadConfiguration.cs): site validation and limits.
- [ModuleConfigurationField.cs](/workspaces/behind/Behind/src/Common/Behind.Common/Modules/ModuleConfigurationField.cs): validated, non-sensitive module Settings fields.
- [VfsReconciler.cs](/workspaces/behind/Behind/src/Core/Behind.Core.Database/VfsReconciler.cs): scheduled orphan cleanup.
- [operator-api-1.0.0.md](/workspaces/behind/Behind/docs/en-US/specs/operator-api-1.0.0.md) and [schema](/workspaces/behind/Behind/docs/schemas/operator-api-1.0.0.schema.json): current Operator contract.
- [operator-uploads.http](/workspaces/behind/Behind/src/Operator/Behind.Operator.WebApi/operator-uploads.http): request examples.

## Verification

- 314 focused tests passed for uploads, Settings, frontend, MCP, module catalog and startup. A subsequent focused run of 14 tests also passed.
- PostgreSQL tests passed earlier in development, but the latest reruns failed before database operations because the test environment could not connect to the published container port.
- A disposable PostgreSQL container was healthy. Its published port was reachable from the Podman host and another container, but not from this test container through `host.containers.internal` (`169.254.1.2`).
- The exact Podman/pasta forwarding cause remains unconfirmed.

Retry PostgreSQL integration tests:

```bash
cd /workspaces/behind/Behind
dotnet test tests/Behind.Tests/Behind.Tests.csproj --no-restore \
  --filter 'FullyQualifiedName~OperatorRunUploadPostgresIntegrationTests|FullyQualifiedName~OperatorDatabasePostgresIntegrationTests.MigrationsAndRevisionCommandsPreserveFreshAndExistingDatabases' \
  -p:CollectCoverage=false -v normal
```

## Remaining work

1. Resolve the test container's Podman networking and rerun the real PostgreSQL persistence and upload regressions.
2. Expand JSON Schema and XSD compatibility without bypassing configured work limits or enabling external resource fetching. Current restrictions are documented in [managing-operator.md](/workspaces/behind/Behind/docs/en-US/user-manual/managing-operator.md).
3. Address filesystem and directory `fsync` if power-loss durability is required. Transaction rollback can leave physical orphan files until scheduled reconciliation.
4. Continue hardening upload edge cases and live authorization/configuration changes; retain SQLite and PostgreSQL regression coverage.
5. Follow [AGENTS.md](/workspaces/behind/AGENTS.md), while preserving the explicit instruction to keep Operator versions at 1.0.0.