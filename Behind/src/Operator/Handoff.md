# Operator implementation handoff

## Contexts

- Repository: `/workspaces/behind`; project: `/workspaces/behind/Behind`
- Current checkout: `feature/operator-2`; repository state includes the uncommitted continuation work.
- The worktree has uncommitted changes from this continuation. Do not reset, unstage, revert, or commit them without instruction.
- The user requested a complete Operator tool suite and asked to continue until implemented, including fixing unrelated failing tests.
- Keep Operator schema and specification versions at **1.0.0**.
- Graph bundles with or without canvas layout use schema 1.0.0; schema 1.1.0 was removed, and readers reject that version.
- Batch uploads must start **one graph run per batch**, with ordered file IDs supplied as a `TextList`.

## Implemented

- Text/list and classification tools.
- Calculate checks cancellation during expression parsing, list expansion and aggregate input conversion, in addition to evaluation.
- CSV, TSV and fixed-length parsing.
- CSV/TSV parsing uses CsvHelper 33.1.0; input/output contracts, strict quote errors, cancellation checks, and configured text and item limits remain in the Operator adapter.
- CSV/TSV checks the remaining total cell budget after reading a record but before materializing its fields. An over-budget row can now report the resource limit before a malformed-field error.
- JSON, YAML and XML tools, including DTD validation.
- HTML5 parsing through AngleSharp 1.7.2, returning a typed element tree, including template contents and element namespaces. It does not execute scripts or fetch external resources and is not a sanitizer.
- HTML conversion reserves the item budget before queuing each element's children; the check still occurs after AngleSharp constructs the DOM.
- Executors can implement `IOperatorNodeExecutorAvailability` for discovery, execution preflight and immediate pre-invocation checks; unavailable nodes fail the affected scope without rolling back earlier side effects.
- Module descriptors can contribute scoped Operator executors to the web host; discovery and execution check module availability and capability ownership.
- The web host exposes a read-only unlocalized site-version node. It requires Operator and Site read grants and applies the run identity's age restrictions; localized sites are excluded.
- The site reader explicitly checks restricted site IDs because the generic age query filter only applies to entities with a `Key` property, while sites use `SiteId`. Other site access paths were not changed or validated by this increment.
- During web-host shutdown, new manual and upload runs are rejected and admitted requests drain within the host shutdown timeout. Scheduled runs use the scheduler's separate drain.
- Bounded JSON Schema word-boundary patterns and XSD alternatives, wildcards, negated character classes and character-class escapes.
- JSON Schema supports one unanchored repetition before a suffix, including counted repetitions, with a conservative quadratic pattern-work estimate.
- JSON Schema supports fixed-width alternatives without repetition; XSD patterns support XML name-character, Unicode-category and block escapes, and escaped literals.
- Archive tools and scoped graph/job VFS operations.
- GZIP and TAR.GZ decompression use .NET's GZipDecoder for member framing and integrity checks while retaining concatenation, cancellation and output limits.
- ZIP entry CRC-32 verification uses the existing SharpZipLib package in bounded, cancellation-aware chunks.
- Linux VFS directory creation synchronizes every ancestor, including directories another host may have created concurrently. This requires permission to open those directories and adds synchronization overhead.
- JSON, XML, compression and decompression utility node capabilities with selectable functions or formats in both node editors. Their previous individual capabilities remain registered for existing graphs and entities.
- Scheduled, journal-free VFS orphan reconciliation.
- Authenticated upload sites:
  - `GET /operator/upload-sites`
  - `POST /operator/upload-sites/{id}/runs`
- Batch files and the protected initial run are committed together before execution.
- Manual runs, uploads and the existing `operator.graph` scheduled action execute pinned graph revisions; scheduled runs use a configured, reauthorized service user.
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
- [OperatorHtmlNodeExecutor.cs](/workspaces/behind/Behind/src/Operator/Behind.Operator.Common/OperatorHtmlNodeExecutor.cs): HTML parser and configured text, token, tree-depth and item checks.

## Verification

- 314 focused tests passed for uploads, Settings, frontend, MCP, module catalog and startup. A subsequent focused run of 14 tests also passed.
- JSON, XML and graph contract suites pass together (185 tests).
- JSON and XML Operator executor tests pass (172 tests in the earlier focused run).
- The XML executor suite passes (77 tests), including bounded XSD `{n}`, `{n,}` and `{n,m}` repetition support.
- JSON and XML schema suites pass (187 tests), including terminal unanchored JSON `{n}`, `{n,}` and `{n,m}` repetition support.
- The directory content-store suite passes (24 tests); writes, copies and moves flush file data and synchronize directories on Linux, deletes synchronize the parent directory, and cancellation leaves existing content unchanged without temporary files.
- Upload HTTP, run and Settings regressions pass (29 tests), including live reload, pinned graph runs, malformed/truncated multipart bodies, duplicate inputs, unknown sections and missing file content types.
- JSON, XML, archive and frontend suites pass together (254 tests), including utility operation selection, all six compression formats, typed results and connected execution-stage graphs. Both editors' function/format choices are exercised by the frontend runtime tests.
- The palette hides replaced individual operations only when the corresponding utility capability and stage are available. An isolated browser check rendered ordinary and utility items with the actual Knockout palette binding and selected the utility without a binding error. A temporary migrated web host was also loaded in a browser, but a full authenticated editor session was not tested.
- HTML, JSON Schema, XML, frontend and license regressions passed together (226 tests). HTML tests cover recovery, decoded values, templates, SVG namespaces, configured limits, cancellation and graph execution.
- JSON and XML executor suites pass together (197 tests) after adding unanchored JSON Schema repetitions with suffixes; tests cover nested patterns, pattern properties, counted repetitions and the exact quadratic work-limit boundary.
- AngleSharp was already a licensed transitive dependency of HtmlSanitizer and is now referenced directly. JSON Schema evaluation already uses JsonSchema.Net and XSD uses .NET XmlSchema; their bounded-work and external-resource guards were retained rather than replaced.
- CSV/TSV, archive, frontend and license tests passed together (137 tests), including malformed quotes, buffer-boundary cases, GZIP member corruption, concatenation and limits. One earlier run had three frontend failures during concurrent builds; subsequent serial runs passed.
- Calculate, built-in operator, frontend and license regressions passed together (58 tests), including pre-cancelled calculation in both stages and multi-list expansion order. Mid-operation cancellation is not exercised deterministically by these tests.
- Archive, YAML, frontend and license regressions passed together (119 tests), including valid and corrupted ZIP entry checksums at and across checksum chunk boundaries.
- Tabular, frontend and license regressions passed together (78 tests), including the exact cell-budget boundary and early rejection before malformed-field materialization in CSV and TSV.
- HTML, frontend and license regressions passed together (40 tests), including the exact wide-tree item boundary and existing HTML5 recovery and template cases.
- Executor availability, execution, web API, HTTP, query, upload, frontend and license regressions passed together (119 tests), including contributor discovery, preflight rejection before any node executes and a provider becoming unavailable mid-run.
- JSON Schema tests passed (137 tests), including fixed-width alternation and pattern work and length limits. XSD tests passed (99 tests), including name-character and escaped-literal patterns.
- The combined JSON, XSD, content-store, module-contribution, shutdown, execution, upload, PostgreSQL and frontend regression run passed (356 tests), including Unicode patterns, Linux ancestor synchronization behavior and live module disabling.
- Site-version, capability, web API and frontend regressions passed (43 tests), including SQLite and PostgreSQL visibility checks for age and locale.
- Graph schema, frontend, MCP and execution contract tests passed (42 tests). After adding an explicit rejection case for graph schema 1.1.0, the 13 `OperatorGraphDocumentTests` passed again.
- The focused PostgreSQL upload and migration regressions pass (3 tests); the earlier published-port connectivity failure was not reproduced in this checkout.
- The test project and linux-x64 runtime packs were restored with `dotnet restore tests/Behind.Tests/Behind.Tests.csproj -p:RuntimeIdentifier=linux-x64`; the same 3 PostgreSQL tests passed after restore.

Retry PostgreSQL integration tests:

```bash
cd /workspaces/behind/Behind
dotnet test tests/Behind.Tests/Behind.Tests.csproj --no-restore \
  --filter 'FullyQualifiedName~OperatorRunUploadPostgresIntegrationTests|FullyQualifiedName~OperatorDatabasePostgresIntegrationTests.MigrationsAndRevisionCommandsPreserveFreshAndExistingDatabases' \
-p:CollectCoverage=false -v quiet
```

## Missing parts of the goals

- **Review remaining custom implementations against maintained libraries:** prefer suitable battle-tested libraries rather than recreating standard functionality, but retain a custom implementation when it is demonstrably better suited to the requirements. Evaluate the calculation expression parser/evaluator, fixed-width parsing, and JSON Schema/XSD pattern/reference guards; document the comparison and any compatibility or safety blockers rather than assuming either approach is better. Preserve typed outputs, compatibility, resource limits, cancellation, rejection of external resources, and explicit failures. JSON/JSON Schema, XML/XSD, YAML, HTML, ZIP/TAR, GZIP and XZ already use platform or third-party parsers/codecs, but their adapters and custom safety/compatibility logic still require review.
- JsonSchema.Net's [evaluation options](https://github.com/json-everything/json-everything/blob/a3c4e63e075f595e4039d6424a77765a6761f7d0/src/JsonSchema/EvaluationOptions.cs) do not provide equivalent work, depth or cancellation limits. Its [pattern matcher](https://github.com/json-everything/json-everything/blob/a3c4e63e075f595e4039d6424a77765a6761f7d0/src/JsonSchema/RegexOrPattern.cs) uses its own five-second timeout; the adapter's configured timeout is used when checking pattern syntax, not to configure library evaluation. The existing reference and pattern guards therefore remain necessary; their work accounting is an estimate, not runtime metering.
- **Calculator comparison:** the already-used [Dynamic LINQ expression language](https://dynamic-linq.net/expression-language) defaults real literals to `Double` and supports member access and a broader language. [NCalc](https://ncalc.gumbarros.com.br/articles/language/operators.html) uses `^` for XOR and `**` for exponentiation, unlike Calculate. Calculate uses decimal literals, an allowlisted function set, custom aggregates and configured parse/evaluation limits. Neither is a drop-in replacement; a compatible bounded adapter or another library still needs evaluation.
- **YAML scalar comparison:** [YamlDotNet 18.1.1 scalar deserialization](https://github.com/aaubry/YamlDotNet/blob/v18.1.1/YamlDotNet/Serialization/NodeDeserializers/ScalarNodeDeserializer.cs) uses floating-point inference and falls back to strings for some large integers, while Operator requires exactly representable decimal numbers and explicit failures. Retain the current scalar adapter until a library-backed alternative preserves those semantics; the document parser and formatter already use YamlDotNet.
- CsvHelper 34.x is a breaking rewrite. Its documented fixed-width mode also accepts short and long lines, unlike Operator's exact-width contract. [FileHelpers' dynamic record builder](https://github.com/MarcosMeli/FileHelpers/blob/master/FileHelpers/Dynamic/ClassBuilder.cs) is excluded for .NET Standard; Operator needs runtime widths and surrogate-boundary checks. Evaluate compatibility before replacing the current fixed-width adapter or upgrading CsvHelper.
- **Extensibility and application events:** non-web hosts still need to compose catalog contributions. Only unlocalized site-version reads are implemented; localized site reads and other entity operations remain planned. The user requested all application events, including site, news and schedule events; application-event sources remain planned. Event payloads, bindings and durable delivery and deduplication semantics still need to be designed.
- **Hosting and recovery:** manual, upload and scheduled paths exist in the web host, but a shared standalone console worker, durable cross-host work ownership, per-step checkpoints and safe retries are not implemented. The user chose automatic retry only for explicitly retry-safe operations; interrupted non-retry-safe work requires manual intervention. Resumption must keep the original run ID and pinned graph revision and reauthorize against live grants. Define deduplication, shutdown and checkpoint semantics before adding recovery.
- **Infrastructure operators (deferred by user):** Kubernetes and Docker/Podman Compose are trigger kinds only; controllers, reconciliation, contracts, configuration and real runtime tests remain to be built. The user chose explicitly configured Kubernetes namespaces and approved Compose projects only; implicit stack and volume deletion remains prohibited. A future version will use them to create tenant instances on servers; do not implement this yet.
- **Schema compatibility:** JSON Schema and XSD support subsets; additional keywords, regex constructs and references remain unsupported. See [managing-operator.md](/workspaces/behind/Behind/docs/en-US/user-manual/managing-operator.md).
- **Durability and hardening:** verify power-loss/crash durability on real storage. Linux synchronization depends on the filesystem and storage; directory synchronization on non-Linux systems remains unimplemented. Continue upload and live authorization/configuration edge-case coverage on SQLite and PostgreSQL.
- **Editor validation:** an isolated palette binding was browser-checked, but the complete authenticated graph editor and visual behavior have not been verified end-to-end.

Continue following [AGENTS.md](/workspaces/behind/AGENTS.md), preserving the explicit instruction to keep Operator versions at 1.0.0.