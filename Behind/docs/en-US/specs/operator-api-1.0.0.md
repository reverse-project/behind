# Operator graph API 1.0.0

The [schema](../../schemas/operator-api-1.0.0.schema.json) defines the Operator HTTP contract. Apply the web database migrator, including Core versioning migrations.

## Upload sites

* `GET /operator/upload-sites` requires `OperatorUploads.Read` and returns
  `[{id,name}]` for configured sites. Responses are not cacheable.
* `POST /operator/upload-sites/{id}/runs` requires an authenticated user with
  `OperatorUploads.Read` and `OperatorUploads.Write`. It accepts
  `multipart/form-data` containing one or more `files` parts, each with a
  filename and content type, and at most one `inputs` part containing a JSON
  object of typed graph inputs. Unknown parts, duplicate inputs parts and an
  explicitly supplied file input are rejected. The response is the existing
  execution response; it does not expose inputs or file contents.
* A batch creates exactly one run. Its file input is an ordered `textList` of
  file UUIDs in multipart order. Files are attached to the root run's VFS scope.
  File metadata and the protected initial run are committed together before
  execution; physical files left by rollback are removed by scheduled VFS
  reconciliation. File contents are not encrypted by run storage.
* The configured service user must be active and have `Operator.Write` and the
  grants required by every graph capability. Configuration, caller and service
  grants are rechecked after the body is read; capability authorization is
  checked again during execution.
* Invalid multipart or inputs return 400, an oversized request/file/batch or too
  many files return 413, wrong media type returns 415, unavailable configuration
  or service authorization returns 503, and unexpected execution or persistence
  failures return 500. Missing sites return 404. Uploads are not MCP tools.

Configure `OperatorUpload` in `operator.json`. Limits are positive:
`MaximumFileBytes` (10485760), `MaximumBatchBytes` (52428800),
`MaximumFilesPerBatch` (100), `MaximumRequestOverheadBytes` (1048576), and
`MaximumBoundaryCharacters` (128). The file count is also bounded
by `OperatorExecution:MaximumListItems`. Each `Sites` entry has a unique nonempty
UUID `Id`, nonempty `Name`, graph UUID `GraphId`, positive pinned `GraphVersion`,
service-user UUID `ServiceUserId`, and `FileInput`, the name of a `textList`
graph input. The default site list is empty. Administrators with
`Configuration.Read` and `Configuration.Manage` can edit the limits and the
site array under **Settings > operator.json**. Switch the `Sites` field to JSON
editing to add objects. Updates reject invalid IDs, duplicate sites, unknown
properties and nonpositive limits; read-only configuration cannot be changed.
File edits also apply through the reloadable configuration provider.

For example, replace the IDs and graph input name with those of the installation:

```json
{
  "OperatorUpload": {
    "Sites": [
      {
        "Id": "11111111-1111-4111-8111-111111111111",
        "Name": "Incoming files",
        "GraphId": "22222222-2222-4222-8222-222222222222",
        "GraphVersion": 1,
        "ServiceUserId": "33333333-3333-4333-8333-333333333333",
        "FileInput": "files"
      }
    ]
  }
}
```

Merge the section into the existing file; the omitted limits use their defaults.

The optional Operator module's `Backend:Modules:operator` switch disables its
routes without deleting data. All graph and capability reads and validation
responses are non-cacheable.

* `GET /operator/graphs` requires `Operator.Read` and pages the latest revision
  of each non-deleted graph map. `deleted=true` additionally requires
  `RawDatabase.Manage`.
* `GET /operator/graphs/{id}` requires `Operator.Read` and returns the latest
  non-deleted graph-map revision, not necessarily its active revision. The
  response is an `OperatorGraphMapDocument`.
* `GET /operator/graphs/{id}/versions` requires `Operator.Read` and returns
  `{id,latestVersion,activeVersion,versions}`, with version items
  `{id,version,name}` ordered newest first.
* `GET /operator/graphs/{id}/versions/{version}` requires `Operator.Read` and
  returns the exact saved graph-map document.
* `POST /operator/graphs/{id}/versions/{version}/activate` requires
  `Operator.Write`, selects an existing non-deleted revision and returns
  `{id,version}`. Invalid revisions return 400, missing or deleted graphs and
  revisions return 404, and concurrent conflicts return 409.
* `POST /operator/graph-maps` requires `Operator.Write` and accepts
  `{expectedVersion,document,entities}`, where `entities` contains new referenced entity
  documents (or is empty), and the document follows
  [operator-graph-map 1.0.0](../../schemas/operator-graph-map-1.0.0.schema.json).
  New graphs use expected version zero and revision 1; updates use the latest observed version
  and submit the next revision. Success returns `{id,version}`; conflicts return
  409 and missing/deleted updates return 404. Pinned child revisions are checked
  atomically with the new entities. A save is a draft and need not be executable.
* `POST /operator/graph-maps/validate` requires `Operator.Write` and accepts `{document,entities}`, with an unsaved [graph map 1.0.0](./operator-graph-map-1.0.0.md) and its new referenced entity documents. It returns HTTP 200 with `{valid,errors}` for resolvable and invalid drafts; malformed JSON or schema-invalid bodies return 400. Active entity revisions and exact pinned child graph revisions are resolved in a serializable snapshot. Missing, deleted or wrong-type entities, missing children, cycles, unavailable capabilities and insufficient caller grants produce validation errors. Soft-deleted pinned children remain usable as retained snapshots, consistent with saved graph materialization. The operation neither saves nor executes, returns `Cache-Control: no-store`, and validation does not guarantee future execution: active versions, modules, capabilities and grants can change.
* `GET /operator/capabilities` requires `Operator.Read` and returns registered,
  available web executors whose module and required grants are available.
* `POST /operator/graphs/{id}/versions/{version}/runs` requires an authenticated
  identity, `Operator.Write`, an enabled module, and the required capability
  grants. The body is `{inputs:{...}}` with typed Operator values. Unknown,
  duplicate, missing, malformed, or incompatible inputs are rejected. The
  exact graph and its pinned children execute synchronously. A running revision
  is committed before side effects; a terminal revision is committed afterward.
  Responses contain run identifiers, statuses and diagnostic codes, never
  input/output values or diagnostic details. Unexpected failures and failed
  persistence return a non-sensitive HTTP 500 error. A crash or failed terminal
  save may leave the run marked running; automatic recovery, retries and
  distributed exactly-once execution are not provided.
  New run snapshots require the host's certificate-protected Data Protection
  setup; without it the initial save fails before graph execution. The same
  requirement applies to scheduled execution. See
  [run storage](./operator-run-storage-1.0.0.md).
* `POST /operator/graphs/{id}/delete` requires `Operator.Delete`; `restore` and
  `hard/delete` require `RawDatabase.Manage`. Success is 204, a missing lifecycle
  state is 404, and hard deletion of referenced graphs is 409.

For graphs without an active pointer, the latest saved revision is implicitly
active. Once a revision is explicitly activated, subsequent saves remain drafts
until activated. Soft deletion hides all revisions and preserves the pointer on
restore; hard deletion removes it. Selecting a subgraph or creating a schedule
uses the active revision at selection time and pins it; later activations do not
alter existing graph references or schedules. Explicit revision execution also
remains pinned.

Persisted graph revisions and graph reads use graph maps only. The former
`POST /operator/graphs` and `POST /operator/validate` graph-bundle routes are
removed. `OperatorGraphDocument` remains an internal resolved domain bundle;
the graph 1.0.0 schema continues to describe domain/report graphs and is not a
persisted graph-route format.
Previous graph bundles and run snapshots are not migrated or read. Stop old
hosts and discard incompatible Operator data before using this version.

## Reusable entities

Entity documents follow [operator-entity 1.0.0](./operator-entity-1.0.0.md), including node, fixture, port, trigger and data-model definitions. Node configuration and trigger parameters contain typed Operator values. [Graph maps](./operator-graph-map-1.0.0.md) reference those independent records and resolve their active revisions at execution. Data-model definitions can be used by dataset nodes.

* `GET /operator/entities` requires `Operator.Read` and pages latest revisions; `deleted=true` also requires `RawDatabase.Manage`.
* `GET /operator/entities/{id}` returns the latest non-deleted revision. `GET /operator/entities/{id}/versions` returns `{id,latestVersion,activeVersion,versions}` ordered newest first, and `GET /operator/entities/{id}/versions/{version}` returns that exact revision. All require `Operator.Read`.
* `POST /operator/entities` requires `Operator.Write` and accepts `{expectedVersion,document}`. New entities use expected version 0 and revision 1. Updates submit the next revision and the latest observed version. Success returns `{id,version}`; invalid input is 400, missing/deleted updates 404 and conflicts 409.
* `POST /operator/entities/{id}/versions/{version}/activate` requires `Operator.Write`, selects an existing non-deleted revision and returns `{id,version}`. Invalid revisions return 400, missing/deleted revisions 404 and concurrent conflicts 409.
* `POST /operator/entities/{id}/delete` requires `Operator.Delete`; `/restore` and `/hard/delete` require `RawDatabase.Manage`. Success is 204 and a missing lifecycle state is 404. Permanent deletion requires a soft-deleted entity and returns 409 if any retained graph revision, including deleted graphs, or run references it. It removes all revisions and the active-version selection.

Without an explicit selection the latest revision is active. Activation persists separately; subsequent saves remain drafts. Soft deletion hides every revision and restore preserves the selection. Entity reads are non-cacheable. apply the Operator entity migration and the Core versioning migration before using these routes.

## Connections and secrets

These routes are non-cacheable and require the Operator migrations and
certificate-protected Data Protection. `POST /operator/secrets` requires
`Operator.Write`, accepts `{name,value,kind,generate,passphrase,owners}` (only
`name` is always required), and returns `{id,name,version,kind,publicKey,owners}`. Its
Location and `GET /operator/secrets` expose metadata only and require
`Operator.Write`. The value is encrypted and returned only by explicit
`POST /operator/secrets/{id}/value?version={version}`, which requires both
`Operator.Read` and `OperatorFixtureSecrets.Read`. A stale version returns 409.
For `kind: "rsa"`, `generate: true` creates a key, or `value` supplies a
private key with an optional import `passphrase`. Owners are `{kind,id}` entries
of kind `user` or `role`; an empty list permits all authorized users. Search
available owners with `GET /operator/secrets/owners?search=...`.
`PUT /operator/secrets/{id}` requires `Operator.Write` and an existing owner;
it accepts `{expectedVersion,value,generate,passphrase,owners}`. A null value,
false `generate`, and null passphrase preserve the credential while updating
owners. Changes increment the secret version; stale versions return 409, and
old credential values are not retained. The secret version is independent of
the entity revision. Connection references remain unchanged.

The reveal grant controls explicit reveal, not use in graphs. The execution
identity must satisfy ownership, including for scheduled service accounts.
Trusted `Operator.Write` users can send accessible secrets in HTTP requests.
Delete the
associated fixture through entity lifecycle routes; a referenced secret cannot
be permanently deleted until its connections are removed.

`GET /operator/connections` requires `Operator.Read`. `PUT
/operator/connections/{id}` requires `Operator.Write` and accepts `{name,
account,user,warehouse,database,schema,role,authentication,secretId,
passphraseSecretId}`. `ExternalBrowser` uses null for both secret IDs; other
methods require a secret, and the optional passphrase is supported only for
`KeyPair`. Browser authentication is interactive on the Operator server.
`DELETE /operator/connections/{id}` requires `Operator.Delete` and returns 204
or 404. Removing a connection makes graphs that reference it fail until updated.

## Dataset records

Apply the Operator database migrations and configure certificate-protected Data
Protection as described in [dataset storage](./operator-data-storage-1.0.0.md).
The module kill switch applies to these routes. Responses are `no-store`.

* `GET /operator/data-models/{model}/records?page=1&pageSize=10` requires
  `Operator.Read`. It returns `{records:{total,page,pageCount,pageSize,items}}`,
  listing latest active record revisions as `{id,version,modelVersion}`.
  `deleted=true` lists deleted identities and also requires `RawDatabase.Manage`.
* `GET /operator/data-models/{model}/records/{id}/versions` requires
  `Operator.Read` and returns `{versions:[{id,version,modelVersion},...]}` in
  descending version order.
* `GET /operator/data-models/{model}/records/{id}/versions/{version}` requires
  `Operator.Read` and returns `{id,version,modelId,modelVersion,values}` for an
  active exact revision. Values are typed Operator values.
* `POST /operator/data-models/{model}/versions/{version}/records` requires
  `Operator.Write` and accepts `{expectedVersion,expectedKey,values}`. To create,
  use expected version 0 and omit the key or set it to null. To revise, provide
  the observed record key and latest version. The supplied model revision must
  exist and its fields and composite identifiers must validate. Success is 200
  with `{id,version,changed}`; unchanged values retain the existing record and
  its original model revision. Changing identifiers is a conflict for updates;
  create a new identity instead. A retained deleted identity cannot be recreated.
  Invalid input returns 400, an unavailable model 404 and concurrent or identity
  conflicts 409. Retry with newly observed data rather than overwriting silently.
* `POST /operator/data-models/{model}/records/{id}/delete` requires
  `Operator.Delete`; `/restore` and `/hard/delete` require
  `RawDatabase.Manage`. Success is 204, a missing lifecycle state is 404, and
  permanent deletion requires a soft-deleted record (otherwise 409).


## Reports

* `GET /operator/reports?page=1&pageSize=10` requires `Operator.Read` and
  returns `{reports:{total,page,pageCount,pageSize,items}}`. Each item identifies
  the latest protected root-run revision, graph revision, name, status, stage,
  and run clock.
* `GET /operator/reports/{id}` requires `Operator.Read` and returns
  `{root:{run,graph},children:[{run,graph},...]}` for an active protected root
  run. Child scopes include the root ID and complete invocation path. Graphs
  are reconstructed from the graph and entity revisions pinned by the run.
  A child ID or unavailable root returns 404.

Responses are `no-store` and may include sensitive inputs, outputs, classification and graph values. Missing or unreadable protected data fails the request. Optional retention in `operator.json` removes eligible expired run groups atomically; report reads do not delete data.
