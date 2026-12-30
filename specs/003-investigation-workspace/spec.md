# Feature 003. Investigation workspace

**Dataverse Studio · v4 interaction specification · Hosted release 1.0**

[Product requirements](../../docs/Product-Requirements.md) · [Technical design](../../docs/Technical-Design.md) · [Open v4](../../Dataverse-Studio-v4.html) · [Feature 001 · Correlation](../001-correlation-investigation/spec.md) · [Feature 002 · Environment access](../002-connection-profiles/spec.md)

## 1. Outcome and boundaries

A support engineer can return to a saved search, inspect the exact execution behind a failure and compare equivalent
runs under the same customer account. A consultant can switch identities without carrying over a previous user's
queries, notes, reports or timing evidence. A new user can learn these workflows with a searchable collection of
synthetic cases.

| Stage              | Outcome                                                                                                                    | Prerequisites                                                                    |
|--------------------|----------------------------------------------------------------------------------------------------------------------------|----------------------------------------------------------------------------------|
| P0 · Workspace     | Every action resolves to one verified identity, organization and tab. The UI offers safe diagnostics and account controls. | Feature 002, C01–C20 and P42–P45.                                                |
| P1 · Investigation | Save a query, reopen an execution, inspect events and compare compatible runs.                                             | Feature 001, F01–F13, and the active workspace from Feature 002. P46–P51.        |
| P2 · Experience    | Navigate guided cases, open native examples and practice configuration exchange and activity review.                       | A synthetic catalog isolated from imported data and production routes. P45, P52. |

All three stages belong to v4. The prototype is a local demonstration with simulated identities. Hosted acceptance
requires live enforcement and two independent customer tenants as specified in Feature 002. UI tests over synthetic
identities cannot certify authentication.

**Excluded behavior.** No Dataverse writes, execution replay, unverified connection, unbounded archive ingestion,
automated causal verdict, shared private searches, permanent copy of hosted diagnostic content or comparison across
accounts. A comparison relates two observations for the user. It never links one correlation into another execution
tree.

## 2. State contract

The workspace supplies owner, customer, verified organization, tenant-local principal, Dataverse user, active
generation, effective capabilities and policy revision. Every read, projection and action must use that same scope.
Recheck authorization when changing views, opening references, comparing investigations or exporting. The server derives
identity for hosted requests.

| State               | Scope and lifetime                                                                                                                                                   | Invalidation                                                                                                             |
|---------------------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------|--------------------------------------------------------------------------------------------------------------------------|
| View definition     | Private to owner, organization in its resource tenant and account. Holds name, accepted search fields, sort and flags. A local import uses a separate dataset scope. | Delete, explicit reset or applicable removal policy. A capability change requires revalidation before applying.          |
| Report subset       | Authorized row IDs tied to one active search revision.                                                                                                               | New query, refresh, view application, scope change or revision loss. Never serialize into a saved view.                  |
| Saved investigation | Reference to a specific authorized group and selected execution. A local demo can remember a title and note. The hosted design keeps in-session references.          | Reopen with the recipient's own fresh authorization. Never fall back to a different target or execution.                 |
| Comparison          | Two distinct investigation keys and revisions in one active scope, plus alignment and zoom.                                                                          | Clear on scope or policy change, stale response, expiry, lost access or replacement of the source.                       |
| Event evidence      | Authorized source events for the selected execution and generation.                                                                                                  | Clear on selection change, permission loss or a newer revision. Never leak through command search, counts or hidden DOM. |
| Guided practice     | Bundled synthetic records and teaching text only.                                                                                                                    | Demo reset restores the initial clock and fixtures. A local import cannot change guide counts or titles.                 |

**Opening precedence.** An explicit investigation, bookmarked row or guided case takes priority over the default view. A
manual view action reruns discovery. On an ordinary environment open use that account's valid default or the standard
15-minute search. If access invalidates an explicit request, explain the problem before proceeding. Never silently relax
its criteria.

## 3. Acceptance contract

### W01. Find one customer's activity

**Given** two tabs and two identities with access to the same card, **when** Alex opens Contoso Production and the other
tab switches to Support analyst, **then** preserve one card. The adjacent Environment and Account controls identify the
current binding in each tab, including the production warning. A favorite or private alias cannot change verified
identifiers. Test reports metadata and diagnostic access separately without presenting any payload. Search or filter by
tenant, account and host without issuing background trace reads.

**Verify** P42–P44, AT29–AT30 and C15–C17. Cancel one production switch. The prior investigation must stay intact if
authorized. No previously cached privileges transfer.

### W02. Apply all execution predicates to one row

**Given** the nested validation case, **when** searching for `NormaliseContact` with minimum depth 3, **then** that
depth-2 execution is excluded. A sibling at depth 3 cannot make it match. Search instead for `ValidateAddress` with
minimum depth 3. That case contributes exactly one execution to the filtered search, even when all six contextual rows
are expanded.

**Verify** P46, AT33 and F11. Repeat with a mismatched table, mode, version and minimum duration. Check report
contributor keys. p95 remains unavailable at 19 valid samples. For durations 1–20 ms, p95 is 19 ms and median 10.5 ms.

### W03. Save an exact search and reopen it

**Given** full sample access and an unrestricted search result, **when** the engineer filters to the account table,
captured assembly `2.4.1` and instrumented coverage, chooses a time window and changes sorting, **then** Save current
view previews the values. Save a named favorite, set it as default, reload and open it. All accepted fields must
survive, including table, version, coverage, date mode and sort. A relative range advances against the current clock. A
fixed range retains its bounds.

Test each supported field individually and in combination. Include lookup mode, outcome, mode, message, source, table,
assembly, coverage, step, depth bounds, duration threshold, time and ordering. Store no trace body, result rows, history
position or report subset.

**Verify** P47, Q08 and AT34. The same view applied after a sample refresh runs a new query. A second default replaces
the first atomically within this namespace only. Removing the default leaves no automatic replacement.

### W04. Enforce limits and sensitive-input rules

**Given** a blank name, a case-insensitive duplicate or a name longer than 80 characters, **when** saving, **then**
require a valid unique name within scope. Save 30 distinct definitions and verify the next attempt is blocked until
space is available. A separate account has its own allowance.

**Given** nonempty local search text, require a clear opt-in before storing it. Cancel or uncheck and verify it was not
saved. Hosted views must exclude free text, sensitive identifiers, raw trace values and phrases. Require an explicit
decision to remove unsupported fields or cancel. Reject persistence of a transient report subset. Explain stale or
unauthorized filters without broadening a search.

**Verify** P07, P47, Q05, Q08 and AT34. Inspect local saved definitions, request bodies, search handles and logs as
appropriate for the target build.

### W05. Reopen the exact exception privately

**Given** a nondefault exception is selected, **when** the user saves its investigation and returns later, **then**
preserve that execution key. A direct link or bookmark takes precedence over default filters. If the execution no longer
exists or is inaccessible, clear its inspector and show an unavailable state.

**When** the same card switches from Alex to Support analyst and back, **then** each user sees only their own titles,
notes, badge counts, saved searches, defaults and favorites. A second account cannot modify or delete another account's
item by reusing its identifier. A different tenant with matching trace IDs yields the same isolation.

**Verify** P20, P36, P51, AT32, AT38, F07 and F13. Replay stale inspector responses, a stale view ID and a previous
browser-history entry. Include the [two customer fixture](../../examples/tenant-cases.json).

### W06. Inspect a timestamped event

**Given** Contoso Production's failed update of `ACC-00941`, **when** the user opens `ValidateAddress` at depth 3,
**then** show the exception, context, evidence and recorded events where permitted. Verify the request at +28 ms and
HTTP 422 at +614 ms relative to that execution. The duration remains 653 ms. The enclosing investigation spans 920 ms.

**When** the source provides no timed events, show an explanation and the permitted raw trace lines. Do not assign
timestamps to those lines. A protected initiating user, customer, job, record identifier or business reference must be
absent from search, event content and contextual links. A captured historical version and a current registration are
different evidence.

**Verify** P14, P22, P48, AT35 and F12 with instrumented, native, incomplete and metadata-only inputs.

### W07. Choose a compatible comparison

**Given** the failed `Update account` is selected, **when** entering Compare, **then** offer another authorized
`Update account` as the baseline. Require a distinct correlation, the same organization and identity, a matching root
message **and** table, the same known root mode and compatible source and coverage. A sales-order update sharing the
same message is ineligible. A different message on the same table is ineligible too.

**When** no valid counterpart exists, provide an empty state and a way back. A missing root, unknown root mode or
missing correlation ID cannot be silently paired with the nearest execution. A candidate that loses access must
disappear from the comparison and labels.

**Verify** P49 and AT36. Test the entry action from Trace Explorer and the Compare route, both with the same account and
after switching identity. Include duplicate customer display labels.

### W08. Interpret the two waterfalls

**Given** the successful run is baseline and the failed run is selected, **then** the comparison shows the following
reference values.

| Measure                                     | Baseline | Selected | Expected change                                        |
|---------------------------------------------|---------:|---------:|--------------------------------------------------------|
| Observed span                               |   388 ms |   920 ms | +532 ms (+137.1%)                                      |
| Executions                                  |        6 |        6 | No extra executions                                    |
| Captured version                            |    2.4.0 |    2.4.1 | Mark changed versions                                  |
| Recorded exceptions with full sample access |        0 |        3 | Three exception-bearing rows in one failed correlation |

Both axes start at their own first observed execution. Zoom changes both scales together. Use Changes only, swap the
sides and inspect a matching execution. With the failed run as baseline the observed change is −532 ms (−57.8%).
Preserve distinct identities across swaps. Do not infer request latency from nested sums or infer a deployment cause
from a version change.

**Verify** P49–P50, Q09 and AT36–AT37. Check exact source row keys when opening either lane, accessible numerical
labels, both themes, keyboard selection and narrow-screen layout.

### W09. Handle repeats, missing calls and missing timing

Pair by full type, message, table, mode and occurrence within deterministic execution order. Two classes with the same
short name in different namespaces must remain distinct. Keep repeated instances. An occurrence match helps align rows
for display. It establishes no caller identity.

| Baseline         | Selected                                                | Expected presentation                                     |
|------------------|---------------------------------------------------------|-----------------------------------------------------------|
| 80 ms            | 120 ms                                                  | +40 ms, +50%                                              |
| 0 ms             | 20 ms                                                   | +20 ms, percentage unavailable                            |
| Unknown duration | 90 ms                                                   | Unknown change, no invented bar                           |
| Absent execution | 15 ms                                                   | Added with no signed difference                           |
| 15 ms            | Absent execution                                        | Removed with no signed difference                         |
| 250 ms sync span | Same sync span and a delayed 80 ms background execution | Sync change zero. Show the extra elapsed span separately. |

**Verify** P13, P50, Q09 and AT37. Repeat with unknown versions and missing start times. A revision or policy change
while a comparison is loading must invalidate the result on both sides.

### W10. Practice from the Scenario library

**Given** a fresh demo, **when** opening Scenario library across all sample environments, **then** see 15 guided cases
and an archive of 5,612 initial correlations, 24,417 executions and eight environments in four simulated tenants. Seven
environments are initially saved. Northwind Sandbox remains available to add. Counts describe the bundled archive and
generated activity only. They must exclude imported logs.

| Guided examples                                                            | Question the user can answer                                                                     |
|----------------------------------------------------------------------------|--------------------------------------------------------------------------------------------------|
| Nested exception, async continuation, native correlation, ambiguous parent | Which request failed, what happened later and how certain is the caller?                         |
| 429 + retry, slow dependency, integration timeout                          | Is the observed time spent in a retry delay, a nested call or a timed-out dependency?            |
| Access denial, rollback, duplicate key                                     | Which recorded outcome explains the symptom and what remains unknown about business-data commit? |
| Truncated trace, missing data, orphan operation                            | Which evidence was not retained or cannot be positioned?                                         |
| Recursion, N+1 dependency calls                                            | Which six levels or 24 repeated reads support further investigation?                             |

Search for “retry” and open the case. Check the original throttled request and later completion separately. Change
between current and all sample environments. Open a guide for another target, cancel the switch and then try again with
a permitted identity. The same access flow applies as for a direct switch. Return to the guide. Also verify the separate
carrier incident and the four [native examples](../../examples/trace-cases.json). Native examples replace only the
isolated local import dataset.

**Verify** P52, Q09, AT39 and AT40. Use the initial sample clock of 28 December 2026 at 10:42 UTC. Refresh one sample
and verify only that environment advances by one minute with three new groups. Verify archive ranges are sample-only.

### W11. Keep handoff and activity within scope

**Given** an owner exports an environment configuration, **then** allow only its format, schema version, label,
environment origin and resource tenant identifier. A preview never grants access. Reimport requires review and normal
account verification before reading. Sign-in claims or an unsafe target cannot be restored from a file. The latest 50
demo activity entries contain only the permitted workspace information.

**When** previewing a sanitized trace summary, **then** exclude absolute times, customer names, record and job
identifiers, private notes, full type names, raw text, event messages, credentials and search fields. Protect raw local
diagnostic files separately. Deny a live download if scope or policy changes after preview.

**Verify** P21–P23, P45, AT09, AT31 and C18–C19. Attempt a template as a diagnostic import and a trace file as
configuration. Neither can be treated as the other.

## 4. Plan and implementation tasks

Follow the [spec-driven working agreement](../001-correlation-investigation/spec.md). Clarify ambiguities in the
acceptance cases first. Preserve deterministic comparisons, read-only access and the distinction between native
evidence, synthetic events and inferences.

| Task | Deliverable                                                                                                                                                   | Verification       |
|------|---------------------------------------------------------------------------------------------------------------------------------------------------------------|--------------------|
| T01  | Integrate the environment binding and effective grants into every route, badge and asynchronous completion. Test permission loss before building saved state. | W01, W05, C15–C20  |
| T02  | Implement the typed row predicate, separate group coverage rule, revision-bound reporting and complete context expansion.                                     | W02, F11           |
| T03  | Implement view schema and scope ownership, limit checks, controlled query persistence, defaults, favorites and exact bookmark restoration.                    | W03–W05            |
| T04  | Add source-aware context and event projections, authorization guards and keyboard-accessible navigation from the inspector.                                   | W06, F12           |
| T05  | Add the root-compatibility predicate, occurrence matching, signed difference arithmetic, scoped selection and aligned accessible waterfalls.                  | W07–W09            |
| T06  | Build synthetic guide catalog, archive and case links behind the offline build boundary. Test sample refresh, native imports and cross-target navigation.     | W10                |
| T07  | Validate separate configuration and trace formats, history bounds, activity clearing, sanitized handoff and changed permissions.                              | W11, C18–C19       |
| T08  | Run contract, regression and browser suites. Record build, test data, actual result, failures and unrun tests separately for prototype and hosted product.    | W01–W11, AT29–AT40 |

## 5. Definition of done

Require reproducible assertions for the row, account, view, event and comparison cases. Test both themes, keyboard-only
navigation, 200% zoom, 1366 × 768 and 320 CSS pixels. Use a screen reader to validate announced identity, risk,
selection and comparison changes. Demonstrate that sample inventory cannot reveal imported content. Verify source and
generated offline file together.

For the first hosted pilot, separately prove customer isolation, delegated authorization, policy changes, revocation,
inactive-tab races and deployment exclusion of fixture code and raw diagnostic downloads. Never use a successful offline
walkthrough as evidence that the hosted gates passed.
