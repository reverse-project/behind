# Protected Operator run storage 1.0.0

The [schema](../../schemas/operator-run-storage-1.0.0.schema.json) describes
`operator-run:v1:` followed by Base64-encoded ASP.NET Data Protection
ciphertext. The protected payload binds the run and graph identities and
revisions. It includes the root inputs, resolved node inputs, outputs, and
scope relationships. Missing values are not inferred.

The host must configure certificate-protected Data Protection. All hosts using
the database must share its application name, key ring and certificate. Back
up the key ring and certificate together; missing keys cannot recover data.
New manual and scheduled runs fail before execution if protection is unavailable.
Terminal-save failure is explicit and can leave a running revision.

Only this format is supported. Older protected or plaintext snapshots are not
migrated or read. Stop old hosts and discard their Operator data before using
this first-release format.
