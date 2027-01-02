# Audit Explorer · Delivery and evidence

Read-only Dataverse investigations for the three Windows hosts with optional managed services. The approved desktop UI includes six linked views and the inspector. Test data, customer endpoints and credentials must never ship.

[Product requirements](../docs/Product-Requirements.md#audit-explorer) · [Technical design](../docs/Technical-Design.md#audit-explorer) · [Verification](../docs/Audit-Verification.md)

| Feature | PRD | Test | Quality | Regression to demonstrate |
| --- | --- | --- | --- | --- |
| [016](016-audit-tool-access/spec.md) | P59 | AT45 | Q10 | Audit-only, trace-only, both, neither and wrong identity |
| [017](017-audit-record-timeline/spec.md) | P60 | AT46 | Q10, Q13 | Partial summary, forbidden details and late response after switch |
| [018](018-audit-managed-identity/spec.md) | P61 | AT47 | Q10, Q14 | Member, guest, assigned application and wrong directory |
| [019](019-audit-field-protection/spec.md) | P62 | AT48 | Q11 | Privacy during a pending reveal and unknown fields |
| [020](020-audit-policy-portal/spec.md) | P63 | AT49 | Q14 | Tightening, stale approval and unrelated manager |
| [021](021-audit-policy-routing/spec.md) | P64 | AT50 | Q11, Q14 | Route changes, revocation, timeout and service failure |
| [022](022-audit-progressive-search/spec.md) | P65 | AT51 | Q12, Q13 | All search entry paths, duplicate pages and paused scan |
| [023](023-audit-correlation/spec.md) | P66 | AT52 | Q10, Q12 | Shared transaction, relationship timing and trace false positive |
| [024](024-audit-deleted-records/spec.md) | P67 | AT53 | Q12 | Old value, missing deletion, restored or recreated record |
| [025](025-audit-snapshot-evidence/spec.md) | P68 | AT54 | Q11, Q12 | Three comparison modes and incomplete evidence |
| [026](026-audit-field-lifecycle/spec.md) | P69 | AT55 | Q12, Q16 | Repeated value, unknown interval and return navigation |
| [027](027-audit-local-investigations/spec.md) | P70 | AT56 | Q11, Q15 | Restart, owner isolation, damaged store and lost source |
| [028](028-audit-collaboration/spec.md) | P71 | AT57 | Q10, Q15 | Forwarded link, retry, early deletion and backup restore |
| [029](029-audit-masked-reports/spec.md) | P72 | AT58 | Q11, Q15 | Four formats × two profiles, with permission withdrawn after preview |
| [030](030-audit-desktop-qualification/spec.md) | P73 | AT59 | Q16, Q17 | Host parity, package provenance and privacy scan |
| [031](031-audit-release-readiness/spec.md) | P74 | AT60 | Q10–Q17 | Authorized cross-tenant run, operational limits and rollback |
| [032](032-audit-live-regressions/spec.md) | P60, P62, P65, P66, P68, P70 | AT46, AT48, AT51, AT52, AT54, AT56 | Q11, Q12, Q15, Q16 | Live investigation corrections and private desktop chrome |
| [033](033-audit-event-reveal/spec.md) | P62 | AT48 | Q10, Q11, Q16 | Selected-event disclosure, per-field permissions and immediate remasking |

## Local implementation evidence

**Status** — opt-in evaluation on `feature/audit-explorer` based on `890b61e`. The delivery records distinguish integration from qualification. Each feature has its own tasks and unfinished verification. The [evaluation guide](../docs/Audit-Explorer.md) covers activation, settings and limitations. Use the [administrator guide](../docs/Audit-Administration.md) for the optional service.

| Specification | Local result and remaining work |
| --- | --- |
| [016](016-audit-tool-access/tasks.md) | Independent trace and audit gates, scoped connection expiry and an audit-only fallback. The managed route skips the local audit probe. |
| [017](017-audit-record-timeline/tasks.md) | Typed summaries, scoped inspection and the three host entries are wired to the shared viewer. The scripted journeys include denied detail and late reads. |
| [018](018-audit-managed-identity/tasks.md) | Protocol 1 requires a separate human access token. Scripted service tests exercise delegated and assigned reads. Live guest and assigned access remain unqualified. |
| [019](019-audit-field-protection/tasks.md) | Native confirmation, classification, local rules, Privacy mode and mask cancellation are connected. Service-only originals remain disabled. Full disclosure inspection is pending. |
| [020](020-audit-policy-portal/tasks.md) | The web portal handles enrolment, versions, scoped grants, bulk field rules and approvals. Its isolated browser test runs in Windows Studio CI. |
| [021](021-audit-policy-routing/tasks.md) | Machine enrolment, service-only routing, policy revision changes and bounded outage grace have scripted coverage. Two-tenant route and timeout qualification remains. |
| [022](022-audit-progressive-search/tasks.md) | URL validation, table and ID, prefix search, date windows, field scans and coverage counts work on the standalone route. Managed service-only prefix search and load targets remain open. |
| [023](023-audit-correlation/tasks.md) | Transaction expansion, historical relationships and direct trace suggestions are connected. Service-side trace handoff and current lookup traversal remain open. |
| [024](024-audit-deleted-records/tasks.md) | The deletion scan retains supporting earlier events and breaks on reuse or ambiguous order. Live restore variants still need validation. |
| [025](025-audit-snapshot-evidence/tasks.md) | All three comparison modes use typed evidence. Unknown values, ties, clear events and partial intervals have deterministic tests. Currency changes and date precision need expanded fixtures. |
| [026](026-audit-field-lifecycle/tasks.md) | The field timeline checks continuity before labeling returns and supports an event handoff. Packaged keyboard, accessibility and performance review remains. |
| [027](027-audit-local-investigations/tasks.md) | Protected local cases, explicit comparison pins, schema-only snapshots and fresh source checks have restart tests. Offline cleanup and prior-version migration remain open. |
| [028](028-audit-collaboration/tasks.md) | Recipient grants, structured annotations, schema archives, expiry and the recovery checkpoint are present. Further client retry and coordinated recovery tests remain. |
| [029](029-audit-masked-reports/tasks.md) | The two profiles in four formats pass independent parsing and host reauthorization tests. Reports omit free text and field values. Native chooser and live role changes remain unqualified. |
| [030](030-audit-desktop-qualification/tasks.md) | Authenticated testing covers one standalone Microsoft account route on WPF, Avalonia and Electron. Other routes, hosted scans and packaging from a clean revision remain pending. |
| [031](031-audit-release-readiness/tasks.md) | The same authorized investigation ran on all three Windows hosts. See the [live matrix](031-audit-release-readiness/live-validation.md) for the remaining release gates. |
| [032](032-audit-live-regressions/tasks.md) | All five fixes passed on the three Windows hosts. The [Avalonia and Electron retest](032-audit-live-regressions/tasks.md#avalonia-and-electron) includes cross-host reopen and fresh reads in Privacy mode. |
| [033](033-audit-event-reveal/tasks.md) | The [event inspector](../docs/Audit-Explorer.md#reveal-values-for-one-event) supports temporary disclosure for permitted fields. See the delivery record for qualified scenarios. |

## Automated checks

These results describe the local working tree. Browser fixtures and scripted HTTP responses are isolated from production. The desktop host journey uses the actual reader, bridge, Windows protection and temporary destinations. Its identity prompts and chooser callbacks are test doubles. Actual desktop startup was checked separately.

| Suite | Passed | Primary scope |
| --- | ---: | --- |
| Studio.Correlation.Tests | 19 | Existing trace graph |
| Studio.Dataverse.Tests | 133 | Tenant verification, typed queries, details, metadata, paging and interval boundaries |
| Studio.Audit.Tests | 15 | Evidence, lifecycle, masked projection, report parsing |
| Studio.Web.Tests | 125 | Service, consent boundaries, assignments, policy, cases and checkpoint |
| Studio.Identity.Tests | 188 | Existing sign-in and storage compatibility |
| Studio.Desktop.Tests | 162 | Scope, masking, event-level disclosure, cancellation, reauthorization, persistence, host journeys |
| Studio.Client | 33 | Browser domain behavior and administration rules |
| Electron policy | 17 | Command and sender boundaries |
| Desktop renderer | 37 | Chromium production renderer with an isolated bridge |
| Portal browser | 1 | Enrolment, approval, authorization and validation against built assets |
| Offline prototype | 32 | Existing example regressions |
| **Total** | **762** | Repeated runs of the shared audit suite counted once |

The three Windows builds passed disconnected startup. WPF and Avalonia passed file-only installation and upgrade checks. All three ZIP digests matched the corresponding SHA-256 files. The portal Release output passed the published-package check. The npm audits of the client, Electron and browser harness reported zero known vulnerabilities. The NuGet restore gates passed. These checks do not establish a hosted CodeQL result.

## Before wider rollout

1. Exercise the [live matrix](031-audit-release-readiness/live-validation.md) under explicit test authorizations. Test guest sign-in, consent prompts, policy enrolment and revocation on two tenants.
2. Complete the route-specific and coverage gaps in the table above. Recheck retention, manually launched native pickers and screen-reader behavior.
3. Run the [load, recovery and publication gates](../docs/Audit-Verification.md). Keep the service and desktop feature off by default until the release decision is recorded.
