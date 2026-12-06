# Operator HTTP executor

`operator.http.request` is an outbound integration capability. It requires `Operator.Write`, has side effects and is never automatically retry-safe. Inputs are `url` and uppercase `method` text, plus optional UTF-8 `body` text (not permitted for GET or HEAD), `contentType`, `requestHeaders` (an Operator object with text values) and `authorization` (an `OperatorSecretReference`). Outputs are numeric `status`, `headers` as an object of text lists, and `body` as plain text decoded with the response charset (UTF-8 when none is given). Non-success status codes, including redirects, are returned normally. No redirects are followed.

No destination configuration is required. HTTP and HTTPS URLs can reach any network address available to the host, including loopback, private services and cloud metadata endpoints. Grant `Operator.Write` only to trusted users and restrict host network access outside the application as appropriate. Existing `Destinations` settings no longer restrict requests and should be removed. The optional `Operator:Http` section in `operator.json` sets resource limits:

```json
{
  "Operator": {
    "Http": {
      "TimeoutMilliseconds": 30000,
      "MaximumResponseBytes": 1048576,
      "MaximumRequestBytes": 1048576,
      "MaximumResponseHeadersKilobytes": 32,
      "MaximumRequestHeaders": 32,
      "MaximumRequestHeaderBytes": 16384,
      "MaximumRequestHeaderValueBytes": 4096,
      "MaximumAuthorizationBytes": 4096
    }
  }
}
```

Methods are GET, HEAD, POST, PUT, PATCH and DELETE. Header values must be printable ASCII and names ASCII letters/digits/hyphens; CR/LF, controls, duplicate names differing only by case, reserved headers, and every `Content-*` header are rejected. Reserved headers include Host, Authorization, Proxy-Authorization, Proxy-Connection, Cookie/Cookie2, Connection, Transfer-Encoding, TE, Trailer, Upgrade, Expect and Keep-Alive. Use `contentType` rather than a raw content header. Header count, individual value bytes and aggregate name/value bytes (including framing) have independent configurable limits. Ordinary headers are not secret storage.

The count and aggregate budgets also include supplied content type and resolved Authorization; the authorization value has its own byte limit. Transport-generated headers such as Host and Content-Length are not user-controlled.

Authorization requires HTTPS and an Operator secret fixture containing the complete Authorization value, for example `Bearer <token>` or `Basic <encoded-credentials>`. Missing secrets, invalid UTF-8, controls, non-ASCII, incomplete values and oversized values fail before sending. No secret contents are added to inputs, outputs or diagnostics. Direct echoes of the authorization value or parameter in the returned body or retained headers fail without producing outputs; transformed or encoded echoes cannot generally be detected. A user authorized to run graphs can send a secret to any HTTPS destination: restrict access to trusted users and do not record HTTP headers through host telemetry.

The transport disables proxies, cookies, default credentials, redirects and automatic decompression. Client certificates are not supported. Response headers are restricted to content-type, content-length, cache-control, etag, last-modified and date; Set-Cookie, Location and other headers are omitted. Size limits apply to encoded response bytes and UTF-8 request bytes, not decoded text length. The timeout covers secret resolution, DNS, connection, response and body reading. Configuration errors and transport failures are sanitized; caller cancellation propagates.

The URL, body and returned data are operator values, not secret storage: do not put credentials in URLs or bodies. Destinations receive the supplied data; response bodies and permitted response headers can contain confidential data and are exposed to the authorized workflow and any workflow persistence or telemetry. Configure application telemetry to avoid recording sensitive URLs. This capability does not inspect or redact arbitrary content.

## Host integration

The web host registers the executor, protected secret store and `Operator:Http` settings. The executor reads the current limits on each invocation. Capability discovery hides it for invalid settings or options binding failures.

Run `OperatorHttpTests` for validation without external network access; tests use fake handlers and a loopback server.
