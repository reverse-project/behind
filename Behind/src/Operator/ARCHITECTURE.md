# Operator Module Architecture

## Purpose and scope

Operator is a planned graph-based, no-code module for handling application events, collecting and processing data, performing operations, and optionally classifying results. Users compose reusable nodes in a visual graph instead of writing application code.

Graphs can automate Behind content workflows, integrate external services, and reconcile Kubernetes resources or Docker/Podman Compose stacks. The execution engine must not depend on HTTP or require an ASP.NET Core host.

This document distinguishes the implemented domain/database foundation, graph API and editor from planned execution-hosting work. Graph interchange and the HTTP API have separate versioned specifications; infrastructure custom-resource contracts remain planned.

### Implemented domain foundation

`Behind.Operator.Common` provides capability references/metadata, typed ports and values, execution addresses/context/node summaries, trigger kinds, error policies, and executor/authorization contracts. It references only `Behind.Common` and has no Domain, Web API, or database dependency, so other modules and hosts can implement adapters without depending on Operator internals.

`Behind.Operator.Domain` provides immutable graph definitions, fixture/input bindings, classification definitions/reports, execution plans, and versioned run state. It references `Behind.Operator.Common` and `Behind.Common`; optional data uses `Option<T>` and validation failures use `Validation<T>`.

`OperatorGraph.Resolve` validates graph structure, exact capability versions, host support, typed bindings, required inputs, classification references, forward stage dependencies, and cycles. It returns a deterministic stage-aware dependency order without executing nodes. The supplied capability catalog must already reflect installation/module availability; live authorization and provider availability remain execution-adapter responsibilities.

`OperatorRun` pins a graph revision and execution identity, normalizes the run clock to UTC, and provides immutable stage progression, outcome recording, completion, and failure/cancellation transitions. Skipped errors require diagnostics and cannot provide successful outputs; completion with skipped or failed node outcomes is degraded. A successfully evaluated but unsatisfactory classification remains distinct from an execution failure.

`Behind.Operator.Snowflake` is an Operator provider library. The standard host registers a Snowflake query node and protected secret store. Users manage connections and enter SQL in graphs; secret fixtures contain references, not credentials. The adapter enforces read-only statement policy, disables secondary roles, verifies the configured role, applies timeout/result limits, propagates cancellation and withholds query/credential/driver text from validation errors. See [Snowflake integration](../../docs/en-US/developer/operator-snowflake.md).

Subgraph composition is now modeled through `OperatorGraph.Subgraphs` and `OperatorSubgraphInvocation.ChildGraphId`, a pinned `VersionedKey<Guid>`. Graphs declare `Inputs` and `Outputs`; invocations bind parent values to child inputs and optionally map child outputs to parent-facing aliases. The same graph definition can resolve independently.

`OperatorEntityReference` addresses entities through an invocation path, including nested subgraphs. `OperatorEntityInput` reads graph inputs/outputs, fixtures, and node inputs/outputs without requiring public output aliases. `OperatorNodeReuse` references a node definition, creates an independent parent instance, inherits its contextual input bindings, and allows explicit overrides without changing the source node.

Resolution accepts an explicit catalog of child graph revisions and validates all referenced definitions and values. `OperatorExecutionPlan.Steps` retains the invocation hierarchy and pinned child plans; `ExecutionOrder` and `Dependencies` describe the complete stage-aware order with invocation-scoped node addresses. Consumers must use this composed order rather than treating an entire child graph as one atomic stage or executing only the parent's local `Nodes`.

`OperatorExecutionEngine` now executes the composed plan sequentially through supplied node adapters, with preflight/live authorization, typed output validation, scope-local outcomes, skip/stop propagation, cooperative cancellation, and optional classification. Node adapters receive stable run/node/invocation idempotency keys. Parent/child input values use resolved symbolic bindings, not a second independent graph traversal. Failed required dependencies are skipped without fabricated outputs; optional inputs may remain absent.

`OperatorGraphDocument` is the internal resolved domain bundle: a root graph plus every transitively referenced child revision exactly once, with optional shared canvas positions. JSON and TypeDescriptor conversion validate the 1.0.0 graph schema and self-contained bundle closure. Layout-free and layout-bearing bundles both use schema 1.0.0. It is not a persisted graph document or graph API route format; persisted graph revisions use `OperatorGraphMapDocument`. See [the specification](../../docs/en-US/specs/operator-graph-1.0.0.md).

The engine stays in Domain because its behavior is Operator-specific. Executor/authorization contracts live in Common; the engine passes an `OperatorExecutionNode` identity/name/capability summary rather than exposing graph bindings or Domain records to adapters. Hosts supply implementations to the existing engine constructor; the web host also composes module-catalog contributions. The internal graph bundle JSON version remains 1.0.0.

`Behind.Operator.Database` now exposes `IOperatorContext`, graph/run snapshot records, revision commands, database-only module metadata, and audit labels. SQLite and PostgreSQL provider projects have design-time contexts/factories and initial migrations with the isolated `__operatorMigrationsHistory` table.

`Behind.Operator.Database.Migrator` is a standalone Generic Host console for applying only Operator migrations to the configured installation database. It reuses `DatabaseConfiguration` and `IModuleMigrator`, selects SQLite/PostgreSQL from `database.json` (or `--config <path>`), honors environment/command-line overrides, and exits after completion. Missing provider/key/connection settings fail explicitly; migration errors are not reported as success. It neither applies Core/versioning migrations nor installs Operator into the application host or creates a separate runtime module database.

`OperatorGraphs` stores and reads versioned `OperatorGraphMapDocument` revisions using the graph-map 1.0.0 schema. Graph maps reference reusable entities and pin child graph revisions. The API saves maps through `POST /operator/graph-maps`, validates unsaved maps through `POST /operator/graph-maps/validate`, and graph reads return maps only. The former graph-bundle save and validation routes are removed. `OperatorGraphDocument` remains an internal resolved bundle for domain execution and report data, not a persisted graph format.

`OperatorRuns` stores immutable state snapshots with a foreign key to the exact graph key/version. Subsequent snapshots preserve the graph, execution context, prior outcomes, and forward stage progression; completed runs cannot be reopened. Their JSON payload is internal persistence, not a new public run interchange format. Hosts explicitly save snapshots; the engine does not automatically write checkpoints.

`OperatorPayloadProtection` supplies a certificate-registration-gated Data
Protection primitive that binds ciphertext to its purpose, record revision and
scope. `OperatorRunSnapshotProtection` implements `IOperatorRunStorage` for
run snapshots and rejects older or plaintext snapshots. Stop old hosts and discard
old Operator data before deployment. `OperatorDataCommands` stores encrypted dataset
revisions with durable protected model keys and verifies keyed fingerprints when
reading. Dataset graph nodes read and write through these commands using the
resolved model revision and live authorization. Optional hourly retention
atomically removes eligible expired protected run groups. Reports expose protected run data to `Operator.Read`, including
captured inputs and outputs. Back up
the shared key ring and certificate together; losing them
makes protected ciphertext unreadable.

Both record types participate in the installation's audited soft-delete/restore/hard-delete mechanisms. Hard deletion of a graph is blocked by retained runs or parent graph maps, including deleted records. Snapshot payloads are marked sensitive and the tables are read-only in the raw editor to prevent bypassing revision and reference checks. Use the module commands to publish snapshots and manage deletion.

The standard web host installs Operator, its graph API and the Administration graph editor; its installation migrator applies Operator migrations to the shared database. The editor has a draggable canvas with typed port connections and a selected-entity inspector; persisted canvas positions use graph-map schema 1.0.0. It adds pinned subgraphs from saved maps, preserves referenced child revisions, and saves against the observed revision. Validation is separate from draft saving. The API discovers host-registered executors and module-catalog contributions, filtering them by installed/enabled module, web support, provider availability and the caller's grants. Manual and scheduled execution persist a running snapshot before execution and a terminal revision afterward. Scheduled graphs use the existing `operator.graph` scheduled action and configured service user; this is not a standalone Operator worker or durable per-step checkpoint system. Automatic checkpoints/retries/distributed ownership and infrastructure controllers remain planned. Kubernetes, Docker Compose, and Podman Compose are represented as trigger kinds, not implemented infrastructure controllers.

`POST /operator/graph-maps/validate` accepts an unsaved map and its new entity drafts. The shared materializer resolves active entity revisions and pinned child snapshots in one serializable transaction, then the API validates the resulting graph against the caller's current available web capabilities. It does not persist or execute the draft; the result can become stale before execution. Saving a graph stores its new referenced entities in the same transaction. Graph reads expose only saved graph maps.

## Module and project boundaries

Follow the existing module structure:

| Planned project | Responsibility |
| --- | --- |
| `Behind.Operator.Common` | Host-neutral capability/value types, execution context and addresses, and executor/authorization contracts without Domain dependencies. |
| `Behind.Operator.Domain` | Graph validation, execution planning, the four-stage engine, and classification rules; independent of hosting and storage providers. |
| `Behind.Operator.Database` | Module context interfaces, persistence mappings, versioned commands, and module migrations. |
| `Behind.Operator.Database.Sqlite` / `Behind.Operator.Database.Postgres` | Provider-specific persistence support. |
| `Behind.Operator.WebApi` | Graph management and validation endpoints and administration editor; a hosted execution service remains planned. |
| `Behind.Operator.Tools` | Console application that can run the same hosted service through the .NET Generic Host without the Web API. |

Kubernetes and Docker/Podman Compose reconciliation are adapters around the same engine and can run in the console host. They must not introduce separate execution implementations.

The Operator descriptor contributes its grants, routes, administration pages, configuration files, frontend assets, and database declarations through the existing module catalogs. Operator persistence is flattened into the installation's shared database through module context interfaces, not a separate module database or mandatory base `DbContext`.

Persisted graph definitions and other managed entities follow the repository's append-only `VersionedKey<Guid>` conventions, observed-version conflict checks, audit-derived creation/update times, and soft-delete, restore, and authorized hard-delete workflows. A run pins the graph revision it started with; editing a graph must not alter an active run.

## Module exports and extensibility

Operator must expose extension contracts so other installed modules can contribute new graph node types, entity operations, data sources, triggers, and integrations. Modules remain independent: neither Operator nor a contributing module may reference the other's implementation projects.

Contributor-facing Operator execution contracts live in `Behind.Operator.Common`; application-wide adapters and database-specific contracts belong in the shared `Behind.Common` projects and Common.Database where necessary. Keep graph planning and the engine in Operator.Domain. Contributors implement `IOperatorNodeExecutor` using Common types and declare `OperatorExecutorContribution.For<T>()` in their module descriptor. `AddModule` registers the concrete service scoped unless already registered. The web host resolves enabled contributions from the installed catalog, enforces their module prefix, and combines them with host executors for discovery, validation, manual, upload and scheduled runs. Do not register a capability twice. The engine still receives executors and `IOperatorExecutionAuthorization` explicitly; non-web hosts must compose catalog contributions themselves.

Each exported capability describes:

- A stable, module-prefixed key and an explicitly versioned capability contract.
- Localized labels, description, editor metadata, and supported configuration.
- Typed input/output ports, required parameters, and validation rules.
- Its execution stage, required permissions, and supported hosts.
- Its execution adapter, cancellation behavior, and whether it performs side effects.
- Retry and idempotency characteristics, including whether it can safely be replayed.

The editor discovers only installed, enabled capabilities. Resolution rejects unavailable capabilities, incompatible versions, invalid connections, or insufficient permissions before side effects begin. Executors may implement `IOperatorNodeExecutorAvailability` to expose a fast, side-effect-free availability check; executors without it are treated as available. The engine checks it at preflight and again immediately before invocation, while host authorization checks module availability and permissions. An availability change after a check is still possible, so executors must handle that race themselves. If availability is lost during a run, the affected scope fails; earlier side effects are not rolled back.

Entity exports use the owning module's commands and permission checks rather than bypassing domain behavior through raw database writes. This allows graphs to populate site content, create news, and create or update schedules while preserving validation, versioning, audit, publication, locale, age restrictions, and deletion rules.

Register shared extension points through the existing module mechanisms and document/test them when implemented. No reflection-based discovery of arbitrary application methods or user-supplied executable code is required.

## Graph model and editor

A graph consists of nodes, typed connections, fixtures, trigger bindings, optional classification rules, and an error-handling policy. Nodes represent exported capabilities; connections carry values or establish execution dependencies.

The no-code editor provides capability discovery, parameter editing, connection validation, execution previews, and inspection of node and stage outcomes. Graph validation checks required inputs, compatible types, missing exports, and dependency cycles. Unbounded cycles are rejected; any future repetition construct must have explicit termination and configurable resource controls.

Triggers can include manual invocation, application events, scheduled execution, Kubernetes reconciliation, and Docker/Podman Compose reconciliation. The trigger supplies a typed input context and a correlation identity. Event delivery and scheduling adapters must define deduplication and recovery semantics rather than assuming exactly-once execution.

### Reusable subgraphs

A subgraph is another graph, not a separate graph format. Any graph may run independently through its own triggers or be invoked as a reusable part of a parent graph through a subgraph node.

Graphs declare typed public inputs and outputs. A subgraph node binds the child graph's public inputs from the parent's values and exposes the child's public outputs to downstream parent nodes. Each invocation pins the child graph revision; changing the reusable graph must not alter active parent or independent runs.

Parents may also address entities inside a subgraph directly, including its bound inputs, graph outputs, fixtures, and node inputs/results. References identify the invocation path as well as the entity, so two invocations of the same child revision do not share execution state. This access is not limited to declared output mappings.

Node definitions of any capability kind (queries, filters, transformers, generators, integrations, and entity operations) may be reused as separate parent nodes with their own identities and input overrides. Reuse shares immutable definitions, not side-effect results: the reused node is an independent execution instance and remains subject to its stage, permissions, module availability, and retry rules.

Resolution traverses graph references, validates input/output mappings and capability availability, and rejects direct or indirect recursive invocation. Parent and child stage dependencies must remain compatible with the four-stage engine; a subgraph must not hide a later-stage dependency or side effect inside an earlier-stage parent node.

Data dependencies are resolved to the actual producing/consuming nodes across invocation scopes. A parent can supply an execution-stage input to an execution-stage child node even when that child also contains collection-stage nodes. Likewise, an execution output need not wait for the child's optional classification stage. Explicit whole-invocation dependencies instead wait for all contained nodes and must satisfy the corresponding stage boundaries. Cycles in cross-graph bindings, entity-reference chains, and node-definition reuse are rejected.

Child runs inherit the authorized execution identity, cancellation, correlation, and applicable resource budget, but retain their own stage/node outcomes and optional classification. An invocation does not activate the child's standalone triggers. Parent history links to child invocation history, and the parent skip/stop policy handles child failures explicitly without treating a failed child as a successful output.

## Fixtures and node capabilities

Fixtures provide reusable graph inputs. Filters, transformers, generators, queries, and operations are executable capabilities rather than interchangeable literal values.

| Kind | Planned behavior |
| --- | --- |
| Text fixtures | A text value or list of texts, including values used as templates or expected classification data. |
| Secret fixtures | References to protected credentials or secret storage, resolved only for authorized execution; never plaintext in graph exports, previews, or logs. |
| Ignores | Explicit predicates or patterns identifying inputs or comparison items that should be excluded; retain an explainable ignored outcome where classification is enabled. |
| Filters | Select or reject records using configured predicates. Filtering data does not silently imply a classification result. |
| Transformers | String operations, date/time parsing and transformation, calculators, and other typed value transformations. |
| Generators | Hashes, counters, dates, times, datetimes, and other generated values. |
| Queries | Read data through registered database, data-lake, or in-memory providers, including Snowflake and constrained LINQ-style queries. |
| Entity operations | Read, create, or update entities through the owning module's exported services, including site content, news, and schedules. |
| Integrations | Communicate with external systems, including email delivery, Kubernetes resource operations, and Docker/Podman Compose stack operations. |

The web host currently offers one entity operation: reading an exact,
unlocalized site version through a scoped core service. Discovery and execution
require Operator and Site read grants; age restrictions use the run identity.
Localized site reads and other entity operations remain planned.

String comparisons, parsing culture, numeric precision, timezone handling, and hash algorithm/input encoding must be explicit where relevant. Capture a run clock for consistent date/time generation. Counter scope and persistence must be declared, with atomic allocation where counters are shared across runs or hosts.

Queries use provider-specific validation, parameter binding, cancellation, and configured resource limits. A LINQ node is a supported declarative query model, not arbitrary C# compilation. Keep read-only data collection separate from write operations.

External integrations are capabilities, not a Snowflake-specific connector model. The same extension boundary must accommodate other providers, including HTTP services and AI agents, with their own authorization, credential handling, cancellation and side-effect policies.

Email uses the existing `IModuleEmailSender` boundary, not Core implementation types. Console hosting must explicitly register the configured sender adapter and its dependencies; the engine must not assume web-only registrations exist. Delivery failures remain visible, and the Logger provider's success does not imply mailbox delivery.

## Four-stage execution engine

Every run follows the same ordered stages. Dependencies are planned within each stage; a graph cannot require an earlier stage to consume a later stage's result.

### 1. Resolution

Load and pin the graph revision, resolve exported capability versions, validate the graph and its inputs, establish the execution identity, and construct an executable dependency plan. Resolve fixture bindings and authorized secret references without exposing secret values.

Check provider availability, permissions, host compatibility, and error policies. Invalid or unresolved graphs fail with actionable diagnostics before data collection or mutations begin.

### 2. Data collection

Collect trigger inputs, fixtures, entity reads, and external query results required by the plan. Apply collection-stage ignores, filters, and transformations where declared. Record source provenance and collection outcomes so downstream nodes can distinguish unavailable data from an intentionally empty result.

Do not perform entity writes or external delivery in this stage. Independent reads may run concurrently within configured limits; data consistency and snapshot guarantees depend on the source and must be made explicit.

### 3. Execution

Evaluate the planned execution-stage filters, transformers, generators, and operations in dependency order. Pass typed values to downstream nodes and perform permitted entity mutations or integrations through their adapters.

Track each side effect separately. A failure after one operation succeeds does not roll back unrelated external operations. Use the owning database transaction where applicable and explicit idempotency or reconciliation for retryable external work.

### 4. Classification (optional)

When configured, evaluate rules against collected data and execution outputs, comparing expected and observed items using explicit matching keys and rule predicates. When disabled, finish after execution without manufacturing a classification result.

Classification produces explainable item/rule outcomes:

| Status | Meaning |
| --- | --- |
| Passed | A matched item satisfies its applicable rules. |
| Ignored | An explicit ignore rule excludes the item from evaluation. |
| Missing | An expected item, required value, or required match is absent. |
| Extra | An observed item has no corresponding expected item under the configured matching rules. |

Matched items that violate rules are recorded as rule violations, not incorrectly labeled as missing or extra. Classification records predicate results and reasons alongside these statuses; its aggregate outcome distinguishes a satisfactory comparison from one with violations, missing items, or extra items. Evaluation errors remain execution errors, never passed or ignored results.

A graph can be used primarily for classification, with an execution stage that prepares comparison values without performing mutations. Classification after a mutation does not automatically undo that mutation.

## Errors, cancellation, and recovery

Graphs configure whether an error stops execution or skips the failing node/item and continues. A node may override the graph policy where its capability permits it.

- **Stop:** Stop admitting dependent work, cancel outstanding work where supported, and record a failed run with the stage, node, and diagnostic reason.
- **Skip:** Record the error and skipped node/item explicitly. Continue independent work; dependent nodes cannot consume a fabricated successful result and are skipped with a dependency reason unless they explicitly support absent inputs.

Configuration and authorization failures stop resolution; skip policies must not bypass access checks. Host shutdown and explicit cancellation are tracked separately from ordinary failures.

Classification's `Ignored` status is intentional rule behavior, not a synonym for an exception swallowed by a skip policy. Keep run lifecycle outcomes and classification statuses separate. A run with skipped errors remains visibly degraded even if some classifications pass.

Retries require an explicit configurable policy and a retry-safe capability. Persist execution checkpoints and side-effect identities needed for recovery. Do not retry non-idempotent operations blindly, and do not claim exactly-once delivery across external systems.

## Hosting and infrastructure operators

The hosted service owns trigger admission, execution scopes, concurrency, cancellation, and graceful shutdown; the domain engine executes a supplied plan independently of its host.

- **Web host:** Register the service alongside Operator's management APIs and graph editor.
- **Console worker:** Use the .NET Generic Host to load the same module catalog, configuration, persistence adapters, and hosted service without HTTP. Support operational logging, health reporting, and graceful shutdown.
- **Kubernetes operator:** Watch configured resources and translate reconciliation requests into graph inputs. Execute through the same engine and report reconciliation status through the Kubernetes adapter.
- **Docker/Podman Compose operator:** Reconcile configured Compose projects through a runtime-specific adapter, translating desired stack definitions and observed service state into graph inputs. Run through the same console hosted service; deploying the worker in Compose is supported but is distinct from managing Compose stacks.

The web host closes admission for manual and upload requests when shutdown starts and drains accepted requests until the host shutdown timeout. Scheduled executions use the scheduler's own shutdown handling. This in-process drain does not provide durable ownership, recovery, or cross-host deduplication.

In a future version, the Kubernetes and Compose operators are intended to create tenant instances on servers. Tenant provisioning is not implemented yet; its isolation, lifecycle, authorization and deployment contracts must be designed before implementation. Infrastructure reconciliation must remain restricted to explicitly configured Kubernetes namespaces and approved Compose projects.

Kubernetes reconciliation must tolerate repeated events and restarts, identify desired versus observed state, avoid status-update feedback loops, and use scoped RBAC. Define custom-resource schemas, status fields, watches, and any finalizer behavior in a separate versioned contract.

The planned Compose adapter must support Docker Compose and a configured Podman-compatible Compose provider, including rootless Podman where supported. Detect runtime/provider capabilities and report unsupported operations explicitly rather than assuming identical behavior. Use configurable polling and available runtime events to detect drift, serialize reconciliation per project, and expose service health and operation failures in run history. Repeated reconciliation must converge without unnecessarily recreating unchanged services.

Compose operations use explicitly configured project identities, approved definitions, working directories, and runtime endpoints. Invoke tools with structured arguments rather than interpolated shell commands; restrict access to runtime sockets because they can grant control over the host. Resolve credentials through secret fixtures without logging rendered definitions or secret-bearing command arguments. Stack removal and destructive volume cleanup require explicit authorized graph operations and must never occur implicitly during reconciliation or shutdown. Define supported operations and Compose input/status contracts in separate versioned specifications.

Web and console deployments may coexist, but must not execute the same accepted work concurrently. Use durable work ownership/leases and deduplication for multi-host execution; Kubernetes leader election alone does not coordinate non-Kubernetes workers. On shutdown, close admission before draining work, and leave unfinished retry-safe work recoverable. After interruption, retry only operations explicitly classified as retry-safe; all others require manual intervention. Resume with the original run ID and pinned graph revision, and reauthorize against live grants before execution.

## Configuration, security, and observability

Declare an Operator-owned lowercase JSON configuration file through the module descriptor. Execution concurrency, timeouts, query limits, retry settings, retention, Kubernetes watch scope, and Compose runtime/provider, project scope, and polling settings are configurable with documented defaults rather than hardcoded limits. When implemented, generate and mount the defaults through the existing startup tooling and expose the file in Settings.

Manual and background runs execute under an explicit authorized identity, not an implicitly privileged host account. Apply live grants and module kill switches, protect secret references and sensitive collected data, and keep payloads out of logs unless explicitly safe. HTTP requests have no destination allowlist and can reach internal services; restrict network access outside the application as appropriate and grant graph-write permissions only to trusted users. Snowflake queries use configured bindings.

Persist authorized run history with the pinned graph revision, trigger/correlation identity, stage and node outcomes, classification reasons, errors, and recoverable checkpoints. Use audit-derived timestamps for managed entities; execution measurements are run telemetry rather than replacement entity creation/update fields. Emit structured diagnostics, traces, and metrics without secret or private payload leakage.

## Implementation validation

Implementation must include focused tests for graph validation and stage ordering, typed ports and missing inputs, extension discovery and module disabling, authorization and secret redaction, skip/stop propagation, and all four classification statuses plus rule violations.

Verify engine parity between web and console hosts, cancellation and graceful shutdown, duplicate event/reconciliation handling, retry safety, durable ownership, and crash recovery. Test provider queries and entity mutations against their real supported backends, including the repository-required PostgreSQL integration coverage for persistence changes.

Verify Compose reconciliation against both Docker and Podman with the configured Compose providers, covering rootless operation where supported, unchanged-stack convergence, drift detection, project isolation, provider failures, cancellation, and preservation of volumes unless destructive cleanup is explicitly requested.