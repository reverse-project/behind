# Protected Operator dataset storage 1.0.0

The [schema](../../schemas/operator-data-storage-1.0.0.schema.json) describes the
encrypted key and record columns. `operator-data-key:v1:` and
`operator-data-record:v1:` are followed by standard Base64-encoded ASP.NET Data
Protection ciphertext. A record encrypts a JSON object whose properties are
field names and whose values use the typed Operator graph value format.

Each data-model identity has one randomly generated 32-byte HMAC key. Its
protected value is stored once in `OperatorDataKeys`, bound to the model key.
All hosts sharing the database must use the same certificate-protected Data
Protection application name, key ring and certificate. Back up the key ring
and certificate together. A lost or unreadable key fails access rather than
creating a replacement. Keys are not automatically rotated or reindexed.

`OperatorDataRecords` stores immutable revisions with their exact model
revision, keyed identity and data fingerprints, and encrypted values. Identity
uses the model key and all identifier field names, types and values. Data
fingerprints cover present typed fields, including non-identifiers. Ordering of
object fields is canonical, while list ordering is significant. Equivalent
data does not create a revision even if the model revision changes; the prior
record remains associated with its original schema. Changed identifier fields
create a distinct identity. Values are authenticated against the record and
model revisions and verified against both fingerprints before use. A unique
index and serializable transaction prevent duplicate concurrent identities;
conflicting writes must be retried by the caller.

Deleted record identities cannot be recreated while retained revisions exist.
A model with retained records cannot be permanently deleted; its key is removed
when the empty model is permanently deleted. Raw tables are read-only and
protected values and fingerprints are sensitive. Apply the Operator database
migrations before using these tables. Record-management routes are described
in [API 1.0.0](./operator-api-1.0.0.md). Graph dataset nodes and report views
are not yet provided.
