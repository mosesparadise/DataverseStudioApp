# Feature 005 · Phased delivery

[Requirements and test cases](spec.md) · [Technical plan](plan.md) · [Live evidence](live-validation.md)

Deliver one complete authentication feature in seven phases. Start with the smallest read that proves an application can reach the correct organization without personal discovery. Keep the new methods off for the public until all release gates pass.

## SDD working agreement

**Delivery status.** A checked item records implementation and controlled development evidence. It does not certify a live customer deployment. The [qualification record](live-validation.md) distinguishes local, simulated, live and operational checks. Phases 1–4 have local implementations. The live feasibility and security gates in Phase 0 and release work in Phases 5–6 remain open. Keep application access disabled for public use.

| Repository document | Contents |
| --- | --- |
| `spec.md` | User journeys, SP01–SP18, boundaries, failure rules and references to the parent features. |
| `plan.md` | Architecture, credential custody, trust assumptions, API changes, migration and release decisions. |
| `tasks.md` | T01–T28 with dependencies, responsible discipline, linked tests and evidence. Mark simulated and live outcomes separately. |
| `live-validation.md` | Approved test cases, build, UTC time, anonymized role, deployment type, result and remaining limits. No customer identifiers, raw traces or credentials. |

**Related documents.** [PRD](../../docs/Product-Requirements.md), [technical design](../../docs/Technical-Design.md), [local setup](../../docs/Live-Setup.md) and [client acceptance](../../src/Studio.Client/acceptance.md). P25, P34, AT22, Feature 002 C10 and Feature 004 L03 remain the Microsoft sign-in baseline. Only authenticated application setup accepts application credential material.

**Compatibility.** Preserve Feature 001 correlation semantics, Feature 002’s one-card rule, Feature 003’s v4 layout and Feature 004’s read-only trace contract. An existing account can still sign in, open a card and inspect an authorized correlation when every new feature flag is off.

## Dependencies and ownership

| Phase | Requires | Primary owner | Exit evidence |
| --- | --- | --- | --- |
| 0 · Establish the contract | Approved plan | Product and security | Baseline, threat review and tested feasibility assumptions |
| 1 · First direct read | Phase 0 | Backend | Verified metadata under an isolated application identity |
| 2 · Credential lifecycle | Phase 1 | Identity and platform | All supported signers pass expiry, storage and isolation checks |
| 3 · Managed access | Phase 1 and the credential interface | Backend and security | Server enforces assignments and revocations with real credential handles |
| 4 · Investigation workflow | Phases 2 and 3 | Client and accessibility | One card, both switches, recovery and accessible management |
| 5 · Hosted qualification | Phase 4 | Platform and QA | Publish checks, two-tenant evidence, performance and security review |
| 6 · Controlled release | Phase 5 | Release owner | Staging, pilot, rollback rehearsal and explicit launch decision |

Phases 2 and 3 can progress in parallel against an agreed credential interface. Phase 3 cannot exit until integration with Phase 2 has passed. Client fixtures may start after Phase 1 freezes the response contracts. Public rollout depends on every phase.

## Phase 0 · Establish the contract

**Goal.** Resolve identity, endpoint and access assumptions before building a credential entry screen.

- [x] **T01 · Specify.** Capture the agreed scope, decisions and SP01–SP18 in the proposed Feature 005 documents. Map each scenario to owners and existing regression IDs. Mark future automation and unattended jobs outside this release.

- [x] **T02 · Establish the baseline.** Record the current Release build, unit suites, isolated client walkthrough and delegated login behavior. Record any prior failure separately. Inspect card persistence, tab isolation, the two publisher registrations and the current API limits.

- [ ] **T03 · Prove feasibility.** With approved test resources, verify a restricted application can identify its organization, return its Dataverse user and read permitted metadata. Verify that direct setup works when the human cannot discover the organization. Check direct, team-based and withdrawn administrator roles.

- [ ] **T04 · Define security boundaries.** Review direct target trust, secret handling, vault authorization, guest identity matching and cross-customer isolation. Agree retention and recovery rules for each deployment. Establish separate development and hosted test resources without changing customer roles or trace settings.

**Exit gate.** The team can demonstrate how to verify a direct target, identify the human independently, bind the application and reject a mismatch before trace access. Any unresolved prerequisite remains a recorded blocker for the affected path. Coverage starts with SP01, SP02, SP04 and SP10.

## Phase 1 · First direct read

**Goal.** In a restricted development build, open one verified environment with an application secret for this session and retrieve only trace metadata.

- [x] **T05 · Separate identities.** Introduce the server credential source and explicit method discriminator in `Workspaces.cs`. Keep Studio owner sign-in and the delegated authorization code flow unchanged. Issue one scope per tab and generation.

- [x] **T06 · Verify the organization.** Extend `DataverseTransport` and `DataverseClient` with the separate direct path. Enforce approved commercial origins, tenant-specific token acquisition and caller checks. Split identity verification from the first trace read.

- [x] **T07 · Complete a minimal journey.** Behind a development flag, add the direct setup form, pending credential handle, policy check, access probe, review and explicit Open. Use a clean test credential exchange. Keep personal sign-in working in another tab.

- [x] **T08 · Prove failure isolation.** Exercise malformed addresses, wrong tenant, bad secret, inactive application user, mismatched organization, cancelled review, stale receipt and a denied read. Keep old authorized work intact. Commit the card only after success.

**Exit gate.** SP01–SP04 pass in controlled tests and an authorized development demonstration. No credentials persist. Metadata is the ceiling at this milestone. The managed connection feature remains off.

## Phase 2 · Credentials and reconnecting

**Goal.** Implement the chosen secret and certificate methods with explicit storage consent.

- [x] **T09 · Separate storage.** Introduce a vault abstraction and an owner-scoped, versioned record for a protected reference. Add session-only disposal and explicit Remember, Forget credential and Forget environment behavior. Migrate old cards without copying sensitive values.

- [x] **T10 · Add certificate sources.** Implement bounded PFX ingestion and local certificate selection. Restrict local keys to authorized installations. Do not expose a hosted server’s certificate store. Check expiry, suitability and password handling.

- [x] **T11 · Add remote signing.** Verify the customer, vault tenant, specific key and caller’s authority to use it. Use the vault signing operation and corresponding public certificate. Test network restrictions and denials with a second customer. A caller cannot borrow Studio’s signing authority using a key URL.

- [x] **T12 · Exercise lifecycle.** Test restart, sign-out, failed save, stale references, expiry and successful or failed rotation. Reconnection pins the verified principal. Partition token caches and retire old revisions. Verify that header values, passwords and diagnostic content do not enter telemetry.

**Exit gate.** SP05–SP08 pass for local and hosted configurations. A temporary connection leaves no reusable Studio credential after expiry. A remembered one can reconnect only for its authorized owner. Unsupported signers have a clear, safe disabled state.

## Phase 3 · Administrator assignments and policy

**Goal.** Let an investigator open an assigned application without ever receiving its credential.

- [x] **T13 · Verify authority.** Establish a human administration session for the exact customer environment. Validate the administrator role and recheck it on changes. Deny ambiguous or stale authority. Record only safe audit fields.

- [x] **T14 · Manage grants.** Implement shared application enrollment, manager scope and ceiling, per-person assignments and withdrawal. Resolve verified people without using mutable email as the access key. Include a recovery path for another verified System Administrator.

- [x] **T15 · Enforce policy.** Combine direct or assigned-only mode with the effective trace permission at verification, activation and every read. Enforce the same person and application cap regardless of credential type. Keep access management and diagnostic access separate.

- [x] **T16 · Revoke safely.** Version policy and grant changes. Invalidate pending opens, active scopes and cached authorization in every affected session. Reject stale responses. Cover simultaneous edits, a manager’s removal and vault outages. Preserve unrelated tenants and applications.

**Exit gate.** SP09–SP12 pass. A manager cannot grant themselves access or exceed their authority. Direct entry cannot restore blocked details or bypass an assigned-only rule. Revocation during a read leaves no forbidden text visible.

## Phase 4 · The investigator and administrator experience

**Goal.** Keep the existing one-card workflow while making the acting identity and permissions unmistakable.

- [x] **T17 · Finish setup.** Extend Add environment and Accounts with Microsoft account, Direct application and Assigned application. Display only relevant fields. Keep credentials hidden, Remember unchecked and certificate upload consequences explicit. Provide connection testing without changing tabs.

- [x] **T18 · Support management.** Add environment-level controls for approved administrators, with manager-specific actions for grants only. Show who will be affected by a policy change, credential removal or rotation. Offer confirmation and an auditable result.

- [x] **T19 · Support both switches.** Clear all previous evidence on success. Switch only opens a fresh workspace. Switch and reopen carries only the correlation ID and requests new results. Disable it for another target or no active correlation. Never refetch diagnostic text automatically.

- [x] **T20 · Handle interruption.** Pin the interrupted identity before closing the old scope. Show actionable status for revoked rights, a missing credential, throttling or an unavailable trace. Preserve focus, accessible labels and narrow layouts. Test two tabs with different identities.

**Exit gate.** SP13–SP15 pass in the browser alongside C01–C06, W01 and L04–L08. Users can complete both paths with a keyboard. No environment or trace content silently crosses an account boundary.

## Phase 5 · Hosted qualification

**Goal.** Prove that the public service can handle customer credentials and simultaneous investigations safely.

- [ ] **T21 · Prepare hosting.** Use a protected staging deployment with its own keys, data store, verified publisher settings and secure diagnostic configuration. Start with one instance. Block scale-out until shared revisions, revocation, protected state and throttling have passed multi-instance tests.

- [ ] **T22 · Run the full regression suite.** Check migration, published assets, credential and trace redaction, request boundaries, live adapter isolation, classification limits, cache partitioning, keyboard flow, zoom and narrow-screen behavior.

- [ ] **T23 · Qualify independent tenants.** Test members in two approved directories, an eligible guest, one administrator-required approval and application access without personal discovery. Compare the same non-sensitive trace under different grants. Record denied and interrupted cases.

- [ ] **T24 · Test capacity and operational failures.** Measure the existing responsiveness targets with separate authentication timings. Exercise shared-application throttling, vault and policy outages, expiry, rotation, interrupted account switches and service restart. Review customer consent, licensing, privacy, support and deletion obligations.

**Exit gate.** SP16–SP18 and all upstream release checks pass with recorded evidence. A synthetic test cannot close a live acceptance item. An untested customer or credential boundary blocks public enablement.

## Phase 6 · Controlled release and rollback

- [ ] **T25 · Stage.** Deploy a versioned build with application access disabled. Verify legacy cards and delegated sign-in. Enable direct access for an approved test audience, then managed assignments and the supported credential methods. Keep the same authorization checks in every rollout stage.

- [ ] **T26 · Pilot.** Admit a small approved group. Review success and denial rates by method, policy lookup failures, token renewal, vault latency, throttling, revocation and support cases. Record no credential values, trace content or search text.

- [ ] **T27 · Rehearse rollback.** Disable one affected environment, method or application access globally. Cancel pending work, invalidate affected sessions, retire unsafe references and verify a restricted personal sign-in. Revert the package using the compatible schema. Never weaken assigned-only rules on rollback.

- [ ] **T28 · Decide on release.** Review the release checklist and residual risks with the product, security and operations owners. Publish setup, offboarding, credential rotation and incident guidance. Expand access only after an explicit release decision.

**Stop conditions.** Any customer isolation failure, wrong-target read, reusable credential leak or ability to bypass a revoked grant stops rollout immediately. Disable the affected path, preserve sanitized evidence, notify the responsible operator and require a successful regression and recovery check before re-enabling it.
