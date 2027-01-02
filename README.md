# Dataverse Studio | Trace Explorer and Audit Explorer

**[Developer guide · Build, test and run Studio](docs/Developer-Guide.md)**

Start from a clean checkout, verify the app without a Dataverse account, run focused tests and check a published package.

## Windows desktop apps

**[Audit Explorer preview](docs/Audit-Explorer.md)** adds record and environment audit history, transactions, evidence comparisons and masked reports to all three Windows apps. It is disabled by default. See the [SDD delivery register](specs/Audit-Explorer.md) and [optional administration portal](docs/Audit-Administration.md).

[Build, configure and run the desktop apps](desktop/README.md) · [Live desktop specification](specs/007-live-desktop/spec.md) · [Original Windows comparison](specs/006-desktop-host-comparison/results.md)

WPF, Avalonia and Electron share the read-only trace viewer. Choose [**Add environment**](desktop/Connect.md), sign in through Windows or a browser and pick a commercial Dataverse environment in your tenant. No URL is needed for discovery. Enter an approved public desktop client ID if prompted. Choose **Another tenant…** for guest access. Direct URLs, service principals and connection strings remain available.

Save environments across all three Windows apps, optionally remember sign-in with Windows protection or connect temporarily. **Metadata only** skips message and exception text. Use [**Change trace access**](desktop/Connect.md#trace-access) to reconnect with masked details where Dataverse allows. You can explicitly confirm unmasked viewing for one desktop session. Saved settings always use masking for text. Desktop CI tests and packages all three hosts separately from the web application.

## Live development application

**[Run the application](docs/Live-Setup.md)** · [Live SDD specification](specs/004-live-workspace/spec.md) · [Implementation plan](specs/004-live-workspace/plan.md) · [Delivery record](specs/004-live-workspace/tasks.md)

**[Application access](docs/Live-Setup.md#application-access)** · [Feature 005](specs/005-application-access/spec.md) · [Implementation](specs/005-application-access/plan.md) · [Qualification](specs/005-application-access/live-validation.md)

The first .NET 10 and React implementation connects directly to commercial Dataverse through a server-side connector. Sign in to Studio, select a customer directory and Microsoft account, verify an organization and open Trace Explorer. No connection or authentication profiles are required. All Dataverse calls are read-only. Trace text and exception classification require an explicit tenant policy.

On a local Development host you can also choose **Direct application** or **Assigned application**. A service principal can read traces for an interactive user even when the organization is absent from personal discovery. One environment card supports all three methods. The application feature defaults off on hosted builds pending independent tenant and operational validation.

On a configured Windows workstation run these commands from the repository root.

```powershell
npm --prefix src/Studio.Client ci
npm --prefix src/Studio.Client run build
dotnet run --project src/Studio.Web
```

Open [https://localhost:7243](https://localhost:7243). For a new workstation, see [development registration, permissions and troubleshooting](docs/Live-Setup.md). Run `dotnet test DataverseStudio.slnx -c Release` and `npm --prefix src/Studio.Client test` for the offline automated checks. Live qualification in two customer directories is still pending.

## Build checks and release packages

[Studio CI](.github/workflows/studio.yml) runs on pull requests into `main`, pushes to `main`, version tags, manual runs and weekly checks. Windows and Linux runners build and test the .NET solution, React client and offline prototype without Dataverse credentials. NuGet and npm audits block high or critical advisories. CodeQL checks C#, JavaScript/TypeScript and the Actions workflows. Review the code scanning results before merging.

Successful runs except the weekly scan publish a **dataverse-studio-<commit>** artifact for 14 days. Extract the artifact, verify `DataverseStudio.zip` against the included SHA-256 checksum and unpack the ZIP. The framework-dependent package contains the server, compiled client and [setup guide](docs/Live-Setup.md). Use the .NET 10 ASP.NET Core runtime and configure the host separately. Pull request packages are for review only.

Pushing a tag such as `v1.0.0` also creates a **draft** GitHub Release with the checked package and checksum. Tag a reviewed commit from `main`, inspect the draft and publish it manually. CI does not deploy the application or change Entra or Dataverse configuration.

## Offline v4 design reference

**[Open Dataverse Studio v4](Dataverse-Studio-v4.html)** · [Five-minute tour and build guide](prototype/README.md) · [Read the design and all three specifications](docs/Review.html)

Open the single HTML file in a modern browser. It contains 5,612 synthetic correlation groups and 24,417 plug-in executions across eight environments in four tenants. The prototype runs locally. Identity, consent, organization discovery and access checks are simulations. It does not contact Microsoft or modify Dataverse.

**Start with a failed save.** In Contoso Production select **Inspect → Events** to find the missing postal code at +614 ms. Select **Compare** to see how the 920 ms failed update differs from the 388 ms successful baseline for the same account. The [Scenario library](Dataverse-Studio-v4.html#/library) includes retries, recursion, repeated queries, timeouts and missing evidence.

### Product and delivery documents

The Markdown files below define the hosted release. The v4 prototype is the interaction reference. The hosted product will be a public, read-only web alternative to XrmToolBox with delegated cross-tenant sign-in from the first pilot. One environment card can hold multiple account choices. Every live read requires verification of the selected organization and account.

- [Product requirements](docs/Product-Requirements.md) cover P01–P52, Q01–Q09 and AT01–AT40.
- [Technical design](docs/Technical-Design.md) covers the application boundary, authorization, graph construction, data contracts, comparison and verification.
- [Feature 001 · Correlation and investigation](specs/001-correlation-investigation/spec.md) covers search, reconstruction, evidence, metrics and reporting.
- [Feature 002 · Environments and cross-tenant access](specs/002-connection-profiles/spec.md) covers discovery, consent, account switching, access checks and configuration.
- [Feature 003 · Investigation workspace](specs/003-investigation-workspace/spec.md) covers saved searches, timed events, comparable runs, guided practice and acceptance tests.

[Four trace fixtures](examples/trace-cases.json) · [Tenant fixtures](examples/tenant-cases.json) · [Earlier working prototype](Dataverse-Studio-Prototype.html) · [Earlier environment preview](examples/Studio-Environment-Preview.html) · [Original design walkthrough](Dataverse-Studio.html)

The following engineering overview explains the initial hosted design. Use the linked requirements and feature specifications for the current contracts and release gates.

## 01 · The investigation

**Try the baseline.** In Contoso Production, open **Update account** and choose **Inspect** on the exception banner. Follow the highlighted `ValidateAddress` execution to the exception details. Switch between **Waterfall**, **Operation tree** and **Executions** without losing the selection.

**Companion fixture.** A user says that saving a sales order failed. The support engineer knows the approximate time and the phrase “No active price”. The engineer selects **Sales sandbox**, searches recent exceptions and opens the matching `ResolveRate` execution. The viewer immediately clears the search constraints for its second read and retrieves every accessible row with the same correlation ID in that environment. The original row stays selected.

| Execution | Request and operation | Depth | Interval from first start | Exception evidence |
| --- | --- | ---: | ---: | --- |
| V · ValidateOrder | R1 · Update salesorder | 1 | 0–12 ms | None recorded |
| A · RepriceOrder | R1 · Update salesorder | 1 | 20–270 ms | Pricing failed |
| B · CalculateLine | R2 · Update salesorderdetail | 2 | 45–215 ms | Line calculation failed |
| C · ResolveRate | R3 · RetrieveMultiple productpricelevel | 3 | 90–150 ms | No active price for the order currency |

**What the engineer learns.** One correlation contains three requests and four executions. A and V share a request at depth 1. Only A encloses B. Only B encloses C. The viewer suggests A → B → C and explains each link. Opening C shows the most specific diagnostic in this example. The next step is to check the price list and currency for that order. The evidence alone cannot establish the underlying business cause.

**What the engineer can measure.** The synchronous window spans 270 ms. Summing the durations gives 492 ms because processing overlaps. The longest plug-in ran for 250 ms, of which an unknown portion may include nested work. The user's total save time is unknown. Three exception-bearing rows may describe one incident.

Try the other fixtures. **Overlapping executions** adds a second possible depth-2 caller. **Account onboarding** has 250 ms of observed sync activity and an 80 ms background execution starting 30 s later. **Missing callers** contains only a depth-3 exception with no start time.

### Release boundary

| Deliver in the first release | Add after evidence from the pilot |
| --- | --- |
| Cross-tenant sign-in, consent and discovery, one Environments list, per-tab account switching, trace-setting indicator, time and ID search | Team policy management and shared environment directories |
| Correlation groups, Waterfall, Operation tree, Executions and a synchronized inspector | Application Insights and System Jobs overlays, optional instrumented links |
| Private saved views, comparable runs, session-scoped reports, reauthorized links and a sanitized JSON summary | Historical trends, saved team investigations, approved archival |
| First-party module registry, read-only connectors and export policy | New metadata, operations and reporting modules with their own permissions |

Editing registrations, enabling tracing, deleting logs, replaying calls and running arbitrary queries all stay outside the viewer. A later write-capable module should have an independent authorization policy, an explicit environment check, a preview of changes and an audit trail.

## 02 · Screens and actions

### Studio shell

Follow the [approved UI baseline](Dataverse-Studio-v4.html). Keep the dark navigation rail, light and dark content themes, compact type, teal selection cues, grouped navigation and persistent environment switcher. Reserve red for observed exceptions and actionable errors. Show production risk through a labeled badge. Back every color cue with text, a shape or an accessible label.

- **Observability** contains Overview, Trace Explorer, Analytics and Compare. Reports keep the active execution filters. Compare aligns compatible investigations in the same account and environment.
- **Workspace** contains Investigations, Saved views and Environments. Use the Account button or the environment card to change identities. Settings and Quick find are always available.
- **Learning** opens the offline Scenario library. Its 15 guided investigations, 61-group incident and four native fixtures use synthetic data. The hosted build keeps customer activity separate from demo content.
- Show customer, environment, active Microsoft account and guest status together in the header. Keep the sidebar synchronized with the same verified target. Make the tenant and organization IDs available to distinguish identical labels. Keep the Studio owner distinct from the account reading Dataverse.
- Trace Explorer places four measures above the search bar. Use **Correlation groups**, **Observed executions**, **Groups with exceptions** and **P95 execution duration** for the loaded search sample. Show coverage and exclusions, restrict exception counts by permission and suppress p95 below 20 valid durations. The selected correlation has its own counts.

### Environments

[Try the offline example](Dataverse-Studio-v4.html). From **Environments**, choose **Add environment**, select Northwind and choose Alex Morgan as a guest. Select Sandbox and confirm opening it. Use **Switch account** in the header or **Accounts** on the card. Sam Davis demonstrates denied trace access. Riley Lee demonstrates a customer member. The sample picker simulates discovery and identity in a fixed catalog.

1. **Add environment.** Choose the customer directory and sign in with Microsoft as a member or invited guest. Follow that customer's consent policy. After any administrator handoff, the original user retries sign-in. Discover eligible environments under the chosen identity and select one.
2. **Verify automatically.** Check the resource tenant, account, trusted origins, organization, Dataverse user and trace read access. Show the outcome and next action. A denied read or cancellation leaves the previous authorized workspace unchanged.
3. **Open environment.** Confirm production or unclassified targets explicitly. On success, save one entry per owner, cloud, resource tenant and organization. The last verified account is a hint for the next open. Recheck access for every open. The user never maintains a separate authentication record.
4. **Explore, Switch account or Reconnect.** Explore opens a saved target. Switch account verifies a different identity against the same target. Reconnect restores the expected identity. Only a successful open changes the tab. Clear prior results, inspector, reports, searches, cursors and pending output, then ignore delayed responses. Another tab may use a different account for the same environment.
5. **Disconnect or forget.** Disconnect releases this tab. Forget environment removes the owner's saved entry after handling active workspaces. Forget customer covers all of that owner's entries for the selected tenant. Sign-out ends all tabs for the session. These actions do not revoke customer consent. On detected access loss, clear affected scopes across tabs and preserve unrelated access.

The preview uses synthetic accounts and supports local sample exploration. Persistent notes, browser-stored investigations and log imports stay outside the live release. Offer only a policy-approved, sanitized JSON summary for live exports. Run the member and guest journeys in two independently administered tenants before release.

### Finding traces

1. **Jump to an ID.** Select Correlation, Request or Trace row. Accept a complete GUID with optional braces and surrounding whitespace. Validate it, show the normalized value and reject an all-zero ID. An exact lookup ignores the recent time picker. If a request matches multiple correlations, present a choice.
2. **Explore recent executions.** Live searches default to the last 15 minutes by log creation time. The preview uses a 24-hour synthetic sample. Offer 1 h, 6 h, 24 h and a custom bounded range. Let the user combine message, table, plug-in type, step ID, mode, depth range, minimum duration and exception presence. Store UTC internally. Show the time zone and the UTC equivalent of local dates.
3. **Review matches.** Group the loaded results by correlation with an expandable list of matching executions. Show latest log time, representative message and table, matched rows, distinct known requests, max observed depth and checked exceptions. The representative is the selected hit or latest match, never an asserted root. A lone row without a correlation remains individually inspectable.
4. **Find an exception phrase.** Require the same detail permission for phrase matching and counts as for viewing the underlying exception text. Scan only the checked, policy-permitted records in the bounded search. Show “6 matches among 200 checked · more available”. Keep free text out of history and telemetry. Support explicit continuation. No background full-table search.
5. **Open correlation.** Keep the search state for Back. Announce how many additional rows the second query found. Start with the chosen row. For a pasted correlation prefer a deepest checked exception on the initial page, breaking ties deterministically, then the earliest timed execution. Say why it was selected. Keep the selection stable as more evidence arrives.

### Correlation workspace

| Surface | Behavior |
| --- | --- |
| Correlation header | Full correlation ID, copy and share actions, observed duration, execution and request counts, maximum recorded depth, refresh status and coverage warnings. The exception banner offers **Inspect** for a recorded failure without claiming a root cause. |
| Waterfall | Align operation and execution labels, request groups, recorded depth, times and durations. Supply keyboard-accessible timing details. Zoom changes scale only. Untimed rows have no invented bars. |
| Operation tree | Expand requests into executions. Separate repeated messages by request ID and show full GUIDs on inspection. Preserve missing depth levels. Dotted inferred links carry a text label. Keep unresolved executions and ambiguous candidates visible. |
| Executions | Sortable keyboard-accessible table for every row, including unknown fields, time, duration, request, depth and relationship evidence. Sorting affects display only. |
| Background work | Separate async lane with an offset from synchronous activity where available. Exclude background delay from the synchronous window. |
| Inspector | **Trace messages** shows ordered lines and local find. **Exception** shows permitted plain text. **Context** shows identifiers, type, mode, timings and permitted step metadata. **Evidence** shows relationship reasons, intervals, alternatives and uncertainty. |

Use one shared selection key for all views. Highlight by plug-in, message, request, depth or exceptions without rebuilding the graph. If the user hides context, retain a visible count and “Show all”. Jumping to an execution expands its ancestors. **Inspect** brings the exception tab and content into view and moves keyboard focus to the inspector.

On desktop, place the correlation list to the left and the selected investigation to the right, with the inspector beneath its visualization. On narrow screens, collapse the navigation and place the selectable group list above the investigation. Keep the active environment visible. Let the user return to the selected row. Require visible focus, screen-reader announcements for changes, readable contrast and a table alternative to bars. Avoid hover-only controls.

### Results that need explanation

| Condition | Display and recovery |
| --- | --- |
| Successful query, zero rows | “No visible trace records.” Show current setting, retention note, environment and time range. Offer exact ID lookup or refresh. |
| Current setting Off or Exceptions | Previously stored rows can still appear. Warn that ordinary executions may be missing. Give an administrator a link to tracing guidance. |
| Text unavailable | Preserve timing, identifiers and permitted exception details. Explain that empty or restricted trace text can both appear as null. |
| Page interrupted or limited | Show loaded counts, cause, last refresh and Continue or Retry. Keep links provisional. |
| Selected row no longer visible | Show “Record unavailable” and requery the correlation. Avoid silently substituting a different row. |
| No reliable timing | Use Operation tree and Executions to review request groups and depth. Label creation times as log times. |

## 03 · What Dataverse records

The adapter reads the [Plug-in Trace Log Web API entity](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/plugintracelog?view=dataverse-latest). Keep source facts separate from derived UI values.

| Logical columns | Model and interpretation |
| --- | --- |
| `organizationid`, `plugintracelogid` | Check the organization against the verified environment in this tab. The trace row GUID identifies an observed execution record. |
| `correlationid`, `requestid` | Correlation groups related rows. Request identifies the message request. Both may be absent or unusable. |
| `typename`, `pluginstepid` | Class and registration step GUID. Neither identifies an invocation. Keep repetitions. |
| `messagename`, `primaryentity` | Display the business operation, e.g. `Update salesorder`. Support custom messages and unbound operations without an entity. |
| `depth`, `mode`, `operationtype` | Nullable depth. Mode 0 sync, 1 async. Operation type 0 unknown, 1 plug-in, 2 workflow activity. Preserve future values as unknown with raw code. |
| `performanceexecutionstarttime`, `performanceexecutionduration` | UTC instant and duration in milliseconds. The end time is derived. Retain the original precision. |
| `performanceconstructorstarttime`, `performanceconstructorduration` | Separate constructor measurement. Never add it blindly to execution time. |
| `createdon` | Log creation instant, useful for recent searches, retention and deterministic display. |
| `exceptiondetails`, `messageblock` | Sensitive exception and trace text. Classify exceptions only when inspected. Fetch trace text on explicit demand. |

**Three meanings of operation.** A user thinks in terms of Create, Update or a custom API. An individual request can run several plug-ins. The column `operationtype` describes the kind of custom code. The SDK [execution context](https://learn.microsoft.com/en-us/dotnet/api/microsoft.xrm.sdk.iexecutioncontext?view=dataverse-sdk-latest) also has an `OperationId` for a related system job. The standard trace row has no such column, parent trace ID, pipeline stage, business record ID, explicit commit outcome or platform-wide success flag.

**Capture limits.** Dataverse can log nothing, exceptions, or both ordinary completions and exceptions. Trace calls are batched at completion or failure. The latest 10 KB of trace lines are retained per trace and earlier lines can disappear. The default daily cleanup targets records older than 24 hours. Logs may survive a transaction rollback. A missing line, a present row and an empty query each leave the transaction outcome uncertain. Enable broader tracing only for bounded troubleshooting with an administrator responsible for restoring the prior setting. [Microsoft tracing and logging guidance](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/logging-tracing)

**Access limits.** Microsoft documents that `messageblock` is returned as null to users without the System Administrator role. A reader with the appropriate table privilege can still investigate metadata and `exceptiondetails`. Never request `configuration`, `secureconfiguration` or `profile`. The viewer must be useful with the Trace messages tab entirely unavailable. [Sensitive columns](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/logging-tracing#access-to-sensitive-columns)

Expose **three independent coverage indicators**. Fetch state tells whether paging is finished. Capture state shows the current organization setting and when it was read, with historical coverage unknown. Detail state reports whether text was requested and returned. “All pages read” is a statement about this query at this time.

## 04 · Correlation engine

Implement a pure, deterministic function `BuildInvestigation(rows, scope, coverage, policyVersion)`. The same visible evidence must produce the same result regardless of delivery order. Use the same output for the Waterfall, Operation tree, Executions, reports and exports.

### Identity and grouping

- **Scope** is the cloud, verified resource tenant and Dataverse organization. Bind caches and continuations to that scope plus Studio owner, connected identity, Dataverse user, environment entry, tab, target version, generation and session. Never group rows or infer relationships across scopes.
- **Execution** is keyed by scope and `plugintracelogid`. Reject missing primary keys, flag contradictory duplicate payloads and deduplicate repeat deliveries of the same row. Distinct IDs remain distinct even when every other attribute matches.
- **Investigation** is keyed by scope and valid `correlationid`. Without it, use a singleton keyed by execution. A null or empty GUID must never become a shared bucket.
- **Request group** is keyed by investigation and a valid `requestid`. Give an unidentified request a row-local placeholder and exclude it from the distinct known request count. If one request shows multiple message/table pairs, preserve each subgroup and flag the variation. Never merge by message or type alone.
- **Depth** is a recorded observation used for grouping and candidate selection. Treat nonpositive or missing values as unknown. The platform uses depth for loop prevention. It can change with the execution path. [SDK depth semantics](https://learn.microsoft.com/en-us/dotnet/api/microsoft.xrm.sdk.iexecutioncontext.depth?view=dataverse-sdk-latest)

### From rows to proposed links

Build an observed hierarchy of **correlation → requests → executions** first. Overlay a separate, optional graph of possible calls between executions. A request group and a candidate caller answer different questions. A single flat sort or a stack built from adjacent rows will confuse siblings and nested requests.

```text
For each scoped correlation
  Normalize IDs, UTC times, nullable codes and durations
  Dedupe by execution key and partition by mode
  Order timed rows by execution start, depth, descending end, then row ID
  Order untimed rows after timed rows by creation time, then row ID
  Build request groups and an interval index per synchronous depth

  For each execution c
    If async or mode unknown         → independent lane
    If no correlation                → standalone execution
    If depth is unknown              → unresolved
    If depth is 1                    → top level observed
    If c has no reliable interval    → unresolved with reason

    Find synchronous p in this correlation at depth c.depth − 1
       with p.start < c.start and p.end > c.end
    Record potential timing conflicts at that depth
    If multiple strict candidates    → ambiguous, list all
    If tied, coarse or conflicting   → unresolved, show possible callers
    If exactly one strict candidate  → inferred, explain both intervals
    Otherwise                        → unresolved, retain original depth
```

**Timing policy v1.** A valid interval needs a parsed start, a finite nonnegative duration and checked end arithmetic. Zero duration gets a marker but cannot support inference. A tied boundary, an overlapping alternative with uncertain timing, a depth-adjacent row with missing time that could be the caller, or timestamps too coarse to establish strict containment block a unique inference. Do not add artificial milliseconds. Treat the source as coarse until a sandbox precision test justifies time-based inference. Configure a conservative error bound for each observed endpoint, including duration rounding. Require each containment margin to exceed the sum of its two endpoint bounds. If either bound is unknown, withhold the link and label time-window metrics approximate. Keep duration labels even when a row cannot be positioned. The examples deliberately use precise synthetic times.

**Reasons to withhold a link.** No depth-2 evidence for a depth-3 execution, multiple enclosing candidates, equal timestamps, a different correlation, unknown mode, an async boundary and missing span endpoints are different states. Name the applicable one. No nearest-neighbor fallback, depth jumps or links based on matching GUID prefixes. A depth-1 execution is an observed top level, which need not be the initiating user action.

**Different messages and request IDs are expected.** A nested operation often changes both. Exact request membership does not prove a caller. An async execution with the same correlation is visible alongside sync work. Keep distinct async attempts separate and avoid assigning an enqueueing plug-in from proximity. Related work with a different correlation requires an explicit bridge or a manual side-by-side comparison. [Async retries and exception behavior](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/handle-exceptions#retry-an-asynchronous-plug-in)

**Partial data.** Mark links provisional while pages remain. On continuation or refresh rerun the pure function over the updated snapshot. A second caller can turn an inference into an ambiguity. Preserve selection by execution key and announce changed links. After refresh, use the new successful result as authoritative for visibility. Avoid retaining removed records indefinitely.

**Scale.** Use an interval tree or sorted depth buckets with a sweep for containment queries. Budget approximately `O(n log n + k)` for indexed interval reporting, where `k` counts candidates. Adversarial overlaps can be quadratic. Bound evaluation, expose “too many candidates” and keep the flat table available. Never present the first retained candidate as unique when work is capped. Parent depth strictly decreases, preventing cycles in v1.

### Metrics and evidence

| Measure | Definition and safeguards |
| --- | --- |
| Observed sync window | Latest valid sync end minus earliest valid sync start, including gaps. Return null with no valid intervals. Show timed count over total. |
| Sync coverage in time | Merge overlapping sync intervals and sum their union. Compare to window to find gaps. An uncovered interval has no observed plug-in work. Its cause is unknown. |
| Longest execution | Max valid duration by mode, including rows with missing starts. Link all ties. Avoid summing nested durations as latency or estimating database time from gaps. |
| Depth and repetition | Max known depth, distribution and repetitions by type, step, message and table. Repetition at increasing depths is a lead for investigation, never a loop verdict. |
| Exceptions | Count rows with nonblank details. Also count distinct affected correlations. Distinguish no exception recorded, unchecked and unavailable. Exception-bearing rows can reflect propagation. |
| Evidence for a caller | Return kind, parent if unique, ordered candidate IDs, reason codes, depth pair, interval comparison, policy version and provisional flag. No confidence percentages. |

## 05 · Application architecture

Use a **modular monolith**. Serve a React and TypeScript interface from an ASP.NET Core 10 web app. Put delegated identity, query restrictions and sensitive-field handling in the same-origin backend. Keep the correlation engine independent of HTTP and Dataverse SDK classes. Serve independent customers from one public deployment with strict tenant and account boundaries.

```text
Browser
  Studio shell ── Environments · Trace Explorer · Inspector · Analytics
       │  HTTPS, session cookie, anti-forgery token
       ▼
ASP.NET Core web app ─────────────────────── Microsoft Entra ID
  Owner session and per-tab environment scope      delegated identity
       │
  Trace use cases ───── pure correlation engine ── sanitized export
       │
  Read-only Dataverse adapter ──► approved organization Web API
       │
  Optional telemetry adapter ───► approved Azure Monitor resource
```

| Boundary | Owns | Excludes |
| --- | --- | --- |
| `Studio.Shell` | Navigation, Environments, account switching and verified tab context, policy, links and common error states | Trace-specific rules |
| `Studio.Traces` | Search, expand, inspect, report and export handlers, DTOs, budgets | Arbitrary OData or KQL from users |
| `Studio.Correlation` | Typed records, grouping, interval rules, metrics, explanation codes | Networking, UI and persistence |
| `Studio.Dataverse` | Token-bound HTTP client, projections, paging, resilience and capability probes | Caller inference and raw upstream responses to the UI |
| `Studio.Web` | Same-origin routes, security filters, React assets and telemetry redaction | Long-term trace storage |
| `Studio.Tests` | Synthetic fixtures, adapter replay tests, integration and accessibility checks | Real customer trace captures in source control |

**Storage.** Keep a server-controlled catalog of supported cloud hosts, verified tenant and organization bindings, and restrictive customer policies. No publisher-side customer pre-registration is required. Persist one private environment entry per owner and verified target with the last verified account as a hint. Keep live identity and grants in the tab workspace. Isolate delegated tokens in protected server-side session partitions by owner, client, cloud, resource tenant and principal. Keep active investigations and short-lived continuations in process for the pilot. Expire idle investigations after 10 minutes and clear on sign-out, switch or access failure. Detailed text stays only in the active inspector and request lifetime. No trace database, local storage, service-worker caching or raw text history. A restart may require reauthentication and a fresh query.

**Future module contract.** Register first-party modules at build time with key, label, route, required capabilities, environment scope and read/write classification. Supply an immutable environment context, typed services, cancellation and audit hooks. Enforce policy at the server even if a module is hidden. A future step browser can open traces by step ID and a system-job viewer can link by verified job ID. Keep external code loading outside the pilot trust boundary.

### Why this delivery model

| Alternative | When it makes sense | Trade-off for this use case |
| --- | --- | --- |
| Web app with delegated backend, recommended | Multiple teams need one release and reauthorized links | Requires hosting, app registration and strict handling of text in transit |
| Desktop or XrmToolBox extension | Data must stay on the operator's workstation | Distribution, upgrades and shared navigation become client concerns |
| Model-driven custom page or PCF | One organization wants diagnostics inside an existing app | Installation and lifecycle follow each environment |
| Application Insights alone | Managed telemetry export already covers the required signals | Separate access, coverage and delivery time. Native trace inspection remains useful |


## 06 · Reading data end to end

### Verify the selected environment and account

1. Use separate publisher-owned [multitenant Entra web registrations](https://learn.microsoft.com/en-us/entra/identity-platform/single-and-multi-tenant-apps) for Studio owner sign-in and the Dataverse connector. Support organizational accounts in the commercial cloud. Verify the publisher for both registrations, keep certificates server-side and bind each callback to its own flow. Customer policy may require admin approval for either application.
2. Establish the Studio owner through the organizations authority. Use the chosen customer tenant GUID for the [connector challenge](https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-auth-code-flow#request-an-authorization-code), including guest sign-in. Verify issuer, audience, tenant and tenant-local identity using Microsoft.Identity.Web. Select the exact tenant-local account from its isolated MSAL partition. Request Dynamics CRM `user_impersonation` only on the connector. After an admin handoff, require the intended user to repeat sign-in and verification.
3. Call [Global Discovery](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/discovery-service) with its own token. Select an enabled instance for the verified principal and target tenant. Require trusted commercial origins. Environments available solely through delegated administration are excluded. Acquire a separate [delegated organization token](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/authenticate-oauth). Match [WhoAmI](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/whoamiresponse?view=dataverse-latest) to the discovered organization and bind its Dataverse user. A one-row metadata read distinguishes trace denial from an empty result. Run the checks automatically. On Open revalidate the binding, permissions and target before committing the environment to that tab.
4. If permitted, read `organizations({organizationId})?$select=plugintracelogsetting` and display Off (0), Exceptions (1), All (2) or Unknown. Show the read timestamp. Failure of this optional probe must leave investigation available. [Organization properties](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/organization?view=dataverse-latest)

### Query plan

These are illustrative HTTP shapes for the server adapter. Resolve the API base from the verified target, encode values once and use typed builders. All Dataverse operations in this module are reads. Use `Accept: application/json` and OData 4.0 headers.

**1. Find a bounded set of hits.** Use a half-open UTC window over creation time so adjacent searches have no shared boundary. Include only active filters. A complete ID search takes a separate equality path.

```http
GET /api/data/v9.2/plugintracelogs?$select=plugintracelogid,organizationid,correlationid,requestid,createdon,typename,messagename,primaryentity,depth,mode,operationtype,pluginstepid,performanceexecutionstarttime,performanceexecutionduration&$filter=createdon ge 2026-05-12T09:30:00Z and createdon lt 2026-05-12T09:45:00Z and depth ge 3&$orderby=createdon desc,plugintracelogid asc
Prefer: odata.maxpagesize=100
```

**2. Check exceptions when requested.** For an exception search or a correlation being opened, take bounded chunks of already authorized row IDs and project only ID and `exceptiondetails`. Stream the response. Compute presence and optional phrase match after policy masking, then discard the text. Do not send bulk stacks to the browser. When a row is missing, blocked or over the byte budget, keep it unchecked or unavailable. Never translate an incomplete check into zero exceptions.

```http
GET /api/data/v9.2/plugintracelogs?$select=plugintracelogid,exceptiondetails&$filter=(plugintracelogid eq 6b8921e3-39a1-4f91-a813-999c7123ffd4 or plugintracelogid eq 64a198ea-39a1-4f91-a813-999c7123ffd3)
```

Use up to 25 IDs per chunk initially. Prioritize the selected row and viewport. Follow all returned pages within budget. For phrase searches keep a checked-row count and fetch more metadata pages on request, including when a page has no matches. Use exact or prefix filters for short structured columns after validation. Avoid broad memo filters and leading wildcards. [Query anti-patterns](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/query-antipatterns) · [OData filters](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/query/filter-rows)

**3. Expand using only the scoped correlation.** No search window, depth, message, mode, text, request ID or exception predicate survives this transition. The organization is fixed by the verified tab scope. For a request lookup, first resolve its matching correlation choices. For a row lookup, retrieve the row, then expand if possible. Pin this scope-verified anchor even if it falls beyond a page limit. Count the anchor within the sample budget, label the partial sample and deduplicate by row ID when its page arrives.

```http
GET /api/data/v9.2/plugintracelogs?$select=plugintracelogid,organizationid,correlationid,requestid,createdon,typename,messagename,primaryentity,depth,mode,operationtype,pluginstepid,performanceexecutionstarttime,performanceexecutionduration,performanceconstructorstarttime,performanceconstructorduration&$filter=correlationid eq 5c17be32-ec17-4747-93c2-5b98feac1384&$orderby=createdon asc,plugintracelogid asc
Prefer: odata.maxpagesize=250
```

**4. Inspect one row.** Request the field for the selected tab only. Verify returned scope, correlation and row ID before release. Render exception text after policy checks. The equivalent trace request substitutes `messageblock` for `exceptiondetails`.

```http
GET /api/data/v9.2/plugintracelogs(6b8921e3-39a1-4f91-a813-999c7123ffd4)?$select=plugintracelogid,organizationid,correlationid,exceptiondetails
```

**5. Resolve a registration on demand.** When a step GUID exists, read `sdkmessageprocessingsteps({pluginstepid})?$select=name,stage,rank,modifiedon` once per distinct selected step in the current session. Label this **Current registration**. The step could have changed or been removed since the trace. Never infer historical ordering from the current rank. [Registration step properties](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/sdkmessageprocessingstep?view=dataverse-latest)

### Paging, freshness and load

- Use deterministic ordering with a unique final key. Follow the exact `@odata.nextLink` with the original page-size preference. Validate origin and path, never reconstruct the token or accept a paging URL from the client. Avoid `$skip` and mixing `$top` with paging. [Dataverse paging](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/query/page-results)
- Start with 100 metadata hits per search page and 250 per correlation page. Automatically fetch up to 1,000 correlation rows or 8 MiB of metadata, whichever comes first. Continue explicitly up to a 5,000-row interactive ceiling. At a hard stop say “Limited”, keep an accessible sample and show the reason. These are product budgets, independent of service limits.
- Cap each exception scan at 200 rows or 2 MiB of decoded text before requiring continuation. Limit individual detail rendering to 128 KiB and distinguish viewer clipping from possible source truncation. Check content length while streaming, including decompressed data.
- Allow two concurrent upstream reads per user and organization, one ordered chain per paged query. Propagate cancellation on navigation. Honor `Retry-After` on 429 across that user's work. On transient 5xx or network errors, retry idempotent reads at most twice with jitter. Stop automatic waits after a 20 s interactive budget. If the server asks for longer, show the remaining cooldown and respect it. [Service protection](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/api-limits)
- Default to manual refresh. An opt-in 15 s watch mode runs only for the focused correlation, stops after five minutes, pauses on throttling and never overlaps reads. Re-read the correlation to capture late arrivals. A successful refresh replaces the old snapshot. During a partial refresh show the previous version as stale and keep the two sets separate. Paging is not a transactional snapshot.

## 07 · Contracts for the first build

Expose a versioned same-origin API at `/api/v1`. Internal read requests with complex or sensitive criteria use POST and anti-forgery validation. No write method is forwarded to Dataverse. Trace endpoints require a signed-in owner and a verified environment. Consent handoffs use a separate one-time transaction.

| Route | Input | Output |
| --- | --- | --- |
| `GET /environments` | Owner session | Private saved environments with account hints and risk classification |
| `POST /environment-flows` | Intent to add, switch account, reconnect or open, tab context and customer or saved target | Bound flow and any required Microsoft challenge |
| `POST /consent/start` | Customer directory and fixed app | Independent administrator handoff with no authority to open an environment |
| `GET /environment-flows/{id}/candidates` | Verified flow identity | Eligible targets from delegated discovery |
| `POST /environment-flows/{id}/verify` | Selected candidate or saved environment | Automatic organization and trace access checks, status and confirmation requirements |
| `POST /environment-flows/{id}/open` | Verified flow, expected workspace generation and any required confirmation | Atomically saved or reused entry and verified scope for the tab |
| `POST /workspaces/{id}/disconnect` | Owned workspace | Release the active scope for that tab |
| `DELETE /environments/{id}` | Owned entry and dependency checks | Forget only the owner's saved environment |
| `POST /targets/resolve` | Shared target reference | Recipient's compatible environment or generic setup guidance |
| `POST /traces/search` | Scope handle, typed ID or window and structured filters | Search handle, revision, grouped matches, checked counts, fetch state and opaque continuation |
| `POST /traces/open` | Scope handle, correlation ID or row ID, optional selected row | Investigation handle, revision, nodes, groups, links, metrics and coverage |
| `POST /traces/continue` | Scope, handle, revision, continuation, task kind | Next search page, expanded investigation or exception-check delta |
| `POST /traces/detail` | Scope, investigation, execution ID, allowed section | Policy-filtered text or current step data with availability state |
| `POST /traces/report` | Scope, handle, revision and allowed dimension | Aggregates over exactly that visible snapshot with denominators |
| `POST /traces/export` | Scope, investigation, revision | Reauthorized sanitized JSON attachment or refusal |

Return an immutable snapshot per revision. Reject stale or foreign cursors. Bind a random server-side cursor to owner, principal, session, workspace, verified target, generation, normalized query, purpose, next page or unchecked queue, and a 10-minute expiry. Cache no phrase in a cursor. Require it again for a continued phrase scan, validating against a session-bound digest. Duplicate retries of a page must not duplicate rows. Drop responses for earlier environment generations.

**Selected fields from an open response.** The following extract shows the child execution, with other nodes and request groups omitted for brevity. Durations are milliseconds. The policy version makes any future changes to inference auditable.

```json
{
  "schemaVersion": 1,
  "revision": 3,
  "correlationId": "5c17be32-ec17-4747-93c2-5b98feac1384",
  "coverage": {
    "fetch": "exhausted", "loaded": 4, "checked": 4,
    "currentSetting": "all", "historicalCompleteness": "unknown"
  },
  "metrics": {
    "knownRequests": 3, "maxDepth": 3, "syncWindowMs": 270,
    "syncUnionMs": 262, "exceptionRows": 3
  },
  "selected": {
    "id": "6b8921e3-39a1-4f91-a813-999c7123ffd4",
    "requestId": "102ba508-7277-4955-9708-8227dab8bfd3",
    "type": "ResolveRate", "message": "RetrieveMultiple",
    "table": "productpricelevel", "mode": "sync", "depth": 3,
    "startUtc": "2026-05-12T09:42:00.090Z", "durationMs": 60,
    "exception": "recorded", "traceText": "notRequested",
    "caller": {
      "kind": "inferred", "policyVersion": 1, "provisional": false,
      "parentId": "64a198ea-39a1-4f91-a813-999c7123ffd3",
      "candidateIds": ["64a198ea-39a1-4f91-a813-999c7123ffd3"],
      "reasons": ["SYNC", "ADJACENT_DEPTH", "STRICT_CONTAINMENT"]
    }
  }
}
```

**Failures.** Use Problem Details with a safe error code, retry guidance and an independent Studio support ID. Map invalid input to 400, expired sign-in to 401, insufficient permission to 403, inaccessible or expired row to a generic 404, superseded revision to 409, expired continuation to 410 and throttling to 429. Return a partial result with an explicit warning if a later page fails transiently. Clear protected content on revoked access. Never relay an upstream exception body as an application error.

## 08 · Security and sharing

**Authorization is the intersection of Studio policy and Dataverse access.** Apply both on every read. Use customer-controlled access with the narrowest practical trace table privilege. Validate actual access with representative accounts. Never use a shared privileged identity to recover missing trace text.

| Capability | Default behavior |
| --- | --- |
| Explore traces | Verified owner and verified environment and account plus delegated Dataverse read. Return only projected metadata and exception state. |
| Read exception details | Additional Studio detail policy plus successful delegated read. Mask sensitive patterns and limit output. |
| Read trace lines | Explicit Trace messages action with detail policy. Accept Dataverse's column restriction. A null result stays unavailable or empty. |
| Inspect current step or setting | Attempt only authorized, narrow reads. Optional denial does not break the investigation. |
| Export summary | Separate export policy. Recheck the row set and scope. Deny on visibility changes until refresh. |
| Edit, delete or execute | No route, permission request or connector operation in the viewer. |

### Controls

- Use secure HTTP-only session cookies, suitable SameSite settings for the sign-in flow, anti-forgery checks, HTTPS, a restrictive content security policy and `Cache-Control: no-store`. Restrict framing and referrers. Use no third-party scripts on diagnostic pages. [ASP.NET Core anti-forgery guidance](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)
- Never accept an arbitrary upstream host, redirect, OData string, field list, token or continuation URL. Parse GUIDs and UTC bounds, limit string length, escape quoted literals, allowlist operations and compare returned organization IDs with verified scope.
- Treat plug-in output as untrusted. Render plain text, suppress automatic linkification and strip control characters except tabs and line breaks. Mask known credential and personal data patterns before display. Masking is imperfect. Keep raw bodies out of telemetry, exception logs, crash reports, caches and session replay. If policy forbids handling free text, disable scanning and detail at the server.
- Audit access decisions, pseudonymous customer and organization keys, action, pseudonymous principal, outcome, row-count bucket and timestamp under a restricted retention policy. Suppress HTTP paths containing IDs, query strings, diagnostic payloads and authorization headers from default instrumentation. Clear active content on idle expiry, sign-out, organization or account switch or authorization loss.

### Two ways to hand off a case

**Open under the recipient's identity.** Use `/#/target/{targetRef}/traces/{correlationGuid}/row/{traceGuid}`. The reference identifies a versioned cloud, customer tenant and organization. Resolve only against the recipient's own verified environments. If no exact match exists, offer generic setup without disclosing the target. Never match by display label or change the active customer automatically. Reauthenticate where necessary, verify permissions and query live. History may retain IDs. Links convey no permission and may expire.

**Share a sanitized snapshot.** Export only a version, export time, fetch and capture warnings, relative intervals, mode, depth, exception state, anonymous local aliases for requests, types and executions, and link reasons using those aliases. Exclude raw IDs, organization URL, stack traces, business values, type names and free text by default. Show a preview and record the export event. Keep the resulting file under the organization's diagnostic-data handling policy.

## 09 · Reporting and richer correlation

### Reports from a bounded search

Every report carries environment, UTC range, structured filters, a flag for text filtering with the phrase omitted, rows scanned, rows matched, exception checks completed, capture warning and page status. Report on either matching rows or one expanded correlation. Keep those populations distinct. Clicking a count opens the contributing rows with the same filters and revision.

| Question | Computation | Guardrail |
| --- | --- | --- |
| Which plug-in appears in the most incidents? | Count distinct nonempty correlations with an exception by type, step and message. Show uncorrelated rows separately. | Multiple steps may report one propagated exception. |
| Where is time spent? | Per type, table, message and mode show valid duration count, median, p95 and max. Use nearest-rank p95, `ceil(0.95 × n)` in sorted values. | Suppress p95 for fewer than 20 samples. Include sample size, time window and a link to the slowest case. |
| Which paths merit review? | Distribution of observed depth and repeated type/message/table combinations across increasing depths. | Label as repetition. Require review before calling it recursion. |
| How reliable is the sample? | Display loaded, checked, untimed, unknown mode, unresolved, ambiguous and distinct known request counts. | No environment-wide failure percentage from exception-only, incomplete or filtered trace logs. |

The pilot answers questions about visible records. Month-over-month reporting requires a separately governed source. Before adding an archive, establish retention, deletion, data residency, individual access rules, cost and the permitted field list. Prefer aggregate snapshots without text when historical performance is the only requirement.

### Optional Application Insights integration

The first release borrows the investigation workflow from Application Insights. For cross-service investigation, add a separately authorized Azure Monitor provider. The built-in Power Platform export requires a Managed Environment and has a documented 24-hour delivery SLA. It cannot be a dependency for immediate diagnosis. [Export prerequisites and timing](https://learn.microsoft.com/en-us/power-platform/admin/set-up-export-application-insights)

1. Configure an administrator-approved mapping from organization to resource and environment discriminator. Verify that the viewer also has delegated access to that telemetry. Keep the adapter disabled when scope cannot be proven, especially for shared resources.
2. In a sandbox, run a controlled request and inspect `dependencies` of type `Plugin`, `requests`, `exceptions` and SDK dependencies. Check whether `customDimensions.correlationId` is populated and agrees with the native trace. Validate each supported schema and resource before enabling the join. [Dataverse telemetry events](https://learn.microsoft.com/en-us/power-platform/admin/telemetry-events-dataverse) · [Microsoft correlation dimension example](https://learn.microsoft.com/en-us/dynamics365/guidance/resources/cs-dataverse-appinsights#most-failed-plugins-query)
3. For a dedicated, verified resource, this diagnostic query finds telemetry candidates for the synthetic ID. In production supply typed parameters for the ID and time bounds. Use the query dialect appropriate to the resource.

```kusto
let correlation = guid(5c17be32-ec17-4747-93c2-5b98feac1384);
dependencies
| where timestamp between (datetime(2026-05-12T09:37:00Z) .. datetime(2026-05-12T09:47:00Z))
| where type == "Plugin"
| where toguid(tostring(customDimensions.correlationId)) == correlation
| project timestamp, operation_Id, operation_ParentId, id, name, duration, success
| order by timestamp asc
```

4. Pivot from a matched dependency into its telemetry operation and use source-provided span IDs and parent IDs within that operation. Draw these as **Recorded in telemetry**. Matching a correlation associates a group. It cannot uniquely associate repeated executions. Keep unmatched or ambiguous spans in a separate lane and exclude them from native counts. Do not equate `operation_Id`, HTTP request IDs, trace `requestid` and `correlationid` without validated evidence.
5. If plug-ins are owned by the team, add optional versioned diagnostics via [Dataverse ILogger](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/application-insights-ilogger). Record a generated invocation ID, correlation ID, request ID, depth, message, step, observed stage and an explicit parent invocation ID only when a tested propagation path provides one. For controlled cross-service calls carry a validated trace context. Never forward raw business content. A [parent execution context](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/understand-the-data-context#parentcontext) is useful diagnostic evidence but cannot by itself identify a particular trace row.

Only join instrumented invocation IDs with unique, scoped endpoints and a validated schema. Reject self-links, cycles and duplicate IDs. Persist the evidence source with each link. If a later system job or external operation starts a new correlation, require an explicit bridge to navigate between investigations. Timing similarity alone is insufficient.

## 10 · Delivery and quality gates

### Build sequence

| Stage | Deliverable | Exit test |
| --- | --- | --- |
| 0 · Prove the data | Two independently administered test tenants, member and guest accounts, two user roles, one instrumented test path | Compare expected requests and observed rows. Record the actual start precision, mode, ID behavior, text access and paging. Decide whether time inference can be enabled. |
| 1 · First vertical slice | Approved shell, Add environment, sign-in, discovery, automatic verification, Open, Switch account and exact correlation lookup | Open the same UI in independently administered tenants. Confirm the active account and organization. Preserve an existing investigation when a new attempt is denied. |
| 2 · Investigation | Bounded search, correlation list, Waterfall, Operation tree, Executions, inspector and refresh | Verify the approved layout, visible exception drill-down and synchronized selection. Pass fixture and paging tests. |
| 3 · Cross-tenant pilot | Reports, sanitized export, reauthorized links, accessibility, budgets, audit and support runbook | No sensitive payload in diagnostics. A second user sees only their own permitted evidence. Approval, denial, revocation, isolation, load and failure gates pass. |
| 4 · Optional extensions | Telemetry, explicit invocation links, current step browser, governed trend reports | Prove identity mapping and source isolation before showing any cross-source links. |

Build the environment lifecycle and investigation contracts together. Use the [UI baseline](Dataverse-Studio-v4.html) for interaction checks and the [companion walkthrough](Dataverse-Studio.html) for fixture reasoning. Paste the fixture correlation `5c17be32-ec17-4747-93c2-5b98feac1384` into a fixture-backed reader, select `ResolveRate`, navigate to `CalculateLine` and `RepriceOrder`, then integrate the verified cross-tenant connector and delegated adapter. Keep the fixture reader out of production configuration.

### Test matrix

The [contract fixtures](examples/trace-cases.json) contain native-shaped fields plus a test-only `alias`. Compare unordered memberships and ordered rendering separately. All examples use synthetic data.

| Test | Required result |
| --- | --- |
| `fault` | Four executions, three requests, three exception rows, inferred A → B → C. V is a peer. Window 270 ms, union 262 ms. |
| `overlap` | C has two candidates, B and X. No chosen caller. If X arrives on the last page, selection stays on C and the earlier link is withdrawn. |
| `async` | A 250 ms sync window and separate E at +30 s for 80 ms. No auto-parent. E's exception remains visible. |
| `sparse` | One D3 row, unresolved caller, missing trace text, known duration, null sync window. No fabricated earlier depths. |
| Shuffle, duplicate and retry | Permuting input and repeating one ID leave results unchanged. Retried work with a different ID remains visible. |
| Time and mode | Tied endpoints, coarse precision, negative or zero durations, unknown modes and DST transitions cannot create a false link or negative bar. |
| Scope | Equal GUIDs in two environments, null or zero IDs, forged cursors, stale tabs and mid-request switches cannot leak or merge records. |
| Account isolation | Opening the same organization under a second account reuses one saved entry. Each tab keeps its own verified identity. Failed switches preserve authorized data. Successful switches reject old reads and handles. |
| UI baseline | Compare Contoso Production, Fabrikam Development and Northwind Sandbox. Sidebar and header agree. A guest is identifiable. Inspect reveals the selected exception on a laptop. Both themes and narrow widths keep the investigation usable. |
| Coverage | Exceptions-only capture, date boundary, null trace text, optional step denial, expired row and last-page failure yield distinct states. |
| Safety | HTML and credential-like text stay inert and masked. No configuration fields in outbound projections. No trace text, tokens or raw IDs in default export or app telemetry. |
| Interaction | Keyboard-only selection, narrow view, zoom, Back, local filtering and accessible table preserve the same selected ID, coverage and metrics. |
| Resilience | Simulated 401, 403, 429, transient 5xx, out-of-order responses and cancellation respect scope, retry budgets and visibility. |

### Live validation and release

**Sandbox experiment.** With approval for a nonproduction environment, record the prior tracing setting. Have an administrator temporarily enable All for controlled nested, sibling, failed and asynchronous calls. Capture independent test IDs and UTC timestamps. Compare execution starts and durations with known call boundaries. Repeat under Exceptions and with a non-admin reader. Test rollback and delayed arrivals. Restore and verify the original setting in a cleanup step even if tests fail. Keep only sanitized test observations.

**Pilot targets, subject to measurement.** At 10 concurrent investigators, target p95 under 2 s for the first 100 metadata hits and under 3 s for a 250-row waterfall on a warm regional connection. Measure separately from authentication and exception scanning. Target under 100 ms for local selection/filter changes at 1,000 rows. Exercise the 5,000-row limit with virtualization and a dense overlap case. Require zero incorrect definitive caller links from native rows and zero cross-scope data exposures. Test whether a support engineer can locate and explain the pricing exception in under two minutes.

**Deployment.** Run schema, unit, fixture, browser, access-control and log-redaction tests in CI. Build one versioned package. Deploy to a restricted staging slot, qualify member and guest accounts in two independent tenants, verify customer consent and disclosures, then promote to a public HTTPS host such as Azure App Service. Separate development, test and production app registrations and environment registries. Protect certificate material and session keys. Before adding replicas, share protected token and session state appropriately or require new sessions on failover.

**Operate and roll back.** Record counts and latency by operation, throttling, page interruptions, authorization denials, ambiguous links, missing timing and export actions. Alert on sustained read failures or elevated throttling. Stop watch mode first during load incidents. Disable inference independently if precision changes. Disable the telemetry adapter independently if mappings drift. Roll back the web package and clear sessions on a bad release. The viewer requires no Dataverse schema rollback.

### Decisions before building

| Decision | Proposed starting point | Revisit when |
| --- | --- | --- |
| Hosting and trust | Hosted web, cross-tenant organizational sign-in and per-tab environment access at launch | Validate customer data processing terms and cloud availability. Revisit desktop for workstation-only processing or private networks. |
| Trace coverage | Read on demand, conservative time inference behind a precision check | Exact lineage or longer retention becomes essential |
| Sensitive evidence | Delegated access, optional restricted details, sanitized export only | Security approves a different diagnostic sharing policy |
| Reporting horizon | Current loaded search or one correlation | Teams need reliable long-term trends across retained telemetry |

The first useful investigation requires cross-tenant sign-in, customer consent, verified environment access and isolation from day one. Native request groups, executions and depth remain useful even when timing-based caller suggestions are disabled.
