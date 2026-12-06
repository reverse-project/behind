# Operator

The API also supports validation of unsaved graph maps through
`POST /operator/graph-maps/validate`. It does not save or run the map; it
checks active reusable entities, pinned child revisions and the caller's
currently available capabilities. See [API 1.0.0](../specs/operator-api-1.0.0.md).

Open **Administration > Operator** (`#/manage/operator`). The standard web
host must have its database migrations applied and the Operator module enabled.

| Action | Grant |
|---|---|
| List and open graphs | `Operator.Read` |
| Create, edit, validate and run | `Operator.Write` and `Operator.Read` |
| Delete | `Operator.Delete` |
| List, restore and permanently delete deleted graphs | `RawDatabase.Manage` and `Operator.Read` |

Choose **New graph** to start. The canvas palette lists available capabilities
by category, including generators and transformers. Selecting one adds a draft
entity to the graph. The resource button adds an empty text fixture. New entities
are saved with the graph; discarding the graph or removing an entity before saving
does not create it. Existing reusable entities
can also be added from the palette. **Graph interface (optional)** contains
ports for passing values into or out of the whole graph. Required capability inputs may still need
values or connections before validation succeeds. A graph stores references and
local wiring, not copies of definitions.
An unavailable provider's nodes are hidden from the palette. Availability is
checked before execution and again before each affected node; if it is lost
during a run, the affected scope fails and earlier side effects are not undone.

The **Canvas** is the visual editor. Search the palette and click or drag a reusable node, fixture or port from
the palette, drag nodes to move them, and drag an output port to a highlighted
compatible input. Replacing a binding requires confirmation; visible connections
that would create a cycle are refused.
Select a connection and press Delete to remove a node or subgraph input binding.
Select a canvas node and press Delete or use **Delete selected** to remove its
placement from the graph; references to it may need updating.
Graph output bindings can be changed in their inspector. Drag the background to
pan, use the wheel or zoom buttons to zoom, and use **Fit graph** to reset the
view. Select a node, fixture, port or trigger to edit its reusable definition
in the right-hand inspector. Under **Values and connections**, choose a compatible
fixture or another entity's output and select **Connect**; no graph port or
dragging is needed. For an existing reusable entity, Save creates an entity revision; load and activate
a revision to change the active definition used by graphs. The canvas previews
the active revision, not an inactive draft. Graph-local settings affect only
the selected placement. New entity edits stay in the graph draft until it is saved.
Switching selections asks before discarding unsaved edits to existing entities. Positions are saved with the graph and
shared with other users. In the inspector, set a literal for an input or connect
it on the canvas. Node input bindings override the reusable node's defaults.
The inspector header shows the selected item's type and offers delete and close
buttons. Each input is a card: a blue edge marks a connection, green a set
value and amber a missing required value. The reusable definition is under
**Definition and defaults**.

To make an HTTP request, add **HTTP request**, then set or connect its `url` and
`method` values. No destination list is required. The node returns `status`,
`headers` and `body`; the body is plain text decoded with the response charset
(UTF-8 when none is given). Requests can reach internal services as well as
external hosts, so grant `Operator.Write` only to trusted users and restrict
network access outside the application where necessary.

**Calculate** observes cancellation while parsing expressions, expanding list
parameters and converting aggregate inputs, as well as during evaluation.

To encode or decode text, add **Convert** and choose a `format` (`base64`,
`base64url`, `hex`, `url`, `form-url`, `html` or `json-string`) and a `direction`
(`encode` or `decode`). Connect `value` for one text or `values` for a text list.

To make classification records from text, use **String** with `operation` set
to `split`, supply a `separator`, and connect its `texts` output to **Text
records**. Set `field` to a nonblank record field name without dots (default `value`) and
use that name in the classification matching keys and predicates. Matching keys
must be unique; splitting does not remove duplicates.

**Get list item** selects a zero-based `index` from either a `value` list or a
`texts` text list. **Get object field** selects a case-sensitive `field` from an
object in `value`. Each returns only the output matching the selected type
(`text`, `texts`, `secret`, `number`, `boolean`, `date`, `time`, `dateTime`,
`list` or `object`); `secret` is a reference, not a resolved secret.
Missing fields and invalid or out-of-range indices fail the node.
**Find record** selects an object from a `value` list whose text `field` equals
`match`, using case-sensitive comparisons. Records without the field are
skipped; non-object records, non-text matching fields, no matches or multiple
matches fail. The `object` output can be passed to **Get object field**, for
example to retrieve an `id` from a file-list result. Collection scans and
selected values are subject to configured item, text and structured-depth limits.

**Read unlocalized site version** takes a site GUID in `id` and a positive
integer `version`. Its `result` object contains `id`, `version`, `title`, `slug`
and `content`. It requires Operator and Site read grants and checks age
restrictions for the run identity. Localized, inaccessible or missing versions
fail the node; the result is subject to the configured text limit.

**Add list item** creates a list or appends to an optional `source` list.
**Add object field** creates an object or adds a `field` to an optional `source`
object. Supply exactly one typed item input (`text`, `texts`, `secret`, `number`,
`boolean`, `date`, `time`, `dateTime`, `list` or `object`) and connect the
`list` or `object` output to the next node. Existing inputs are not modified;
duplicate field names are rejected case-sensitively. Secret inputs remain
references, not resolved values. The same item, text and depth limits apply.

**Parse CSV** and **Parse TSV** use CsvHelper to read text from `value`, including quoted
fields, escaped quotes and embedded line breaks. Set `header` to true to use
the first row as field names, or supply a `columns` text list instead. Without
either, each row is a list of text values; with names, each row is an object
usable in classification. Rows must have consistent column counts and names
must be nonblank and unique. Once the parser has read a row, the cell limit is
checked before its fields are materialized; an over-limit row may therefore
report a resource error before a malformed-field error. **Parse fixed-length records** uses a `widths`
list of positive integers, measured in UTF-16 code units, and optional `columns`.
Each line must exactly match the total width, and field boundaries cannot split
a Unicode surrogate pair. All parsed values remain text; the configured text
and item limits apply.

**Parse HTML** parses a document as HTML5 and returns its `html` root as an
object with `name`, optional `namespace`, `attributes` (a list of `name`/`value` objects), and ordered
`children` (element objects, text values, or objects containing `comment`).
Template contents are included. HTML error recovery can insert or rearrange
elements, including `html`, `head`, and `body`; the doctype and comments outside
the root are not included. Scripts are not executed and external resources are
not fetched. This is a parser, not a sanitizer: its output may contain unsafe
HTML data. The configured text length, structured depth and item limits apply;
the item limit also bounds parsing tokens. Depth and tree-item limits are checked
after AngleSharp builds the DOM; conversion checks the item budget before
queuing children.

The **JSON utility** and **XML utility** nodes select an operation with the
`function` input: `validate`, `validate-schema`, `parse`, `minify`, or
`beautify`. XML also supports `validate-dtd` and `validate-standalone-dtd`.
Provide `schema` or `dtd` when the selected validator requires it. Validation
returns `valid`, formatting returns `result`, and parsing returns `object`
for XML or the matching typed output for JSON. Only the output for the
selected function is produced.

The **Compression utility** and **Decompression utility** select `zip`, `tar`,
`gzip`, `tar-gz`, `xz`, or `tar-xz` with `format`. For compression, ZIP, TAR,
TAR.GZ and TAR.XZ take `entries`; GZIP and XZ take base64 `value`. Compression
returns base64 `result`. Decompression takes base64 `value` and returns
`entries` for archive formats or base64 `result` for GZIP and XZ. The older
individual capabilities remain available to existing graphs and reusable
entities.

**Validate JSON syntax** returns a boolean. **Parse JSON** returns one of its
`object`, `list`, `text`, `number`, or `boolean` outputs according to the root
value. Parsing rejects nulls, duplicate object names, and numbers that cannot
be represented exactly as Operator decimal numbers. **Minify JSON** and
**Beautify JSON** retain JSON values, including nulls. Structured-data depth
is limited by `OperatorExecution:MaximumStructuredDataDepth` in `operator.json`.
**Validate JSON with schema** accepts a draft 2020-12 `schema` and returns
whether `value` matches. Invalid schemas fail explicitly. Acyclic local JSON
Pointer and anchor `$ref` references are supported. `pattern` and
`patternProperties` support bounded patterns with literals, character classes,
`.` and anchors, with `\d`, `\s`, `\w`, their uppercase complements and escaped
punctuation; `\b` and `\B` word boundaries are also supported. A pattern
may contain one `*`, `+`, `?`, `{n}`, `{n,}` or `{n,m}` quantifier. An
unanchored repetition followed by more pattern text uses a conservative
quadratic work estimate and can reach the work limit sooner. Explicit counts must not exceed
`OperatorExecution:MaximumTextCharacters`. Fixed-width alternatives using `|`
are supported when the pattern contains no quantifier. Other quantifiers,
groups, combinations of alternation and repetition, and backreferences are rejected.
External, cyclic, dynamic and recursive references and nested `$id` are not
supported; no external schemas are fetched.
`format` remains an annotation as in the draft's default vocabulary. Evaluation
uses an estimated-work limit configured by `OperatorExecution:MaximumJsonSchemaEvaluations`;
patterns are also limited by `OperatorExecution:MaximumRegexPatternCharacters`.
The JSON Schema library uses its own five-second pattern-match timeout;
`OperatorExecution:RegexTimeoutMilliseconds` does not configure that timeout.

The YAML syntax validator and formatter accept document streams. **Parse YAML**
requires one document and returns an `object`, `list`, `text`, `number`, or
`boolean` output. Parsing rejects nulls, non-text keys, duplicate keys, merge
keys, unsupported tags, cyclic aliases and numbers that cannot be represented
exactly. Formatting preserves aliases and document values but not comments.
Text, item and structured-data depth limits also apply to YAML.

**Validate XML syntax**, **Validate XML with DTD**, and **Validate XML with
XSD** return booleans. The DTD validator uses the document's internal DTD, or
an optional `dtd` input containing internal-subset declarations; a supplied
DTD cannot be combined with a document DOCTYPE or contain `]>`.
**Validate XML with standalone DTD** instead accepts a required `dtd` containing
an external-subset document, including conditional sections and an optional text
declaration. The XML must not have a DOCTYPE. The `dtd` input is already
decoded text, so its encoding declaration does not transcode it.
External entities, other DTDs and XSD imports/includes are never loaded. Invalid or external
schemas fail explicitly. XSD pattern facets support ASCII letters, digits,
spaces, underscores, hyphens, alternatives, wildcards, negated character
classes and simple character classes, with at most one `*`, `+` or `?` at the
end, plus `{n}`, `{n,}` and `{n,m}` counted repetitions. Counted values must
not exceed `OperatorExecution:MaximumTextCharacters`. The `\d`, `\D`, `\s`,
`\S`, `\w`, `\W`, `\i`, `\I`, `\c` and `\C` character-class escapes,
Unicode category and block escapes (`\p{...}` and `\P{...}`), `\n`, `\r`,
`\t` and escaped pattern punctuation are supported. Other pattern
constructs are rejected. Pattern length is limited
by `OperatorExecution:MaximumRegexPatternCharacters`; XSD validation uses the
`OperatorExecution:MaximumXmlSchemaEvaluations` estimated-work limit.

**Parse XML** returns the root element as an object with `name`, `attributes`
and ordered `children`; expanded names use `{namespace}local` notation.
Attributes are objects with `name` and `value`, while children include text,
element objects, comments and processing instructions. CDATA becomes text;
the document declaration and DOCTYPE are not included. **Minify XML** removes
whitespace-only text around child elements when there is no mixed text, except
under `xml:space="preserve"`; **Beautify XML** indents where possible.
Text, item and depth limits apply.

ZIP, TAR, TAR.GZ and TAR.XZ compression accepts a list of objects with `name` and
base64-encoded `data` fields; decompression returns the same structure.
**Add archive entry** creates a list from a relative `name` and base64 `data`,
or appends to an existing entry list supplied in `value`. Chain the node to
add multiple files, then connect `result` to an archive compression node.
It validates all entries and enforces the same name, data and size limits as
archive compression; it does not write files.
**Select archive entry** takes that list in `value` and an exact, case-sensitive
`name`, returning the entry's base64 data in `result`. A missing entry, duplicate
or unsafe name, malformed entry or invalid base64 fails the node. To parse a
UTF-8 text entry, connect its result to **Convert** with `format` set to
`base64` and `direction` to `decode`, then connect the result to a parser.
**Convert** preserves a UTF-8 BOM as a leading character; remove it if the
downstream parser should not see it.
GZIP and XZ compression and decompression use base64 text for both input and output.
Only regular files with unique, relative entry names are supported; links and
directories are rejected. GZIP and TAR.GZ decompression support concatenated
GZIP members, using .NET's GZipDecoder to validate each member and reject trailing
or incomplete data. ZIP entry checksums are verified with SharpZipLib.
Archives and their expanded data are bounded by the configured text and item
limits. `OperatorExecution:XzCompressionPreset` selects the XZ compression
preset from 0 to 9 (default 0); higher presets use more CPU and memory.
**Hash binary data** hashes the decoded bytes of a base64 `value`, including
binary file-read or decompression outputs. Its optional `algorithm` and
digest `encoding` use the same defaults and choices as **Hash**; the
configured text limit applies to input and output. Algorithms include MD5,
SHA1, SHA256, SHA384, SHA512 and host-supported SHA3-256/384/512; digest
encodings are `hex`, `hex-upper`, `base64` and `base64url`. MD5 and SHA1
are unsuitable for security-sensitive integrity checks.

**List graph files** and **List job files** return a `result` list of file
metadata (`id`, `version`, `name`, `contentType`, `length`) and the `total`
number of files. `page` and `pageSize` are positive integers; page size is
limited by `OperatorExecution:MaximumFileEntriesPerPage` and the list limit.
Graph files are scoped to the currently executing graph, including subgraphs;
job files belong to the root job across its subgraphs. Parent access is
checked during execution.

**Get graph file metadata** and **Get job file metadata** accept an `id` and
return the same metadata fields as a single `result` object; a missing file
fails the node. **Graph file exists** and **Job file exists** return a boolean
instead. Existence checks metadata only, not whether the stored bytes are
available. All four nodes use the same parent scope and `Operator.Read` grant.

**Read graph file** and **Read job file** accept a file `id` and return its
base64-encoded bytes in `result` and its `contentType`. They use the same
graph/root-job scope and live parent checks as listing, require `Operator.Read`,
and fail if the file or its content is unavailable. The encoded content and
content type together must fit `OperatorExecution:MaximumTextCharacters`. Node
outputs are retained in the protected run report, so readers of that report can
also see the file contents.
**Read graph file as text** and **Read job file as text** use the same scope,
permissions and outputs, but decode UTF-8 directly for text-processing nodes.
They remove an optional UTF-8 BOM and reject invalid UTF-8. Both the raw byte
count and the combined text and content-type character count must fit
`OperatorExecution:MaximumTextCharacters`; the content type does not select an encoding.

**Write graph file** and **Write job file** create a new scoped file from a
base64 `value`; the text variants write UTF-8 instead. Provide `name` and
`contentType`; the output `result` is the new file ID. Names are reduced to a
safe filename and media-type parameters are discarded. Input text, metadata and
file bytes are bounded by `OperatorExecution:MaximumTextCharacters`. These
execution-stage nodes require `Operator.Read` and `Operator.Write`, check the
live parent and are not automatically retryable: another execution creates
another file. Input values are retained in the protected run report. Files are
retained until individually deleted or their graph or root job is permanently deleted; orphaned
physical content is removed by the separately scheduled VFS cleanup.
File contents themselves are stored in the configured VFS directory, not in
the encrypted report.
**Uploads** lets authorized users choose a configured site and select multiple
files. One submission starts one run for the whole batch. Additional typed
inputs can be supplied as a JSON object; do not include the site's file input.
An administrator configures sites in **Settings > operator.json** as described in
[API 1.0.0](../specs/operator-api-1.0.0.md).

**Delete graph file** and **Delete job file** permanently remove the metadata
for an `id` in the current graph or root job and return `true` in `result`.
They require `Operator.Read`, `Operator.Write`, and `Operator.Delete`, check the
live parent, and fail if the file is absent or belongs to another scope. These
execution-stage nodes are not automatically retryable. Physical content is
removed later by the scheduled VFS cleanup; deletion cannot be restored.

**Timestamp** returns the run time as `text` (using `format`), `unix` seconds,
and typed UTC `dateTime`, `date` and `time` values.

Connections and secrets can be managed on their tabs inside the graph editor
without closing the graph draft. The Snowflake node also has a **Manage connections**
shortcut.

For Snowflake, create a secret fixture on the **Secrets** tab unless using
`ExternalBrowser`. On **Connections**,
choose **New connection**, select **Snowflake**, fill in its details and save.
Edit existing connections from the list. Then add **Snowflake query**, select
the connection and enter SQL. `ExternalBrowser` requires an interactive browser
on the Operator server, not the user's remote device, and is unsuitable for
unattended runs.
Secrets can be restricted to selected users or roles; an empty owner list allows
all authorized users. Edit a secret to rotate it without changing connections.
RSA fixtures can generate a key or import a private key. Revealing a value requires
`OperatorFixtureSecrets.Read` in addition to Operator read and write access.
Use `{{name}}` for values supplied in the optional `parameters` object. See the
[Snowflake guide](../developer/operator-snowflake.md).

**Trigger metadata** does not start graphs or listen for events. Manual runs
and schedules are configured separately; event sources such as mail readers
are not implemented.

The **Entities** tab lists nodes, fixtures, graph inputs and outputs, subgraphs,
and triggers; select one to edit its reusable definition and graph-local fields. Graph settings include
dependencies and classification. Advanced entity references use IDs and port
names. Deleting an entity can leave references to it that need updating; validate
the graph after editing. Secret values contain a provider and key reference, not
the secret itself.
Numeric values and revision numbers retain their full precision when saved.

Choose **Add as subgraph** beside a saved graph to add its active revision and
its transitive children. That graph revision remains pinned; entity references
within it still follow their active versions. Remove invocations in the entity fields.

**Validate** checks capabilities, types and dependencies without running the
graph. **Save** persists a draft even when it is not executable. Saving an
existing graph uses the latest version observed when it was opened; on a conflict
the editor keeps your changes, so copy any needed values before reopening it.
Opening another graph, starting a new graph, or using the editor's back or
cancel controls asks before discarding changes.

The graph version selector loads saved revisions; **Activate** makes the
displayed unchanged revision active. Opening a graph loads its active version.
After explicit activation, saving a new version does not activate it. Older
graphs without an explicit selection use their latest revision as active. A
schedule or subgraph pins the active graph revision at the time it is selected.
Each run resolves the active versions of its reusable entities and records those
versions with the run. The editor loads entity versions on opening; reopen the
page to refresh its preview after another user changes an active version.

**Run** executes the saved revision, not unsaved edits. Provide required inputs
and select **Execute**; the graph can perform external actions. The displayed
run summary contains statuses and diagnostic codes, not input or output values.
New manual and scheduled runs require certificate-protected Data Protection;
without it they fail before execution. Existing plaintext snapshots are not
rewritten. Administrators must back up the shared key ring and certificate.

To schedule a graph, enable service users and configure `OperatorSchedule:ServiceUserId`
in `operator.json` to an enabled service user's ID. Give that account
`Operator.Write` and the grants required by the graph's capabilities. In
**Schedules**, choose **Execute Operator graph**, select a saved revision and
provide graph inputs as a typed JSON object, for example
`{"message":{"kind":"text","value":"hello"}}`. The schedule stays pinned to
that revision; saving a newer revision does not change it. The scheduler checks
the service account and its current grants on every run. Do not put credentials
in schedule inputs.

**Delete** hides a graph. Developers can show deleted graphs and restore or
permanently delete them. Permanent deletion is blocked while retained parent
graphs or runs reference the graph.

## Reusable entities

In the canvas palette, choose **New data model** under **Datasets**. This adds a
write node and opens its model in the inspector. Name it, add typed fields and
select one or more identifier fields. Save in the entity editor to update the
node's ports, then connect or set the required values. The new model is saved
with the graph, not before. Select a dataset node to edit its model; saved model
revisions have history and activation like other reusable entities.

Use the trash button next to a data model in the palette to delete it. Its
nodes are removed from the current graph; stored records are kept. An unsaved
new model is simply discarded. Users who may list deleted items can turn on
**Show deleted data models** and select **Restore** to bring a model back.
Permanent deletion is available from **Reusable entities**.

Choose **Read record** or **Write record** under a dataset to add another node.
Connect its typed ports:
reads require all identifier fields; writes require all mandatory fields.
Reads fail if no record exists or its values are incompatible with the selected
model revision. Writes create or update the matching record. Both operations
use the active model revision selected at the beginning of each run.

Select a saved dataset node, or open its model in **Reusable entities**, to
manage its dataset records.
Create a record using the typed controls, or use advanced JSON for nested
objects and lists. Save schema changes before editing records. Record history
shows the original model version; load that model version before editing a
record that uses a different schema. Updates use the observed record version:
on conflict, copy your changes before reopening it. Identifiers cannot be
changed in place. Unchanged values do not create a revision. `Operator.Read`
is needed to view records, `Operator.Write` to save and `Operator.Delete` to
delete; `RawDatabase.Manage` permits listing, restoring and permanently deleting
deleted records. A model cannot be permanently deleted while it retains records.

## Job reports

Choose **Job reports** from the Operator editor to browse protected root runs
and their invocation scopes. The data explorer shows captured typed values,
structural containment and connections whose captured endpoints match the graph
wiring. These matches do not prove runtime provenance. Search and select items
or connections to inspect them; the graph supports pan, zoom and keyboard
navigation. Classification and graph definitions are shown separately.
Reports can contain sensitive data and require `Operator.Read`. Older v2
snapshots can lack captured inputs and outputs, and plaintext and v1 snapshots
are excluded. Administrators may enable automatic retention in `operator.json`:
set `OperatorReportRetention.RetentionDays` to a positive number (zero disables
it), and `MaxGroupsPerSweep` to the maximum number of run groups per hourly
sweep. Eligible expired protected groups are permanently deleted together;
running roots or children and groups containing legacy/plaintext revisions are
preserved. The age is based on the audited creation time, not the run's supplied
clock.

## Entity revision management

Choose **Reusable entities** to manage independently stored node, fixture, port,
and trigger definitions. Select a registered, authorized capability for a node
and edit its typed input defaults. Fixtures have text and text-list editors;
other stored values remain available in advanced JSON. Trigger parameters also
use typed JSON. Save creates a revision using the version you opened. On a conflict,
copy your edits before reopening the latest revision. The history selector loads
saved revisions; historical revisions are read-only. The latest and active
versions are shown separately. Select and load a revision, then choose
**Activate** to make it active. If no version was selected, the latest is active;
subsequent saves do not change an explicit selection. Delete hides all revisions;
a developer can show deleted entities, restore them, or permanently delete
them. Permanent deletion removes every revision and is blocked if any retained
graph revision (including a deleted graph) or run references the entity.
