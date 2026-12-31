# 009 · Saved desktop environments

[User guide](../../desktop/Connect.md) · [Build instructions](../../desktop/README.md) · [Desktop workflow](../../.github/workflows/desktop.yml)

## Outcome

A user can save multiple commercial Dataverse Online environments once, reuse the list in WPF, Avalonia and Electron on the same Windows PC, and switch without retyping a connection string. A separate choice enables protected sign-in reuse. Microsoft authentication challenges and Dataverse authorization continue to apply.

This supersedes the single-environment limit and the credential retention choices in [008](../008-connection-strings/spec.md). The same origin restrictions, tenant discovery, verification, read-only access and local trial isolation apply.

## Acceptance criteria

| Scenario | Required result | Verification |
| --- | --- | --- |
| Add and restart | Saved entries are available in all three apps for the Windows user. No auto-connect, customer defaults, fixture or stored connection string. | EnvironmentStoreTests, renderer and package startup |
| Duplicate names | Distinguish hosts, sign-in methods and client IDs. Search longer lists. The same verified target and client update one entry. | Renderer and identity tests |
| Microsoft account | Opt in on review or through sign-in options. Try silent acquisition for exactly one verified account. Require interactive sign-in when Microsoft demands it. Explicit account selection bypasses the cache. | MicrosoftSignInTests, identity tests |
| Application user | Optional persistence for client secrets, installed certificate references and PFX private keys. Ask in Windows before reuse. Verify the caller again. | Identity and session tests |
| Switch | Validate the opaque environment ID and current scope. A successful switch creates a new workspace. A canceled, stale, failed or denied switch keeps the former workspace intact. | DesktopSessionCatalogTests and renderer tests |
| Forget, sign out or remove | Forget one sign-in or delete one environment, preserving unrelated entries. Explicit sign-out clears its Microsoft cache and retains separately remembered application credentials. Expiry closes the session. | Identity and session tests |
| Concurrent updates | Serialize writes, preserve independent changes, reject late completion after removal or credential replacement, and leave unreadable data untouched. | EnvironmentStoreTests |
| Isolated modes | Session-only setup never persists a new entry. Managed and smoke launches stay outside the catalog. Explicit Debug trial storage stays private. | Host, session and policy tests |

## Design

- DesktopHost supplies a shared release directory. Each host retains separate WebView or Chromium state and its own in-memory workspace. On first upgrade import verified single slots into one catalog before deleting migrated slots. Prefer the initiating host for duplicates. Once a catalog exists, never automatically import a leftover slot.
- One row corresponds to a canonical origin, resource tenant, organization, authentication type and client ID. Use a random ID and a revision to detect concurrent changes. Only public summaries and opaque IDs cross the renderer bridge. Keep sign-in material inside the native host.
- Protect the catalog for the current Windows user with DPAPI. Independently bind sign-in bytes to the verified environment and client, including the verified Dataverse caller inside the protected value. Hold a cross-process file lock only during disk operations. Stage the encrypted catalog and replace it atomically. Reject malformed or oversized files.
- A saved switch requests `connect` with `method=saved`, `environmentId`, `live=true`, `remember=false` and the active scope when connected. Explicit methods may also specify an environment ID for credential replacement. Validate both the request and persisted target. Recheck the revision, expiry and generation before committing.
- Microsoft sign-in serializes the MSAL V3 cache in memory, reuses a single matching account, and falls back to a clean interactive client when needed. For a different caller, choose explicit sign-in. Always verify the tenant, organization, URL, caller and trace-read permission before accepting access.
- Removing or forgetting an inactive entry preserves the current investigation. Removing it in one app prevents future reconnects elsewhere. Previously issued sessions in other running apps expire independently. No change is made to Entra or Dataverse.

## Release verification

Run both desktop .NET suites in Debug and Release, the Dataverse transport suite, renderer and Electron policy tests. Package all three release hosts, check disconnected startup and verify that the archives contain no user settings, catalog, sign-in data or local trial files. For live acceptance use authorized targets only, opt into saved sign-in, switch between two organizations, reopen in a second app and verify that prior trace details cannot be reused. Record live testing separately from isolated test results.
