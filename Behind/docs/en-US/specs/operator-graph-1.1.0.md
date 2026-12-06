# Operator graphs and execution 1.1.0

Status: Current. This version extends the Operator graph bundle contract with
optional canvas layout; it does not change the application's release version. JSON Schema:
[operator-graph-1.1.0](../../schemas/operator-graph-1.1.0.schema.json).

This schema describes the internal `OperatorGraphDocument` resolved domain
bundle and graph definitions used by reports. It is not the persisted graph
revision or graph API route format; those use
[operator graph maps](./operator-graph-map-1.0.0.md).

## Bundle and versioning

A document has exactly `schemaVersion`, `graph`, and `childGraphs`.
The version is `1.1.0` when the root or any child graph has a `layout`; otherwise
serialization continues to emit `1.0.0`. Readers accept both versions and select
the matching schema before parsing. The unchanged 1.0.0 contract does not allow
`layout`; the 1.1.0 contract allows it.
`graph` is the independently runnable root definition. `childGraphs` contains
each transitively referenced child revision exactly once, excluding the root.
Invocation references preserve `{ "key": "<uuid>", "version": <nonnegative integer> }`.
Import/export never remaps identities or silently substitutes newer revisions.

`OperatorGraphDocument.Create(root, availableGraphs)` collects the transitive
closure, including children needed by nested invocations and definition reuse
through those invocations. Serialization uses its `JsonConverterFactory`;
`TypeDescriptor.GetConverter(typeof(OperatorGraphDocument))` supports JSON text
conversion. Import validates the schema and bundle closure. Missing/conflicting
revisions, recursive references, unreferenced extra graphs, unknown versions,
unknown properties, and unknown discriminators are rejected explicitly.

Import reconstructs the root and children together in memory; it does not save
them to a database or install their capabilities. Full port, entity-reference,
stage, and capability validation occurs during `Resolve` before execution.

The 1.0.0 contract remains available unchanged for layout-free documents.
Consumers that validate documents must select the schema matching `schemaVersion`.
To send a layout-bearing document to a 1.0.0-only consumer, remove layout from
the root and all child graphs and export as 1.0.0. Unversioned documents and
future versions are not inferred or migrated. Future contract changes require
a new semantic version, specification, and schema while retaining both versions.

## Graph shape

The optional `layout` maps canvas entity keys to integer `x` and `y`
positions between -1000000 and 1000000. Layout is revisioned but does not
affect execution.

Every graph includes `id`, `name`, `nodes`, `dependencies`, `fixtures`, `triggers`,
`errorPolicy`, `classification`, `inputs`, `outputs`, `subgraphs`, and `reusedNodes`.
Collections are required, using empty arrays/objects rather than null.
`classification` and per-node/invocation error overrides use null for absence.
Enums use the exact camel-case strings listed in the schema; numeric enum values
are invalid. Names and map keys are nonblank and UUID identities are nonempty.

- Capability references contain module-prefixed `key` and string `version`.
- Ports contain `name`, `type`, and `required`. Graph outputs contain `name`,
  `type`, and a bound `value`.
- Nodes contain `id`, `name`, `capability`, `inputs`, and optional `errorPolicy`.
- Subgraph invocations contain `id`, `name`, `childGraphId`, `inputs`,
  `outputMappings` (parent alias to child output name), and optional `errorPolicy`.
- Reused nodes contain `id`, `name`, `definition`, input overrides, and optional
  `errorPolicy`. Their source must identify a node definition, not a value.
- Explicit dependencies contain `source` and `target` identifiers in that graph.
- Fixtures contain `id`, `name`, and a typed `value`.
- Triggers contain `id`, `kind`, and typed `parameters`. Child invocation does
  not independently fire the child's manual/event/schedule/infrastructure triggers.

Input `kind` discriminators are `literal`, `fixture`, `output`, `graphInput`, and
`entity`. Their remaining properties are respectively `value`, `fixtureId`,
`nodeId`/`port`, `port`, and `reference`.
Entity references contain `invocationPath` (ordered invocation UUIDs) and `entity`.
Entity kinds are `fixture`, `node`, `nodeInput`, `nodeOutput`, `graphInput`, and
`graphOutput`, with the identity/port properties defined by the schema.
An empty path addresses the current graph; nested paths address a specific
invocation, not a globally shared child execution.

Value kinds are `text`, `textList`, `secret`, `number`, `boolean`, `date`, `time`,
`dateTime`, `list`, and `object`. Scalars use `value`; collections use `values`.
Objects map names to typed values. Secret values have only `provider` and `key`
references, never plaintext credentials. Dates use `yyyy-MM-dd`; times use
`HH:mm:ss` with optional fractional seconds; datetimes include an offset.

Bundles may contain private text and protected secret identifiers. They are
authorized exports, not public documents; hosts must not log their contents.

## Engine contract

`OperatorExecutionEngine` is host-independent domain behavior, not a web hosted
service. Hosts supply `IOperatorNodeExecutor` adapters, live
`IOperatorExecutionAuthorization`, and a logger. These are currently host adapter
interfaces; shared module contributor registration is a separate integration.

`ExecuteAsync` accepts a versioned run identity, root and child definitions,
execution identity/correlation/clock, root input values, host kind, and cancellation.
Invalid run identities return `Validation` errors. Accepted runs return a result
whose `Run.Status` must be checked: a valid result may describe a failed run.
Results contain the root and invocation-scoped child runs, node diagnostics,
classification reports, and available declared outputs.

1. Resolution pins definitions, resolves the complete staged plan, validates root
   inputs, and preflights authorization before any adapter executes.
2. Data collection executes registered collection-stage capabilities.
3. Execution evaluates execution-stage capabilities, including reused nodes.
4. Optional classification executes classification-stage rules and compares values.

The first engine runs sequentially in the deterministic composed node order.
Root and child scopes share identity, correlation, cancellation and the captured
UTC clock, but have separate run identities/outcomes. Required dependencies must
succeed; optional data inputs may be omitted after failure. Explicit dependencies
remain required. Cross-scope inputs/outputs resolve to their actual producers,
so an execution output does not wait for a child's classification stage.

Authorization is rechecked immediately before each adapter call and cannot be
bypassed by skip policies. Adapters receive typed inputs and a stable per-run,
per-invocation, per-node idempotency key. They resolve authorized secret references
privately and must never return resolved credentials as ordinary data.
Returned outputs must match declared names/types and include required ports.

Adapter `Validation` failures and `OperatorExecutionException` follow node/graph
skip or stop policies. Skip records a failed node, skips required dependents, and
leaves a degraded run; it never manufactures outputs. A stopped child is handled
by the parent invocation's policy. Classification/export failures follow the
owning graph policy. Unexpected programming exceptions propagate to host
supervision rather than being swallowed. Cancellation produces cancelled runs.
Logs identify run/node/code, not input/output payloads or diagnostic bodies.

There are no automatic retries, durable checkpoints, distributed leases, or
implicit rollback of already-completed side effects in this engine version.
Production hosts must provide persistence, admission/ownership, provider adapters,
and operational lifecycle separately. The engine adds no database tables,
HTTP endpoints, console application, or infrastructure controller by itself.

## Classification

Expected and observed values are lists of objects. `matchingKeys` names scalar
fields used for matching; absent/non-scalar keys, duplicate keys, or malformed
records are explicit classification errors. `MatchKey` returns a JSON array of
type-prefixed invariant strings; datetime keys normalize to UTC. For example,
text id `a` is `["text:a"]`. Secrets cannot be matching keys.

Each rule node exports `result` as either a boolean applying to every item or
an object mapping canonical match keys to booleans. Ignore nodes use the same
contract; an absent ignore-map entry means not ignored. A missing predicate-map
entry for a matched item is an evaluation error.

Explicit ignores run before missing/extra comparison. Expected-only items are
missing; observed-only items are extra. Matched items satisfying all predicates
are passed. False predicates produce rule violations, not passed/missing/extra
items. Successful evaluation with missing/extra items or violations remains an
execution success with an unsatisfactory report.

Failed/skipped rule nodes produce an incomplete report (`IsComplete = false`),
never passed/ignored items. `IsSatisfied` requires a complete, valid report with
no violations, missing items, or extra items. A skipped classification error
also leaves an incomplete report and a degraded run.
