# Dataverse Studio product requirements

**Plug-in Trace Explorer · Release 1.0 requirements · v4 interface**
Draft for product, engineering, security and support review. The first public release targets Microsoft Dataverse Online.

[Dataverse Studio v4](../Dataverse-Studio-v4.html) · [Technical design](Technical-Design.md) · [Feature 001 · Trace Explorer](../specs/001-correlation-investigation/spec.md) · [Feature 002 · Environments](../specs/002-connection-profiles/spec.md) · [Feature 003 · Investigation workspace](../specs/003-investigation-workspace/spec.md)

## 1. Product decision

Build **Plug-in Trace Explorer** as the first module of Dataverse Studio. A support engineer should be able to start with one failing plug-in, see the other visible executions in the same correlation, and explain what happened across requests, operations and depths. A colleague opening the investigation should see evidence under their own permissions.

The longer-term product is a common workspace for Dataverse diagnostics, administration and reporting. Release 1 proves that the environment selector, permission checks and investigation links can support that direction. It does not require a general extension marketplace or a suite of unfinished tools.

**Launch decision.** Dataverse Studio is a public alternative to XrmToolBox. Cross-tenant access is required in 1.0, including the first live pilot. Users can add independent customer environments without a publisher invitation or deployment change. They manage one list called **Environments**. Account selection happens inside that workflow. There is no separate account directory, named connection or authentication profile to maintain.

**Proposed release choices.** Offer a hosted web application with private saved environments and delegated live reads in the Microsoft commercial cloud. Support organizational accounts, including an existing invited guest in a customer directory. Keep Dataverse read-only. Consumer-only sign-in, sovereign clouds, cross-cloud connections, environments accessible solely through [delegated administration](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/discovery-service#limitations), unattended access and third-party extensions are outside the initial scope. No plug-in changes, Azure Monitor or warehouse are required.

**UI decision.** [Dataverse Studio v4](../Dataverse-Studio-v4.html) defines the layout and interactions. It consolidates the earlier prototypes into a single offline experience. Version 4 identifies the design iteration. Release 1.0 identifies the first hosted product. The earlier previews remain historical references. New live users start with **Add environment**. Verified tabs can start in **Trace Explorer** or open an authorized link. Keep all live access, policy and retention checks below, including on paths demonstrated with sample identities.

## 2. The problem and the users

An exception on an order update can surface several levels above the plug-in that recorded a pricing error. Searching only for the failed operation can omit the context. A flat list also makes it easy to count propagated errors as separate incidents, add nested durations together or mistake a delayed job for slow synchronous processing.

| Primary user | Question to answer | Evidence of a useful result |
| --- | --- | --- |
| Support engineer | Which execution should I inspect first and what can I share? | Reopens the matching row with its surrounding context, identifies an actionable exception and sends a safe link. |
| Plug-in developer | Which messages, tables and registered steps participated? | Navigates requests and depths, compares candidate callers and recognizes where the evidence ends. |
| Platform administrator | Is capture adequate, and who can see diagnostic content? | Distinguishes a capture gap, an access restriction and a query failure without changing tracing. |
| Engineering lead | Which steps recur in slow or exception-bearing cases? | Opens the rows behind a bounded report and can explain the sample and exclusions. |
| Consultant or managed service provider | Can I work in two customer directories without confusing their Sales Test environments? | Uses a local account in one tenant and a guest identity in another. Both tabs keep their own account and evidence. |
| Customer identity administrator | What am I approving, and how can I stop access? | Reviews the publisher, permissions and data handling, applies tenant policy and can revoke the connector without affecting another customer. |

### Product vocabulary

- **Studio owner** is the identity signed in to Studio. Only that owner sees their saved environments across customer directories.
- **Resource tenant** is the Microsoft Entra directory of the Dataverse organization. It can differ from both the Studio owner's sign-in tenant and the selected account's home directory.
- **Environment** is one private entry per Studio owner, cloud, resource tenant and verified Dataverse organization. The card uses the discovered customer name, environment, URL and classification. It can show a private display name and favorite flag, previously verified account hints and the last successful selection. A second account never creates a second card.
- **Active account** is the verified member or guest used to read Dataverse in this tab. Its identity belongs to the resource tenant. The same email may identify different tenant-local users. An account change cannot replace the Studio owner.
- **Workspace** is the current tab's verified environment, account and permitted actions. Two tabs may use different accounts in the same environment. A saved entry or last-used hint alone grants no access.
- **Correlation** is a set of accessible trace records sharing a nonempty correlation ID inside one verified cloud, resource tenant and organization. Matching IDs across customers have no relationship.
- **Request** is a message request identified by its request ID within a correlation. Several plug-ins can participate in one request.
- **Operation** is the message and, where present, the primary table, such as `Update salesorder`. A custom API may have no table.
- **Execution** is one observed trace record. A repeated execution has its own identity even if the plug-in and request are the same.
- **Depth** describes the execution stack level. A **caller** is an execution that may have initiated a nested operation. The [native trace schema](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/plugintracelog?view=dataverse-latest) has no explicit parent execution identifier. Depth narrows the possibilities.
- **Investigation** identifies one correlation and an optional selected execution, or an independent trace row without a correlation. Saving a reference preserves where to return.
- **Saved view** is a named search and sort order. Applying a view reruns discovery for the active account, so its results can change.
- **Comparison** displays two separately authorized investigations. Each side retains its own timeline and evidence. Comparing does not create a causal link.

## 3. Release scope and priorities

**Must** means the pilot and public release require the behavior or its stated safe fallback. **Should** means the capability can be withheld under a documented feature or policy decision without breaking the core investigation. A disabled feature must disappear or clearly explain its status. A single-tenant build cannot satisfy the launch criteria.

| Release | Included |
| --- | --- |
| First usable slice | Open one known correlation against synthetic data. Inspect the execution list, request groups, depth, timings, exceptions and possible callers. |
| Pilot and public launch essentials | Self-service cross-tenant onboarding, customer consent and denial recovery, member and guest access, one Environments list, inline account switching, automatic access checks, exact and recent search, correlation expansion, inspection, accessible views, safe refresh, coverage warnings, links, bounded reporting, private structured search views and comparison between compatible investigations. |
| Conditional pilot features | Timing-based caller suggestions when validated, exception phrase search, current registration lookup, watch mode, environment configuration exchange, account activity history and sanitized JSON export. |
| Later releases | Application Insights or System Jobs evidence, instrumented call links, long-term historical reporting, team workspaces, metadata and solution tools. |

**Excluded from release 1.** No replay, trace deletion, setting changes, step registration edits, arbitrary query execution, background harvesting, automatic root-cause verdict or automatic joins between distinct correlations. A future module that changes data needs its own preview, authorization and audit design.

### Delivery order

All three priorities belong to the offline v4 review. They identify the order of work. **Must** and **Should** below govern the hosted release. Demo-only scenarios test behavior with synthetic evidence.

| Priority | User outcome | Release check |
| --- | --- | --- |
| P0 · Workspace | Recognize the active customer, test access, switch accounts and return safely. | Verify identity, tab isolation, consent recovery, production confirmation and denied-access behavior first. |
| P1 · Investigation | Reproduce a search, inspect the exact event and compare equivalent executions. | Prove correct row membership, explicit uncertainty, isolation and performance arithmetic. |
| P2 · Experience | Find a representative scenario, see recent workspace activity and reuse environment configuration. | Validate synthetic cases, configuration privacy and the boundary between sample and live data. |

### Interface baseline and live scope

| Surface | What the first release must deliver |
| --- | --- |
| Studio shell | Preserve the dark navigation rail, neutral panels, compact rows, teal selection and status labels in both themes. Observability includes Overview, Trace Explorer, Analytics and Compare. Workspace includes Investigations, Saved views and Environments. Include Settings and an offline Learning area with Scenario library. |
| Header | Provide Quick find, an environment menu with customer, target and a visible PROD or Unknown label when applicable, plus an adjacent Account control showing the active identity and access level. Provide tenant ID, verified URL and guest details on inspection. Header, rail and investigation agree on the active scope. |
| Environments | Search one card per saved organization by name, tenant, URL or account. Filter by tenant. Allow aliases and favorites. Distinguish current and last-used accounts, sign-in needs and verified access. Provide Add environment, Accounts, Test, Edit, Reconnect, Disconnect and Forget environment. Surface configuration and Activity log where available. |
| Trace Explorer | Four summary cards and a search and filter bar sit above a correlation list and the selected investigation. Show coverage, execution count, request count and maximum depth. Open the selected execution in an inspector beneath the graph. Open Saved views beside Filters. Keep list, graph, inspector and comparison entry point synchronized. |
| Overview and Analytics | Reuse the authorized result set and reporting definitions. Every displayed trend needs a measured, scoped time series. Omit decorative sample charts and withhold unsupported metrics. |
| Investigations and Saved views | Reopen an authorized reference at the selected execution. A named view restores filters and sort for a new search. Both actions use fresh authorization and neither restores old evidence. |
| Compare | Offer selection from the investigation header and a dedicated route. Identify both operations, scope and capture limitations. Display elapsed time, a common waterfall scale, per-call differences and unmatched calls. |
| Settings and Scenario library | Settings cover theme and density. Live policy controls text access. The offline library provides searchable case cards, guided entry points and native fixtures. |

**Offline v4.** A new local workspace starts with Contoso Production, seven saved environments and Northwind Sandbox available to add. The full catalog spans four tenants and eight environments. Its 14-day synthetic archive starts with 5,612 correlation groups and 24,417 executions. The initial 15-minute window shows a subset. Changing the sample clock generates synthetic activity. No customer consent, sign-in or Dataverse request occurs. Browser-local choices and notes belong to this demo. Users must treat any local JSON import or raw diagnostic download as potentially sensitive.

**Hosted release.** Start without sample targets. Authenticate through Microsoft, offer rolling 3, 7 and 30 day searches plus inclusive custom dates up to 366 elapsed days and use only available evidence. Do not promise 14 days of retention. Demo identities, local trace-file import, raw diagnostic downloads, persistent browser notes, synthetic activity and access simulators are excluded. Only policy-approved sanitized JSON can carry trace-derived evidence outside the service. Configuration exchange has a separate, restricted schema. Do not display a local-only processing claim in the hosted app.

### What complete investigation means

The viewer must try to retrieve every accessible row for the selected correlation, subject to clearly stated limits. It cannot recover unrecorded or expired activity. Dataverse can record only exceptions or disable capture, batches trace lines, keeps the newest 10 KB of text, and normally runs a daily cleanup for records older than 24 hours. A trace may remain after rollback. [Microsoft tracing and logging guidance](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/logging-tracing)

For every investigation, show the current capture setting and observation time where permitted, metadata paging state, exception checks completed, and text availability for the selected row. All pages read means the query ended. Historical capture completeness remains unknown.

## 4. Core journeys

### A. Diagnose a failed order save

1. The engineer chooses **Sales sandbox**, selects a time window and searches for exceptions. If permitted, they narrow to “No active price”.
2. The search finds `ResolveRate` at depth 3. Opening it retrieves the correlation without carrying over the search filters. The same execution remains selected.
3. The investigation shows four rows over three requests. The engineer opens the exception, switches to **Operation tree** to see the three requests, and follows the possible caller to `CalculateLine` and then `RepriceOrder`.
4. They report that the price lookup recorded a currency-related exception and recommend checking the order's price list. They distinguish this evidence from a verified business cause.
5. A colleague opens a link under their own credentials. Back returns the originator to the previous search and page.

| Alias and plug-in | Request and operation | Depth | Synthetic interval |
| --- | --- | ---: | ---: |
| V, ValidateOrder | R1, Update salesorder | 1 | 0–12 ms |
| A, RepriceOrder | R1, Update salesorder | 1 | 20–270 ms |
| B, CalculateLine | R2, Update salesorderdetail | 2 | 45–215 ms |
| C, ResolveRate | R3, RetrieveMultiple productpricelevel | 3 | 90–150 ms |

For the precise synthetic case, A can explain B and B can explain C. V and A are peers in R1. The three exception-bearing rows belong to one correlation. Its observed synchronous window is 270 ms. Adding the overlapping durations produces 492 ms, which would overstate the observed window.

### B. Investigate possible latency

A developer opens **Account onboarding**. The synchronous executions span 250 ms. An 80 ms asynchronous execution begins 30 seconds after the first synchronous start. The developer checks the background exception without including its delay in the synchronous measurement. The UI does not identify an enqueueing plug-in without evidence.

### C. Investigate incomplete evidence

An administrator opens **Missing callers**. The viewer shows one depth-3 exception with a 60 ms duration, an unknown start and unavailable trace lines. It offers the recorded fields and explains the missing caller. The administrator can check current capture and permissions without granting elevated access or altering the environment.

### D. Add an environment and change accounts

1. Alex selects **Add environment** from the empty state, the top-bar selector or **Environments**. Alex chooses the customer directory and signs in with Microsoft as an authorized member or guest.
2. Studio discovers eligible environments in that directory. Alex selects **Contoso · Sandbox**. Studio checks the organization and trace read permission automatically. A successful empty result means the environment can be opened.
3. Alex reviews the account, customer, URL and classification and selects **Open environment**. Studio creates one private card and opens Trace Explorer. No manual test or naming step is required.
4. In a second tab Alex chooses **Accounts** on the same card or the header account switcher and selects a different approved identity. Only that tab changes on successful Open. The original tab retains its own selection and identity. Opening the same organization again reuses the card.
5. Selecting **Contoso · Production** prompts Alex to confirm the exact target and account with **Open production**. Cancel leaves the authorized sandbox investigation intact. An unclassified environment receives the same protection.

### E. Work across customer directories

1. In the [v4 prototype](../Dataverse-Studio-v4.html), open **Environments**. Alex Morgan is a Contoso member and a guest in **Fabrikam · Development**. Switch to Fabrikam. The sidebar, header, account indicator and investigation all change together.
2. Choose **Add environment** and select **Northwind · Sandbox**. In the demo, choose Sam Davis to see a denied trace read. Choose another account and open as Alex. The denial leaves Fabrikam intact until the successful switch. The demo uses a sample customer before account selection. Live discovery requires the selected customer's Microsoft sign-in first.
3. For a live directory requiring approval, the user shares the customer-specific instructions with its administrator. Approval permits a retry. The intended user authenticates again and passes the environment and trace checks. Other customers remain usable throughout.
4. When a colleague sends a Fabrikam investigation link, match the exact target under the recipient's own identity. A similarly named environment in another tenant cannot satisfy the link.

### F. Navigate directly to a failure

In the UI example, select **Update account** and inspect **ValidateAddress** at depth 3. **Inspect** reveals the Exception tab and puts the failure text in view. Move between **Waterfall**, **Operation tree** and **Executions** without losing the selected execution. Use **Context** for identifiers and **Evidence** for the basis of a relationship. Enhanced sample spans must never appear as observed Dataverse facts without equivalent source evidence.

### G. Reuse an incident search

A developer filters on the account table, a captured assembly version, a coverage state and a minimum execution duration. They name the view, mark it as a favorite and make it their default for this environment and account. Reopening runs a new search with the same criteria. Switching to a support account reveals only that account's views and permissions. Returning to the original account restores its default. A direct link or saved investigation opens its selected execution first.

### H. Compare a failed update with a healthy run

From **Update account**, the developer sees an address-service response at +614 ms in the instrumented **Events** tab. In **Compare**, they select the earlier healthy update of the same table. The earlier 2.4.0 sample spans 388 ms. The failing 2.4.1 sample spans 920 ms, an increase of 532 ms. They inspect timing changes and any added or removed calls. The result identifies where to investigate. It cannot establish that a release caused a failure.

### I. Practice with sample evidence

A new user searches the **Scenario library** for “retry”, opens the rate-limit scenario and checks the failed attempt and the subsequent asynchronous completion separately. The user can return to the library for an ambiguous caller or a truncated log. The library may show other simulated targets, but opening one still follows the environment review and account checks. Imported logs never become teaching content.

## 5. Functional requirements

Each row states observable acceptance criteria. The identifiers are stable across design, feature specifications and tests.

### Access and discovery

| ID | Priority | Acceptance criteria |
| --- | --- | --- |
| P01 | Must | After Studio sign-in, show only the owner's saved environments or a clear Add environment action. Show eligible targets for the chosen customer and account. Distinguish permission denial, empty discovery, no trace records and service failure. |
| P02 | Must | A committed environment or account change clears results, search drafts, investigation references, details, cursors and pending exports in that tab. Cancel prior work and reject late responses. Prompt before changing target through a link. |
| P03 | Must | Display current capture mode as Off, Exceptions, All or Unknown with observation time. A denied settings read leaves the trace viewer available. Explain why previous records may still exist. |
| P04 | Must | Accept complete correlation, request or trace row GUIDs with explicit type, braces or surrounding whitespace. Reject malformed or all-zero input before querying. Exact lookup ignores the recent window. If multiple correlations match a request, let the user choose. |
| P05 | Must | Default recent searches to 15 minutes by log creation time. Offer 1 h, 6 h, 24 h and custom start and end, initially capped at 24 h. Display zone and UTC. Support message, table, type, step ID, mode, depth range, minimum duration and permitted exception presence filters. |
| P06 | Must | Group loaded matches by correlation, with latest match, matched executions, distinct known requests, max known depth and checked exception counts. Show a row without a valid correlation individually. Preserve results, scroll and selected hit when navigating Back within the active session. |
| P07 | Should | Permit phrase search only for users allowed to read exception details. Match the masked text. Display checked and remaining counts, including when no match occurs on the first page. Never save the phrase in links, logs or persistent history. |

### Correlation and inspection

| ID | Priority | Acceptance criteria |
| --- | --- | --- |
| P08 | Must | Opening a hit starts an independent query scoped only to its verified environment and correlation. Include other messages, requests, modes, depths and rows outside the original dates. Pin the authorized selected execution even if its normal page has not arrived. |
| P09 | Must | Retain each distinct trace row once. Preserve repeated calls, retries and rows without request IDs. Show the original depth and unknown values. Keep missing request IDs out of the known request count. |
| P10 | Must | Waterfall, Operation tree and Executions share one selected row. Expose request grouping and actual depth across the views. The table is accessible without using the graph. Local visibility changes show visible and loaded counts without altering relationships or totals. |
| P11 | Must | Separate observed request membership from possible callers. Show unresolved, ambiguous, unavailable and independent async states with reasons. Do not bridge a missing depth, join by proximity alone or present an inference as a fact. |
| P12 | Should | Where timestamp precision is validated, show a unique possible caller as “Inferred”. Explain the depth and interval comparison, offer navigation in both directions and show alternatives when ambiguous. Downgrade a link if new rows invalidate it. |
| P13 | Must | Show synchronous, asynchronous and unknown modes separately. Expose each duration, start where available, offset, timed row count, longest duration by mode and observed sync window. Preserve untimed rows without drawing fabricated bars. |
| P14 | Must | The inspector displays full available IDs, type, message, table, mode, depth and execution and constructor timing. Show permitted exception text and trace lines on demand with local find. Offer previous and next checked exception. Distinguish recorded, none recorded, unchecked and unavailable. |
| P15 | Should | With permission, show the current step name, stage, rank and modification time. Clearly label the present-day registration. A denied or deleted step leaves historical evidence intact. |

### Reliability, reporting and handoff

| ID | Priority | Acceptance criteria |
| --- | --- | --- |
| P16 | Must | Expose loading, complete paging, more available, interrupted, hard limit and stale states. Display loaded count and remaining action. A transient failure on a later page preserves the authorized partial result and marks related links provisional. |
| P17 | Must | Manual refresh retrieves an independent result. Keep a selected execution by ID if present. If it is no longer visible, clear its text and show “Record unavailable”. Never silently select a replacement. A known access revocation clears protected content immediately. |
| P18 | Should | A user can watch one focused correlation every 15 seconds for up to five minutes. Pause when hidden or throttled, stop on switch or sign-out, and never start a second overlapping refresh. |
| P19 | Must | Report on either matching executions or one opened correlation. Show scope, time bounds where applicable, filters with phrases omitted, checked counts, coverage and exclusions. Selecting a count opens its contributing rows in the same revision. |
| P20 | Must | Links identify one verified target through an opaque reference plus necessary trace identifiers. Reopen only under the recipient's own verified account in that environment and a fresh read. No name-based fallback, permission transfer, text or disclosure of inaccessible resources. |
| P21 | Should | An authorized user can preview and export a sanitized JSON summary. Exclude raw IDs, user and organization details, plug-in names, free text and absolute execution times. Preserve local aliases, relative timing and uncertainty. Revalidate access before download. |
| P22 | Must | Enforce separate grants for metadata, exception classification, text, optional enrichment and export. No elevation when a field is restricted. Explain null trace text without claiming the plug-in wrote nothing. |
| P23 | Must | Record access decisions, detail requests and exports without trace content, search terms or sensitive identifiers in routine telemetry. No module action may create, edit, replay or delete Dataverse records. |
| P24 | Must | Launch the explorer within a common Studio shell. A later first-party module can reuse the verified environment and navigation without implicitly acquiring permission to read trace details. |

### Environments and account switching

| ID | Priority | Acceptance criteria |
| --- | --- | --- |
| P25 | Must | Add environment starts in the shell or Environments. Select a customer directory, sign in through Microsoft and choose a discovered organization. The flow requires no account registration inside Studio, connection name or manually paired records. |
| P26 | Must | Save one private environment on successful Open. Re-adding it or using Switch account reuses the same card. Persist its last verified account as a convenience across sessions. Recheck access before use. Never switch any existing tab to the remembered identity automatically. |
| P27 | Must | Verify identity, tenant, organization and trace read access automatically. Show a ready, denied or recoverable state before opening. Only Open commits the change. No trace content appears in verification. Failed or cancelled attempts preserve the prior authorized workspace and last-used account. |
| P28 | Must | Keep sidebar, header, active card and investigation aligned with the current tab. Identify the verified account and tenant. Require explicit confirmation for production and unknown classifications. Two tabs can use different accounts for the same target without changing each other. |
| P29 | Must | Disconnect ends this tab's access and retains the saved entry. Forget environment previews affected workspaces and requires confirmation before clearing that owner's entry and associated active access across sessions. Other environments remain usable. Sign-out ends every tab in this Studio session. |
| P30 | Must | Reconnect verifies the same tenant and identity. Only an intentional account change can select a different identity. Never replace the Studio owner. Private environment entries and account hints cannot be transferred via links. |

### Public onboarding and customer boundaries

| ID | Priority | Acceptance criteria |
| --- | --- | --- |
| P31 | Must | Users from independent supported directories can sign in, add a customer by tenant ID and begin onboarding without a publisher invitation, customer-specific build or manual publisher allowlist. Explain unsupported accounts and clouds before sign-in. |
| P32 | Must | Allow a customer member, a different work account or an eligible B2B guest. Show the target directory ID and verified identity. Selecting a customer cannot replace the Studio owner. A guest must already have customer access. Never invite or provision a user automatically. |
| P33 | Must | Explain delegated access before consent. Support user consent where allowed and customer administrator approval where required, including first-time approval of Studio sign-in itself. Pending, declined, blocked and retry states leave unrelated workspaces usable. Approval requires a fresh verification by the intended user. |
| P34 | Must | Discover only environments available to the selected account in the selected tenant. Reject mismatched tenant, organization or endpoint. Offer retry, account change or administrator guidance for empty or blocked discovery. A typed address alone never authorizes access. |
| P35 | Must | Automatic checks and the final Open decision must apply to the same account, customer, target and tab. Verify that access remains valid at Open. Expired or changed evidence requires fresh checks. Distinguish sign-in, consent, guest policy, organization access and trace privileges when known. An empty successful read passes. |
| P36 | Must | Keep customer labels and exact target identifiers accessible during switching. Separate active tabs, search, rows, counts, history, reports, continuations, downloads and links even when environment names, users' email addresses and all trace IDs match. |
| P37 | Must | Show how to disconnect, forget a customer and revoke the enterprise application grant. On detected loss of access stop affected work, clear protected results and require fresh verification. Forgetting an environment or customer removes Studio references and access for that owner. It leaves Entra consent and customer roles unchanged. |
| P38 | Must | Before live public use publish the verified publisher identity, consent and admin guide, permission rationale, data processing location, retention and deletion terms, privacy notice, terms of use and support channel. Explain that access is delegated and this module performs reads only. |

Microsoft documents that users without the System Administrator role receive null for `messageblock`, while access to `exceptiondetails` follows table permissions. The metadata and exception investigation remains useful without trace lines. [Restrictions on sensitive columns](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/logging-tracing#access-to-sensitive-columns)

### User interface and interaction

| ID | Priority | Acceptance criteria |
| --- | --- | --- |
| P39 | Must | Implement the reference shell, environment cards, theme and density controls and Quick find. Both entry points to Environments reflect the same active target. The new-owner, signed-out, loading, approval, denied, unavailable, empty and ready states have distinct messages and next actions. |
| P40 | Must | Show Correlation groups, Observed executions, Groups with exceptions and P95 execution duration above scoped filters. Selecting a hit opens the split investigation. Inspect reveals the selected exception and moves focus to its details. Trace messages, Exception, Context and Evidence remain reachable for applicable rows. Explain unavailable text. |
| P41 | Must | At laptop width keep the list and investigation side by side. At narrow width stack or progressively reveal them with an accessible return to the same list position. Preserve active customer, identity, selection, readable timing, visible keyboard focus and essential actions in both themes. Never rely on color or hover alone. |

### Consolidated workspace requirements

| ID | Priority | Acceptance criteria |
| --- | --- | --- |
| P42 | Must | Use adjacent environment and account controls. Show classification and the active identity in text. Search cards by alias, customer, tenant, host or account. Allow tenant filtering, private aliases and favorites without changing verified target identity. |
| P43 | Must | Keep reusable account choices inside the environment. Show the current account separately from remembered accounts, with access level and member or guest status where known. Verify a new selection before changing tab context. Account sign-out and forgetting an account each explain the affected access. Neither chooses a fallback principal. |
| P44 | Must | **Test** reports the intended target and account, metadata availability, diagnostic text permissions and capture status separately. Indicate unknown, unavailable and denied outcomes. Testing cannot open a workspace, expose diagnostic bodies or grant access. Automatic verification still runs on Open. |
| P45 | Should | Offer an owner-private record of recent environment actions and results. Limit fields and retention. Transfer a configuration template containing only format, version, label, tenant hint and environment origin. Require review and normal verification. Exclude accounts, secrets, claims, favorites, session data and trace content. |
| P46 | Must | Evaluate all execution filters on a single visible execution before grouping. Include assembly version and coverage when supported, with explicit unknowns. A trace cannot inherit another row's depth, table, duration, mode, version or exception. Expanding the correlation must keep summary and report counts unchanged. |
| P47 | Must | **Saved views** supports up to 30 named views per account and environment, favorites and one optional default. Names must be unique within that scope ignoring case and contain 1–80 characters after trimming. Preserve all accepted filter values, time mode and sort. Apply against fresh data. Never persist a report subset. Explain excluded criteria before saving and require confirmation for any exclusion. |
| P48 | Must | Where authorized evidence exists, support business reference search, record and customer context, initiating user, async job, captured version and timestamped events. Show source and missing-field state. Keep raw trace text separate. Never fabricate event times, reconstruct missing trace lines or substitute current registration for a historical version. |
| P49 | Must | Compare two distinct visible correlations under the same active environment, account and policy. Require matching root message, primary table and known execution mode, plus compatible evidence coverage. Show why no comparison is possible. Never combine unrelated records into one graph. |
| P50 | Must | Display both durations and exception counts subject to policy, separate sync and async timing, align waterfalls and show version changes, added and removed calls and duration differences. Match full type, operation, table, mode and occurrence. Preserve unknown timing. Explain limitations when repeated calls or incomplete evidence make pairing uncertain. |
| P51 | Must | Reopen the original bookmarked execution when available. Scope investigations, notes where enabled, view names, defaults, view favorites and badge counts to the authorized environment and principal. Clear comparison, drafts, list and cached details on successful scope changes. No fallback to a different user or record. |
| P52 | Must for demo | Provide 15 searchable guides with current or all sample environment scope, explicit evidence limitations and a route to the associated investigation. Retain the native fixtures, rate-limit cluster and sample activity control. Keep simulation and imported datasets separate from live access. |

**Saved search privacy.** The offline demo allows a nonempty search value to be remembered only by explicit choice. Warn that this stores it locally. For live data, keep permitted structured criteria in the owner's secured service-side preferences. Never persist exception phrases, free-text queries, raw trace IDs, organization identifiers copied from searches or customer data in the view. A live user can omit unsupported values explicitly or cancel. A view cannot broaden a restricted search silently. Use opaque scope keys for ownership.

### Application access for interactive investigations

These requirements extend the Microsoft sign-in flows in P25, P34 and AT22. Microsoft remains the Studio sign-in method. The investigator chooses who reads Dataverse after signing in. [Feature 005](../specs/005-application-access/spec.md) defines verification and release evidence.

| ID | Priority | Acceptance criteria |
| --- | --- | --- |
| P53 | Must | One private environment card supports Microsoft, direct application and assigned application access. Show the acting identity and effective permissions in the tab. Discovery remains mandatory for the Microsoft path. |
| P54 | Must | Allow a resource tenant, commercial environment URL and application ID without personal discovery. Verify the organization, application user, policy and metadata read before review. Failed or abandoned setup preserves other authorized work. |
| P55 | Must | Accept a secret or password-protected PFX in authenticated setup on both host types. Offer approved local certificates only where the process can use them, and approved Key Vault signers where configured. Remember is an explicit personal choice. Forgetting a credential keeps the card. |
| P56 | Must | A verified human System Administrator can enroll and rotate an application, require assignment in one environment and nominate scoped Access Managers. Managers can grant and withdraw access within a ceiling. Assignment uses the recipient’s Studio tenant and object IDs. |
| P57 | Must | Apply Metadata, Classify or Detail per investigator and application, capped by customer policy and Dataverse. Reject revoked and superseded access, including direct attempts for the same person and app. Management alone grants no diagnostic access. |
| P58 | Must | Switch only clears the investigation. Switch and reopen carries just the current correlation within the same verified environment. Reconnect pins this tab’s caller. Keep diagnostic text out of automatic reloads. |

The first increment requires an interactive owner. Background jobs, scheduled reports and unattended connections remain outside its scope.

## 6. Reporting definitions

| Report | Population and calculation | How to use it |
| --- | --- | --- |
| Exception hotspots | Distinct known correlations with a recorded exception per type, step and message, plus a separate count of uncorrelated exception rows. | Inspect cases with repeated symptoms. A single case can appear under several steps. Never sum the groups to obtain unique incidents. |
| Duration distribution | Count valid execution durations by type, operation and mode. Show median, maximum and nearest-rank p95 for at least 20 values. | Inspect the slowest execution. State when an exception filter or incomplete capture biases the distribution. |
| Depth and repetition | Count recorded depths, unknown depths and repeated type, step, message and table combinations at increasing depths within a correlation. | Flag a pattern for investigation. Repetition alone cannot establish recursion. |
| Coverage | Loaded, checked, unavailable, unplaced, ambiguous, unresolved and unknown-mode counts. | Identify gaps before discussing performance or reliability. Withhold environment-wide failure rates and end-user latency claims. |

All counts describe the loaded sample. A filter that highlights rows inside the investigation leaves the report population unchanged. A new search or refresh establishes a new revision.

For the four summary cards use the current search revision. Count distinct nonempty correlation IDs, distinct matching trace rows, and distinct known correlations with at least one checked exception, respectively. Disclose uncorrelated rows separately. Indicate partial checks and show **Unavailable** when classification is forbidden. Use nearest-rank p95 over valid matching execution durations with at least 20 samples. Label a mixed-mode summary and keep the by-mode breakdown available. Otherwise show **Insufficient data**. No card includes context added only during expansion.

**Comparison arithmetic.** Label one investigation as baseline and the other as comparison. Report the signed change as comparison minus baseline. A baseline of 80 ms and a comparison of 120 ms produce +40 ms (+50%). With a zero baseline, show the absolute change and suppress the percentage. Unknown durations or missing counterparts have no difference. Compute synchronous windows independently for each side. Never sum nested calls or attribute asynchronous delay to the synchronous request. State the number of timed, untimed and unmatched calls.

## 7. Quality requirements and pilot measures

The following are proposed targets, with no measured baseline yet. The pilot should record results separately for complete and restricted data.

| ID | Measure | Proposed acceptance threshold |
| --- | --- | --- |
| Q01 | Investigation usefulness | At least 8 of 10 representative testers identify the pricing exception, the relevant request and the uncertainty of the caller within two minutes, unaided. Compare with the same task in the current workflow. |
| Q02 | Correctness | Every required scenario passes. Zero definitive native parent assertions, cross-scope merges, invented timestamps or duplicate rows from page replay. Results are invariant to page order. |
| Q03 | Responsiveness | At 10 concurrent investigators on warm regional sessions, p95 under 2 s for the first 100 metadata hits and under 3 s for a 250-row waterfall. At 1,000 rows, p95 local selection and filtering under 100 ms. Report authentication and detail checks separately. |
| Q04 | Accessibility | Complete Add environment, account switching, confirmation, search, expansion, row selection, exception navigation and sharing with keyboard alone. Provide visible focus, meaningful accessible names, status announcements and a table equivalent. Test at 200% zoom and 320 CSS pixels with no loss of essential actions. |
| Q05 | Privacy and isolation | Zero unauthorized text, cross-user responses or forbidden export fields across access tests. No secrets, trace text or raw search values in telemetry, persistent browser storage or error reports. |
| Q06 | Recoverability | Cancel, throttling, page failure, stale refresh, expiry and revoked access tests all reach their documented outcomes. An investigator can restart an expired investigation without signing in again if the identity session remains valid. |
| Q07 | Public launch qualification | Record passing member and guest journeys against at least two independently administered Entra tenants, including a tenant requiring admin approval. Zero cross-customer disclosures or wrong-target reads in success, failure and race tests. |
| Q08 | Reproducibility | All accepted view fields survive save and reopen within scope. Zero mixed-account preferences or comparison inputs. Invalid selections cannot trigger a broader query. |
| Q09 | Diagnostic integrity | Matching, repeated, missing and zero-duration comparison fixtures yield exact expected values. All 15 guides open the intended synthetic investigation or an explicit access prompt. Distinguish offline tests from live evidence. |

Measure task duration from the first usable search screen until the tester explains the evidence. Alternate task order across testers to reduce learning bias. Record task outcomes without collecting customer log contents. Capture technical timings from user action to usable result, retaining errors and timed-out requests in a separate failure count.

## 8. Acceptance scenarios

Use the [synthetic fixtures](../examples/trace-cases.json) for deterministic checks. Run the timing scenarios both with validated synthetic precision and with inference disabled. No customer trace export is needed.

| ID | Exercise | Pass condition |
| --- | --- | --- |
| AT01 | Open C from a depth-3, exception-only search in `fault`. | Four executions, three known requests and three exception rows appear. C remains selected. The window is 270 ms and the union of sync intervals is 262 ms. |
| AT02 | Return X on a later page of `overlap`. | C loses its provisional unique caller. B and X are listed, and neither is selected as C's caller. Selection remains C. |
| AT03 | Open E in `async`. | The sync window stays 250 ms. The 80 ms background failure appears at +30 s, independently of the sync chain. |
| AT04 | Open `sparse`. | Show a depth-3 execution, unknown start, 60 ms duration, no sync window, unavailable trace text and unresolved caller. |
| AT05 | Disable timing inference, shuffle records, replay a page and add a retry with a distinct ID. | Original groups remain, duplicate delivery adds no row, the retry adds one and no time-based link is drawn. |
| AT06 | Reuse IDs across organizations, reuse a request in two correlations and supply two empty correlation IDs. | No cross-environment merge, an explicit request choice and two independent uncorrelated rows. |
| AT07 | Check a slice with no phrase match, then continue into a matching page. Repeat with detail access denied. | The first slice allows continuation. The permitted match expands to its full context. Denied users cannot infer phrase matches or counts. |
| AT08 | Interrupt a page, throttle a read, refresh after deleting the anchor, then revoke access. | Loaded data stays labeled partial on interruption. The wait is respected. A removed anchor is unavailable. Revocation clears protected data. |
| AT09 | Open a link with reduced permissions and revoke export access after preview. | The recipient sees only permitted evidence. The download is blocked and the decision is audited. |
| AT10 | Compare a report at 19 and 20 valid durations, hide context and open the contributing rows. | p95 is withheld at 19. At 20, rank 19 is shown. Hiding rows does not alter the population. Each count resolves to its revision. |
| AT11 | Repeat the pricing journey with keyboard and screen reader, at narrow width and with only metadata access. | All essential evidence is reachable. Missing text is explained, focus follows navigation and Back restores the search. |
| AT12 | Switch environments while a slow query returns. Exercise optional step denial and an unknown capture setting. | No prior environment data appears. The shell remains usable and enrichment failure does not suppress traces. |
| AT13 | Start empty. Add Contoso Sandbox, open it again as another permitted account and start a new Studio session. | One card remains with a last-used hint. Opening requires current verification. No manually maintained credentials, account list or duplicate entry. |
| AT14 | While in Sandbox attempt a denied account change. Cancel a subsequent valid production or unknown-target prompt. | Active account, authorized selection and saved hint stay unchanged. No production trace content appears. |
| AT15 | Open the same environment in two tabs. Switch only tab B to a different authorized account while a request is pending. | Tab B clears earlier evidence and rejects its late response. Tab A remains bound to its account. The card stays unique. |
| AT16 | Reconnect with the wrong identity or return an unexpected organization during verification. | Abort before a trace query. No change to Studio ownership or saved target. Offer Switch account only as an explicit new action. |
| AT17 | Disconnect a tab. Reopen, cancel Forget environment, then confirm it with two tabs using the same target. | Disconnect kept the card. Cancel preserved access. Confirmation removes that owner's entry and clears affected tabs only. Dataverse and Entra remain unchanged. |
| AT18 | Open a colleague's link, expire the active account, reconnect, then sign out with two tabs open. | Only the recipient's access applies. Reconnect requires the original identity. Sign-out invalidates both tabs and their session handles. |
| AT19 | Start with two independently administered directories absent from the publisher's customer configuration. Require approval before Studio sign-in in B. | Members of each can complete onboarding after any required approvals through the same deployment. No publisher guest invitation, app redeployment or customer-specific registration is needed. |
| AT20 | Use a Contoso member as a Fabrikam guest. Switch Fabrikam to a customer member. Retry guest reauthentication with an unexpected account or tenant. | Two tenant-local principals remain distinct. One Fabrikam card remains. Reject the mismatch without changing the owner's identity or active workspaces. |
| AT21 | Allow user consent in A. Require admin approval in B, decline, retry, replay a callback, then approve. | Only a valid new attempt can resume B. Approval alone exposes no records. The intended B account must reconnect and pass its checks. A remains usable. |
| AT22 | Return no environments, a blocked guest, a disallowed app, a mismatched discovery tenant or organization, a denied trace read, then a successful empty read. | No arbitrary URL fallback. Only the last result passes. Give a safe next action and avoid guessing the underlying cause. |
| AT23 | Reuse environment name, correlation, request and row IDs across tenants. Switch mid-read, reuse a cursor and attempt an export in the wrong tab. | No mixed evidence, counts, stale text, successful cursor reuse or download. Both tabs retain the correct customer context. |
| AT24 | Open a customer link as a recipient with only a same-named target in another directory. Retry with a verified match, then retire the target. | No fallback by label or active account. Only the verified match can reopen. A retired reference discloses no target information. |
| AT25 | Trigger MFA, withdraw a tenant grant, detect denial, then forget that customer and sign out of Studio. | Reauthentication preserves identity. Denial stops affected reads and pending exports across tabs. Unrelated environments remain usable until Studio sign-out. Forgetting removes personal references. |
| AT26 | Review the public consent screens, permissions and privacy disclosures with a customer administrator. Exercise the support and offboarding instructions. | Both app identities and actual requested permissions match the published guide. The customer can identify and disable the appropriate grant. Evidence records no tokens or diagnostic content. |
| AT27 | Walk the reference at 1366 × 768. Switch Contoso to Fabrikam, add Northwind Sandbox, deny Sam, then open as Alex. In the Contoso example select Update account and Inspect ValidateAddress. | Every target indicator agrees. Denial leaves the current tab intact. On return to Contoso the selected exception is in view, and all three investigation views retain selection. |
| AT28 | Repeat the essential journey by keyboard in light and dark themes at 200% zoom and at 320 CSS pixels. Exercise Quick find, a denied sign-in, cancellation and Back. | The active target and account remain discoverable. No missing actions, clipped essential controls or focus traps. A screen reader announces changes. Returning restores focus and position within the same scope. |
| AT29 | Search saved environments by URL, tenant and account, star a favorite and rename it to a colliding alias. Switch between a member and guest in separate tabs. | Each card still identifies the correct tenant and verified host. Risk confirmation uses the real target. Neither account selection nor evidence crosses tabs. |
| AT30 | Test an account with metadata access only, an empty permitted table and a denied read. Sign out or forget one account. | Distinguish all states without reading bodies. No tab switches during Test. A removed account loses affected access without replacing it. |
| AT31 | Export and reopen a template. Alter the tenant, supply an unknown host, inject an account and inspect Activity log. | Preview only approved configuration fields. Reject unsafe targets and disregard untrusted grants. No automatic sign-in. History shows safe action metadata for its owner. |
| AT32 | Save a private note and view under one identity, then open the same organization as another account. Return to the original identity. | The second account sees no prior titles, notes, views, defaults, counts or selection. The first can reopen only its own still-authorized references. |
| AT33 | Search for `NormaliseContact` with minimum depth 3 in the nested validation example. Then search for `ValidateAddress` at depth 3. | The depth-2 row cannot match through a sibling. The depth-3 hit opens six executions. Only the matching row contributes to the selected search and analytics sample for that group. |
| AT34 | Save account table, captured version, coverage, time range, mode, depth and sort. Make the view a favorite and default. Reload, reopen and follow a direct link. | The view restores each accepted field and runs a fresh search. A specific link takes precedence. The view cannot restore a report subset, hidden field or prior session handle. |
| AT35 | Inspect the sample address validation, then a native log without events and the same sample with restricted detail. | The instrumented run shows HTTP 422 at +614 ms relative to execution start. Native logs have no invented chronology. Restricted users see no hidden events, protected business context or snippets. |
| AT36 | From the failed Update account, compare the healthy baseline. Try a sales-order update, different account, different mode or incompatible capture. | Only compatible candidates appear. Comparison uses full type and repeated-call order. The expected version change is visible when captured. An empty candidate set has a clear explanation. |
| AT37 | Compare calls of 80 and 120 ms, a zero baseline, missing timing, an unmatched plug-in and a delayed background job. | Show +40 ms and +50% for the timed pair. Suppress invalid percentages and differences. Added or removed calls are explicit. The sync window excludes background delay. |
| AT38 | Bookmark the second exception, switch screens and reopen. Withdraw access or remove the row during a comparison. | Selection resolves by execution identity. Unavailable evidence is cleared. A late response cannot repopulate either side or select another user's bookmark. |
| AT39 | Open all 15 guides, search “retry”, use current and all sample targets, and try an example under another account. | The intended guide and evidence are reachable with access checks. Unknowns remain visible. No guide enumerates a local import or requests a live trace. |
| AT40 | Refresh the sample environment, test the 14-day archive and inspect the hosted build configuration. | New samples affect only that environment. Recent searches still default to 15 minutes. No hosted sample reader, synthetic identities, raw downloads or increased live retention. |
| AT41 | Add a direct application outside personal discovery. Cancel once, then verify and open. | The previous authorized tab survives cancellation. Only the confirmed application reads metadata. SP01–SP04. |
| AT42 | Test all supported signers. Rotate one, forget another and restart. | Temporary credentials disappear. Saved credentials remain bound to their authorized target and current version. SP05–SP08. |
| AT43 | Assign two people different levels. Downgrade one while viewing detail. | Shared and direct access respect the same cap. Pending reads and stale management actions fail safely. SP09–SP12. |
| AT44 | Switch and reconnect in two tabs and qualify in independent directories. | Each tab keeps its own verified identity. Results are freshly authorized. Release requires the full SP13–SP18 evidence. |

## 9. Rollout and decisions

| Milestone | Evidence needed to proceed |
| --- | --- |
| Synthetic review | Compare the P0, P1 and P2 workflows against v4 on desktop and mobile. Explain the four native fixtures and demonstrate the guided scenarios. Verify scope changes, saved-view reloads, event provenance and comparison math with AT29–AT40. |
| Two authorized customer test tenants | Prove independent onboarding, consent and refusal, guest access and denial, recovery and revocation. Verify the native schema, role behavior, ordering, time precision, capture modes and asynchronous evidence. Restore any temporary administrative setting. Disable caller suggestions if precision is inconclusive. |
| Cross-tenant pilot | All Must requirements and quality gates including Q07 have recorded evidence. Conditional features are either verified or visibly disabled. Product, security and operations reviewers accept the remaining limitations. |
| Public release | Review pilot task results, latency distributions, access denials, throttling and unresolved links. Verify the publisher, customer guide and data handling commitments. Resolve release blockers and document support ownership and rollback. |

### Proposed decisions that need validation

| Decision | Starting assumption | Who should validate it and when |
| --- | --- | --- |
| Launch boundaries | Cross-tenant access is required. Hosted web, commercial cloud and organizational accounts are proposed implementation limits. | Product and identity leads validate supported account types and hosting regions before customer onboarding. |
| Diagnostic text | Metadata by default. Classification, details and export require separate policies. | Security and environment administrators before any live text processing. |
| Timing inference | Disabled in a new environment until bounds are justified. | Plug-in engineers during the controlled sandbox experiment. |
| Data retention | No historical trace store. Live links may expire. Define deletion and retention of private saved filters, labels, account hints and workspace activity before the pilot. | Operations and privacy reviewers before promising historical reports. |
| Load limits | Up to 1,000 automatic rows per investigation and 5,000 interactive rows after continuation. | Platform owner after representative load tests, including throttled responses. |

**Release blockers** include missing cross-tenant evidence, unverified publisher identity, unsafe consent handling, a wrong-tenant request or misleading active customer indicator, unauthorized visibility, a misleading definitive caller, silent truncation, cross-account notes or defaults, materially wrong metrics or misleading comparisons, or any Dataverse write initiated by the explorer. A failed timing experiment disables suggestions. It need not prevent shipping the observed request and depth views.

## Audit Explorer

This desktop-first capability extends the original web and trace requirements. The Windows release targets WPF, Avalonia and Electron with one shared investigation UI. The optional web administration portal manages enrolled clients and approvals. Browser investigations follow later. Existing trace controls and one environment per card stay intact. All Dataverse access remains read-only.

The adopted UI opens a date-filtered timeline, a compact table and an event inspector. Keep Transactions, Snapshot Compare, Field Lifecycle, Related Records and Investigation Summary in the same investigation. Return navigation restores the original selection only while the connection remains authorized. Keep test data out of production.

[Delivery record](../specs/Audit-Explorer.md) · [Quality and acceptance checks](Audit-Verification.md)

| ID | Requirement | Acceptance |
| --- | --- | --- |
| P59 | [Independent access](../specs/016-audit-tool-access/spec.md) | AT45 · An audit-only Microsoft user can open Audit Explorer when the trace probe returns 403. A trace-only user keeps Trace Explorer. A caller or organization mismatch closes the affected workspace. |
| P60 | [One protected record timeline](../specs/017-audit-record-timeline/spec.md) | AT46 · Open the credit approval, inspect time, operation and actor alias, and distinguish summary-only from no results. Selecting another environment while the request runs discards the late response. |
| P61 | [Human identity and service reads](../specs/018-audit-managed-identity/spec.md) | AT47 · Two people sharing an application retain separate authorization. A guest in the target tenant can perform a permitted read. A home-tenant mismatch, invalid audience or withdrawn assignment denies access without a direct retry. |
| P62 | [Classification, masking and Privacy mode](../specs/019-audit-field-protection/spec.md) | AT48 · A consultant hides Credit limit, reveals an allowed sample email and enters Privacy mode. All open originals disappear. A late completion cannot repopulate them. Leaving Privacy mode requires fresh authorization for any new reveal. |
| P63 | [Central administration and approvals](../specs/020-audit-policy-portal/spec.md) | AT49 · A delegated manager can mask a tax ID immediately. A relaxation remains pending until a target-environment System Administrator approves that exact version. Reject stale requests, self-elevation, cross-environment actions and unrelated application grants. |
| P64 | [Enforce processing and outage rules](../specs/021-audit-policy-routing/spec.md) | AT50 · Require service processing while a direct batch is in flight. Old results and counts disappear. Restart with new authorization and fresh coverage. An outage pauses immediately unless the approved grace period applies to existing masked results. |
| P65 | [Advanced search and coverage](../specs/022-audit-progressive-search/spec.md) | AT51 · With 1,000 candidates, 600 checked, 20 unavailable and 380 pending, show 42 matches so far. Resume without duplicate events. Finishing leaves the 20 gaps visible. Changing policy while paused invalidates the cursor. |
| P66 | [Transactions, relationships and trace handoff](../specs/023-audit-correlation/spec.md) | AT52 · Open the three-record approval. The timeline preserves the group and Back restores the original selection. A similar trace 200 ms earlier stays a suggestion. Empty transaction IDs, matching times and shared actors never create a recorded group. |
| P67 | [Deleted records and lifecycle boundaries](../specs/024-audit-deleted-records/spec.md) | AT53 · Find Account 23 by a prior credit value omitted from the deletion. Identify the supporting event and the later missing details. A failed current read alone is insufficient to declare deletion. |
| P68 | [Reconstruction and Snapshot Compare](../specs/025-audit-snapshot-evidence/spec.md) | AT54 · At 09:00 the account has £25,000 recorded. At 13:00 the checked interval supports an inference. Recorded only hides it. An intervening gap makes it unknown. A masked or truncated value cannot prove equality or change. |
| P69 | [Field Lifecycle and investigation navigation](../specs/026-audit-field-lifecycle/spec.md) | AT55 · For £5,000 → £9,000 → £5,000, show a return to the earlier value only with ordered, comparable evidence. A later gap and deletion interrupt the timeline. The user can pin the relevant change. |
| P70 | [Protected local investigations](../specs/027-audit-local-investigations/spec.md) | AT56 · Save a comparison, close Studio, reopen as its owner and recheck access. A current observation refreshes. A vanished event leaves a gap and the source-dependent copy stays withheld. Another local user cannot open the case. |
| P71 | [Sharing, retention and independent archives](../specs/028-audit-collaboration/spec.md) | AT57 · Share selected evidence with a colleague who has fewer rights. Private notes stay local. A third user with the same app and copied link is denied. Only separately authorized archives can outlive unavailable source access. |
| P72 | [Standard and internal reports](../specs/029-audit-masked-reports/spec.md) | AT58 · Preview and save the same case in all eight format and profile combinations. The current on-screen reveal never enters a file. Revoke export permission after preview and the save is denied. |
| P73 | [Host parity and build gates](../specs/030-audit-desktop-qualification/spec.md) | AT59 · From a clean checkout the same SHA passes both pipelines and produces the portal package and all three desktop ZIPs with verified checksums. Extracted hosts contain no test defaults, credentials, evidence or sample records. |
| P74 | [Live qualification, rollout and rollback](../specs/031-audit-release-readiness/spec.md) | AT60 · All three desktop apps reproduce an authorized investigation under each supported route. A restricted user sees only authorized summaries. With new features off, existing Trace Explorer and saved sign-in flows continue. |

The [five investigation regressions](../specs/032-audit-live-regressions/spec.md) extend AT46, AT48, AT51, AT52, AT54 and AT56. Users must be able to repeat a search at its original UTC boundaries, distinguish table settings from record changes and see which evidence supports a reopened comparison. Privacy mode must protect the desktop account and environment and explain when record counts are withheld.

[Event-level reveal](../specs/033-audit-event-reveal/spec.md) extends P62 and AT48. Users can temporarily reveal all permitted changes in one selected event. A cancelled request leaves the whole set masked. The action honors the caller's current reveal policy, leaves restricted fields protected and keeps originals out of other evidence views and reports.

Quality requirements Q10–Q17 cover isolation, disclosure, evidence integrity, progressive performance, availability, persistence, interface parity and release integrity. See [quality gates](Audit-Verification.md#quality-gates) for their acceptance conditions.
