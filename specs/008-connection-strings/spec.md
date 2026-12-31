# 008 · Desktop connection strings and local test isolation

[User guide](../../desktop/Connect.md) · [Build and test](../../desktop/README.md) · [Desktop CI](../../.github/workflows/desktop.yml)

[009 · Saved environments](../009-saved-environments/spec.md) supersedes the single-slot storage, credential retention and switching requirements below.

## Outcome

A Windows user can connect any of the three desktop hosts to a supported commercial Dataverse environment without changing files, knowing the organization ID in advance or installing the Studio web app. This supersedes the setup, persistence and distribution sections of [007](../007-live-desktop/spec.md). Existing read-only scopes, correlation, masked detail and investigation link rules remain in force.

## Acceptance criteria

| ID | Scenario | Required behavior | Verification |
| --- | --- | --- | --- |
| CON-01 | Fresh release, existing trial settings or unrelated legacy variables | Open disconnected with examples and a setup action. Never suggest a test tenant, connect automatically or load legacy files. | HostTests, EnvironmentStoreTests and real startup check |
| CON-02 | User selects setup | Native masked dialog accepts a one-line string or an HTTPS URL with a separate GUID. Display the parsed target, application, sign-in method, access choice and persistence before sending any network request. | ConnectionInputTests and interactive review |
| CON-03 | Missing optional IDs | Discover the resource tenant from an unauthenticated Web API challenge. Verify the organization and caller before reading trace metadata. A supplied tenant or organization must match. | ResourceTenantTests and DesktopIdentityTests |
| CON-04 | Cross-tenant Microsoft sign-in or application user | Authenticate against the resource tenant. Accept Windows broker, system browser, secret, Windows certificate or password-protected PFX. Require the corresponding approved application ID. | Native identity tests and read-only acceptance |
| CON-05 | Temporary access, cancellation, expired session, stale scope or failed switch | Commit only a verified, unexpired result for the current generation. Failure preserves the former workspace. Success clears old rows and links. Temporary sign-out restores the saved profile. | DesktopSessionTests and EnvironmentStoreTests |
| CON-06 | Save, replace or remove | One verified environment per user per host. Default to metadata. Store public fields only. Separate opt-in protects an application credential with Windows DPAPI. Removing or changing the target retires its credential. | EnvironmentStoreTests and renderer tests |
| CON-07 | Invalid input or untrusted renderer | Reject unsafe origins, duplicate aliases, incompatible methods, tokens, user passwords and arbitrary redirects. No connection string, credential, target override or trace capability may come through renderer setup messages. | ConnectionInputTests, DesktopSessionTests and Electron policy tests |
| CON-08 | Publish | Build all hosts from the same UI. Require tests, dependency audits and scans. Exclude debug settings, setup scripts, fixtures and user data. Include Connect.md and supply checksums. | CI-Package.ps1 and Desktop CI |

## Implementation

1. The shared UI invokes `connect` with `method=connectionString`, `live=true`, `remember=false` and the current scope if connected. The Windows dialog handles input, authentication method, name, local access and environment persistence. The string stays in the native process. The parser accepts the documented subset and reports safe validation errors.
2. The native client validates the HTTPS commercial origin. Tenant discovery uses the canonical API origin, no bearer token and no redirects. Require a valid Microsoft challenge or an explicit resource tenant GUID. Acquire a new token, validate tenant and origin, and check RetrieveCurrentOrganization, WhoAmI and the minimal trace read. Only first-time setup may learn an absent organization ID.
3. DesktopSession checks cancellation, expiry, generation and scope before adopting the result. Persist only the verified URL, tenant, organization, client identifiers, label and access choice. Protect any separately remembered credential for this Windows user and target. A separate environment credential slot supports cleanup even if the public settings are damaged.
4. Public profiles, instance locks, browser state and smoke runs are isolated from local trials. Only Debug plus `STUDIO_DESKTOP_LOCAL_TEST=1` may use legacy test settings. The explicit managed configuration flag locks the environment for the process. Self-service setup and removal are unavailable while locked.
5. Exercise a clean startup with old settings still on disk. Sign in to an authorized environment, verify the access badge and a read-only trace search, then verify session-only mode leaves no saved environment. Check the final downloaded archives against their SHA-256 manifests and the tested renderer. Keep live settings, IDs and trace contents outside the repository.

## Boundaries

One active investigation and one saved target per host. No environment catalog, secret import into long-term storage, anonymous sign-in, on-premises or sovereign endpoints, web setup changes or changes to tenant permissions. Future multi-environment storage will need independent credential slots and explicit selection.
