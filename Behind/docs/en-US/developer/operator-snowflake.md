# Operator Snowflake

The standard Operator host registers the Snowflake query capability and its protected
secret store. No external secret service or configured query bindings are needed.
Certificate-protected Data Protection must be set up and its certificate and key
ring backed up together.

For credential-based authentication, create a secret fixture in the **Secrets**
tab containing the credential.
RSA fixtures can generate a 2048-bit key or import a private key, including an
encrypted key with its passphrase. The public key is displayed as metadata.
Use the file picker for multiline private keys. In **Connections**, choose
**New connection**, select **Snowflake**, and provide
the account identifier, user, read-only role, optional warehouse, database and
schema, authentication type, and credential fixture. `ExternalBrowser` needs no
secret. Key-pair authentication
also accepts an optional passphrase fixture. Secrets are encrypted in the database
and ordinary responses contain only metadata. A writer with `OperatorFixtureSecrets.Read`
can explicitly reveal a read-only value in the UI. Edit the fixture to rotate
its value in place; connections keep their reference. Owner changes and rotation
increment the credential version, and old values are not retained.

An empty owner list allows any authorized user to use the fixture. Otherwise,
only listed users or members of listed roles can use or manage it. Enabled
service accounts may be owners or role members for scheduled runs. The execution
identity must have access to every secret used by the graph.

Add **Snowflake query** to a graph, select the connection, and enter SQL directly.
Optional `parameters` are an object; `{{name}}` placeholders are bound as driver
parameters. Missing or unused parameters are rejected. Saving a connection does
not test it; credential, network, and role errors appear when a graph runs.

`ExternalBrowser` opens the Snowflake sign-in browser on the **Operator server**,
not on the user's remote device. The server needs a local interactive graphical
session and browser launcher (`xdg-open` on Linux or `open` on macOS). Each
execution opens a fresh connection with credential caching disabled, so sign-in
may be required each time. This method is not suitable for unattended or headless
runs. Sign-in must complete within the configured Snowflake timeout.

The connector accepts read-style SQL only, uses TLS, disables secondary roles and
verifies the selected role. The Snowflake role must itself have least-privilege
read-only grants. Time, result size, rows, columns, parameters and query length
are bounded by `OperatorExecution:Snowflake` settings. Query and credential text
are not included in validation errors. Snowflake NULL and complex values are not
supported; date/time values are returned as text.

Graph execution requires current `Operator.Write` permission. A user with that
permission can send accessible secrets to HTTPS destinations using HTTP nodes; grant it only
to trusted users. The focused tests use fake connections, not a live Snowflake account.
