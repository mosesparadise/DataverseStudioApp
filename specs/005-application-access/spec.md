# 005 · Application access

[Technical plan](plan.md) · [Delivery tasks](tasks.md) · [Live evidence](live-validation.md) · [Parent requirements](../../docs/Product-Requirements.md)

Dataverse Studio will let an investigator open one environment card and choose a Microsoft account or an application identity. Customers can authorize consultants across tenants without sharing application credentials. Developers can also connect directly where policy allows.

## Agreed scope

- Add service principal access alongside Microsoft sign-in. Show which identity is reading Dataverse data.
- Keep one environment card per owner and environment, including across tenants. Users should not have to manage separate connection and authentication profiles.
- **Credential support.** Both local and hosted Studio will accept client secrets and certificates in the first release. Support password-protected certificate files (PFX), installed certificates and Azure Key Vault signing where available.
- **Direct connection.** An individual can enter the environment URL, tenant ID, application ID and an authorized credential, even when the environment is missing from their personal discovery list.
- **Optional secure storage.** On an individual connection, **Remember credentials** starts unchecked. A user can choose to save the credential securely for later sessions.
- **Administrator assignment.** A customer administrator can assign an environment and application to an investigator. The investigator can open the assigned environment without personal discovery or access to the application’s credentials.
- **Individual access levels.** Administrators assign Metadata, Classify or Detail to each person using a shared application in an environment. New assignments start at Metadata.
- **Delegated management.** Dataverse System Administrators can appoint Studio Access Managers to grant, change or revoke individual assignments for designated environments and applications.
- **Environment policy.** Direct connections are allowed by default. A verified customer administrator can require assigned applications for a specific environment in Studio. Other environments and personal Microsoft sign-in keep their existing rules.
- **Account switching.** In the same environment, let an investigator start fresh or reopen the active correlation under a different identity. Keep other tabs independent.
- Design the authentication component for reuse by future jobs. Scheduled reports and background monitoring are outside the first release.

## Acceptance before implementation

An acceptance item passes only when the named evidence exists. Use synthetic records and test identities first. Keep actual customer identifiers, credentials and diagnostic text out of the evidence. See the [qualification record](live-validation.md) for observed results.

**Evidence types.** Automated covers controlled identity, transport and storage responses. Browser covers the isolated v4 interface. Live requires approved nonproduction resources. Operational covers deployment, capacity and rollback. Record each applicable type separately.

## SP01–SP04 · Verified connection

### SP01 · Existing Microsoft sign-in survives

**Given** a protected card from the current release and a second owner with a similar display name, **when** both sign in and reopen the same organization, **then** each sees their own card. Delegated discovery, account confirmation and expiry still work. With all new flags off, no application credential can be submitted.

**Evidence.** Automated, browser and live. T01–T02, T05 and T25. Preserve C01–C04, L01–L04 and AT22.

### SP02 · Direct access without personal discovery

**Given** a signed-in investigator whose discovery list omits the target and a permitted application user, **when** they supply the resource tenant, approved environment origin, client ID and valid credential, **then** Studio verifies the exact organization and application user. Show review before activation. An empty metadata read passes. The first explicit trace search uses the verified application.

**Evidence.** Automated and live. T03, T06–T08 and T23. Compare the returned organization and caller with an independently verified test setup. No broad administrator role is required merely to prove metadata access.

### SP03 · No credential or token reaches an unsafe destination

**Given** a modified authority, unsupported host, private destination, redirect, conflicting tenant, mismatched API address or untrusted next link, **when** setup or paging runs, **then** stop at the earliest available check. No credentials or tokens reach an untrusted destination. No trace call follows a failed identity check.

**Evidence.** Automated with controlled handlers and sanitized request counters. T04–T08 and T22. Retain C10, C18 and L03. Never exercise negative network cases against an unrelated service.

### SP04 · Failed or stale verification cannot replace a workspace

**Given** an authorized workspace, **when** setup is cancelled, the credential fails, the application user is absent, access is denied, the receipt expires or two browser tabs race, **then** the authorized prior view survives. A revoked prior scope closes. One successful open creates one card. Replayed confirmation cannot change it.

**Evidence.** Automated and browser. T03, T05–T08 and T19. Recheck stale card revisions, wrong owners, wrong tabs and revoked access.

## SP05–SP08 · Credential handling

### SP05 · Remember is a deliberate choice

**Given** a new direct connection, **when** the user leaves Remember credentials unchecked, **then** no reusable credential survives disconnect, sign-out, session expiry or process restart. With explicit opt-in, only the authorized owner can reconnect to the bound application and target. A failed save does not claim success. Forgetting a credential preserves its card and other users’ grants.

**Evidence.** Automated, browser and operational. T09, T12 and T17. Check temporary files, logs, proxies, browser state, caches, error reports and exports with synthetic markers.

### SP06 · Password-protected PFX and installed certificates

**Given** valid test certificates, **when** an investigator uses a PFX locally or in hosted Studio, **then** show the private-key warning before transfer. Exercise both storage choices. Reject an invalid password, a certificate without a suitable key, an expired certificate and an oversized upload. Verify no persistent import on the temporary path.

**Given** an installed key accessible to the local process, **then** the authorized user can select it. The hosted UI and API cannot enumerate or select keys installed on the host or visitor’s computer.

**Evidence.** Automated, browser and approved live. T10, T12 and T22. Check reverse proxy and server buffering as well as application storage.

### SP07 · A signing reference never grants authority

**Given** separate customers with different vaults and keys, **when** an authorized user connects to the approved signer, **then** signing succeeds without exporting the private key. Substituting the customer, application, key version, signer reference or user must fail. Denied key access and an unreachable vault leave the current authorized workspace safe.

**Evidence.** Automated and live in each supported deployment. T11, T12, T21 and T23. Verify that Studio cannot sign again after a temporary session ends, even if its vault service identity remains authorized.

### SP08 · Renewal and rotation

**Given** a warm token cache, **when** an administrator tests an incorrect replacement credential, **then** a cached token cannot make the test pass. On successful replacement, only the new version can renew. On failure, keep the old version only if still authorized. A revoked grant cannot use a cached token to read again.

**Evidence.** Automated, live and operational. T12, T16 and T24. Include a vault outage and a rotation during an in-flight read.

## SP09–SP12 · Administration and authorization

### SP09 · Environment policy and assignment

**Given** an environment allowing direct setup and another requiring assignments, **when** a consultant tries both, **then** the first accepts verified direct credentials and the second rejects them, including remembered credentials. An explicitly assigned investigator can use the approved application without handling its credential or discovering the organization personally.

**Evidence.** Automated, browser and live. T14–T16, T18 and T23. Change an environment from open to assigned-only while two owners are connected. Preserve unrelated environments.

### SP10 · Only authorized people manage access

**Given** an administrator of environment A and a manager limited to one application at Classify, **when** they manage B, edit policy, raise their own access or try to grant Detail above the manager ceiling, **then** reject every action outside their authority. Confirm authorized grants, changes and revocations work. Administration alone grants no trace visibility.

**Evidence.** Automated, browser and live. T03, T13, T14 and T18. Cover direct and team roles, role removal, guest and home identities, duplicate display names and a valid application credential with no human management rights.

### SP11 · Each investigator has a separate ceiling

**Given** three people assigned to the same application, **then** new assignments default to Metadata. Metadata reads no text. Classify checks only on request, up to 200 rows per read, and exposes only status. Detail retrieves a single masked field from an authorized snapshot. A more restrictive tenant or environment policy always wins.

**When** the same person enters the same application’s credentials directly, **then** the cap is unchanged. Test a limited Dataverse user that can read an exception but receives a null message. The viewer must distinguish unavailable or restricted content from confirmed absence of an exception. [Dataverse trace restrictions](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/logging-tracing#access-to-sensitive-columns)

**Evidence.** Automated, browser and live. T15, T16 and T23. Verify exact field projections and no unrequested diagnostic reads.

### SP12 · Revoke during a read

**Given** an active inspector, a pending detail request and a second tab, **when** the investigator is downgraded, **then** clear unavailable content and prevent late results from restoring it. On full withdrawal, invalidate the affected application scope, signing authorization and pending receipt. A stale manager cannot recreate the grant. Unaffected users continue.

**Evidence.** Automated and browser using delayed replies, then approved live revocation. T15, T16, T20 and T23. Test policy-store failure and change propagation across supported server instances.

## SP13–SP15 · Investigation workflow

### SP13 · One card and two switch actions

**Given** a correlation with two executions and a visible exception, **when** switching from Detail to Metadata in the same environment, **then** Switch only clears the investigation. Switch and reopen carries just the correlation ID into a fresh authorized search. Both discard text, old snapshots, comparisons, filters and late responses. Other tabs keep their identity.

**When** the new caller cannot read the correlation, **then** display unavailable without the old results. Never reopen text automatically, even on switching back to Detail. Cancellation preserves the prior investigation if it remains authorized.

**Evidence.** Automated, browser and live. T17, T19 and T20. Verify C03, W01, P51 and L04–L08. Use a shared ID in controlled test tenants to confirm there is no cross-organization merge.

### SP14 · Reconnect to the interrupted identity

**Given** tab A uses an application while tab B has updated the same card’s last-used account, **when** tab A expires, **then** reconnect verifies A’s method, organization and caller. If verification is impossible, ask for an explicit choice. Never substitute B’s identity. Studio session expiry requires fresh sign-in.

**Evidence.** Automated and browser. T05, T12 and T20. Include sign-out across tabs, disconnect in one tab and loss of access after the original scope has already closed.

### SP15 · Accessible and recoverable interface

**Given** a keyboard-only investigator, **when** adding an application, choosing a certificate, testing, switching and navigating the expanded reader, **then** all controls have accessible names, status changes are announced and focus returns to the initiating control. At 320 CSS pixels and 200% zoom, essential actions remain usable. Test the same requirements for granting and revoking access.

**Evidence.** Browser and manual accessibility review. T17–T20 and T22. Recheck C15–C17, W01, Q04 and the existing reader suite.

## SP16–SP18 · Release evidence

### SP16 · Independent tenants

Use two independently administered, approved commercial test directories. Keep the Studio owner separate from each Dataverse caller. Compare known non-sensitive traces by correlation, request, depth and permitted fields. Use read-only investigations. Provisioning and deliberate role changes require separate authorization.

| Journey | Required observation |
| --- | --- |
| Member in A and member in B | Each can verify the expected organization, with no customer-specific publisher setup. |
| Guest from A working in B | The B identity and environment remain separate from the owner and the A tab. Refusal, blocked guest, step-up and administrator approval have safe outcomes. |
| Direct application in B | The person cannot discover B. A verified approved application still reaches its intended environment. A denied application cannot read any rows. |
| Assigned application in B | Two people receive distinct caps. Revocation affects the intended user. A newly disabled assignment cannot reopen saved work. |
| Credential matrix | Exercise session-only and remembered secrets, temporary and saved PFX, a permitted local installed certificate and a customer vault signer. Verify all applicable local and hosted paths. |

**Evidence.** T21–T24. Preserve Q07 and AT19–AT26. The existing Feature 004 validation covers one delegated cross-directory path. It cannot qualify this matrix.

### SP17 · Capacity, privacy and resilience

Measure at least 100 warm interactions per path with 10 concurrent investigators. Preserve Q03. The 95th percentile must stay below 2 seconds for the first 100 metadata hits, 3 seconds for a 250-row waterfall and 100 milliseconds for local selection and filtering of 1,000 rows. Exercise 5,000 overlapping rows. Report cold authentication, signing, detail retrieval and throttling separately.

Keep shared Dataverse user limits across investigators and tabs. Test safe retries using the server’s retry interval. Simulate saturation and credential-store failures without load testing a customer environment. [Dataverse service protection limits](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/api-limits)

**Evidence.** T21–T24. Require zero unauthorized disclosures, wrong-target reads, raw credentials or mixed scopes. Treat any such event as a stop condition. Keep all applicable Q01–Q08 regression checks.

### SP18 · Rollout and rollback

**Given** a staging build and a legacy delegated card, **when** the rollout is disabled at the application, environment or deployment level, **then** affected reads stop and captured replies stay invalid. The approved previous build can serve an authorized delegated session after fresh verification. No silent identity fallback, application credential reuse or Dataverse schema rollback is needed.

**Evidence.** Operational rehearsal for T25–T28. Retain package versions, control state, migration outcome and sanitized recovery checks. Record release approval separately from technical test results.

## Verification procedure

Run these existing checks during implementation from the repository root in an isolated build workspace. Use a new publish folder for each release candidate. The Node tests do not include the browser walkthrough.

```powershell
npm --prefix src/Studio.Client ci
npm --prefix src/Studio.Client run build
dotnet test DataverseStudio.slnx -c Release
npm --prefix src/Studio.Client test
dotnet publish src/Studio.Web -c Release -o "$env:TEMP/DataverseStudio-release"
```

- Extend `tests/Studio.Web.Tests` for HTTP boundaries, sign-in, sessions, grant enforcement, switching and in-flight authorization. Extend `tests/Studio.Dataverse.Tests` for transport, target verification, masked fields and throttling. Keep `tests/Studio.Correlation.Tests` independent of identity.

- Run the separate Playwright fixture described in `src/Studio.Client/acceptance.md`. Retain the eight-group, 40-execution baseline. Add all credential, management and switch cases with synthetic data. Inspect `wwwroot` and the publish package for fixture routes, identity handlers, sample records and credentials.

- Keep one sanitized row per test and deployment in the proposed `live-validation.md`. Record scenario ID, build, UTC date, deployment type, anonymous tenant letter, test role, evidence type, expected result, observed result and pass, fail or blocked. Never treat a blocked check as a pass.
