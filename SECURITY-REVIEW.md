# Behind.Web security review

## Review comparison

| Review | Date | Commit | Result |
|---|---|---|---|
| Old review | 2026-11-13 | `a397bba445dc6b95020e1458c01fb0a834e6b453` | 1 HIGH finding |
| New review | 2027-01-01 | `2f153257f0493e3f7868784225bc7643f6595030` | **No unresolved vulnerabilities** |

| Old review | New review |
|---|---|
| Host-header poisoning could affect authentication email links when `Frontend:Url` was unset. | `Frontend:Url` is now required and validated before credential-bearing or confirmation links are generated. |
| **Status:** 1 unresolved HIGH finding. | **Status:** Finding resolved; no exploitable vulnerabilities found in the reviewed changes. |

## Findings

| # | Severity | File | Lines | Vulnerability | Status | Confidence |
|---|----------|------|-------|---------------|--------|------------|
| 1 | 🟠 HIGH | [SignInEndpoints.cs](Behind/src/Core/Behind.Core.WebApi/Endpoints/SignInEndpoints.cs#L121) | 121-125 | Host-header poisoning of authentication emails when `Frontend:Url` is unset | **Resolved** | 9/10 |

The previous fallback used request Host and scheme data. The current implementation
requires a validated absolute HTTP(S) `Frontend:Url` and rejects link generation
when it is missing or invalid:

- [SignInEndpoints.cs](Behind/src/Core/Behind.Core.WebApi/Endpoints/SignInEndpoints.cs#L121)
- [FrontendLinkExtensions.cs](Behind/src/Core/Behind.Core.WebApi/FrontendLinkExtensions.cs#L13)
- [AddressConfirmationExtensions.cs](Behind/src/Core/Behind.Core.WebApi/Endpoints/AddressConfirmationExtensions.cs#L24)

## Current review

No exploitable vulnerabilities were identified in the reviewed changes.

The working tree was clean. The review covered the working-tree diff against
`github/master`, including configuration, settings, telemetry, and publishing
code, with checks for injection, unsafe deserialization, access control, SSRF,
secret exposure, and supply-chain risks.
