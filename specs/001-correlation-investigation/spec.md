# Feature 001. Open and explain a correlation

**Dataverse Studio, Plug-in Trace Explorer**  
The [Studio environment preview](../../examples/Studio-Environment-Preview.html) is the UI baseline for this feature. The first live pilot requires [Feature 002. Environments and cross-tenant access](../002-connection-profiles/spec.md) and qualification in two independent customer directories.

[Product requirements](../../docs/Product-Requirements.md) · [Technical design](../../docs/Technical-Design.md) · [Four test cases](../../examples/trace-cases.json)

## 1. User outcome

As a support engineer investigating a failed Dataverse action, I can open a correlation, identify the executions that share it, and inspect the evidence for a possible caller. I can explain the difference between a recorded exception, a shared request, an inferred caller and an unknown cause.

The investigation engine tests use the synthetic correlation `5c17be32-ec17-4747-93c2-5b98feac1384` and its selected `ResolveRate` row. The engineer must explain why the pricing error deserves investigation and why the observed synchronous window is 270 ms. A separate visual walkthrough uses the preview’s **Update account** case and **ValidateAddress** exception.

### UI baseline

| Surface | Observable behavior |
| --- | --- |
| Studio shell | Preserve the dark navigation rail, light and dark workspace themes, teal selection accents, compact typography and persistent environment selector. The rail and header read the same active customer and environment. Keep the connected account and guest status visible in the selector. **Settings** controls theme and density. |
| Navigation | **Quick find** offers navigation, available actions and results within the active scope. **Overview** and **Analytics** use permitted counts from the current sample. **Investigations** holds authorized in-session references. Recheck access on reopen. **Environments** belongs to Feature 002. |
| Trace Explorer | Retain the four summary cards above search, time range, outcome and **Filters**. Use **Correlation groups**, **Observed executions**, **Groups with exceptions** and **P95 execution duration**. Compute them from the authorized search sample. Require at least 20 valid durations for live p95. Label partial coverage, suppressed values and unavailable classifications. Opening one hit cannot change the search population. |
| Investigation | Keep the sortable **Correlation groups** list beside the selected investigation on wide screens. Show the message and table, correlation ID, observed timing, execution and known request counts, maximum observed depth and coverage. Provide **Waterfall**, **Operation tree** and **Executions**. Use the tree for request groups with depth labels and support depth grouping in the table. |
| Inspector | Show the execution name, duration and **Trace messages**, **Exception**, **Context** and **Evidence**. Keep the inspector and visualization synchronized by execution identity. **Inspect** brings the relevant tab and permitted content into view, including below a sticky header. |

The preview governs interaction and appearance. The live recent search defaults to 15 minutes. The demo uses 24 hours. Exclude persistent notes, local JSON import, raw exports, simulated accounts and local-only claims from the hosted release. The only permitted download is a policy-approved sanitized JSON summary. Show enhanced dependencies or explicit parent links only when separately verified evidence exists. Native records must remain useful without instrumentation.

### Boundaries

| Included here | Covered separately |
| --- | --- |
| Exact correlation or selected row within a verified customer scope. A test host supplies equivalent synthetic context. | Feature 002 owns customer approval, Microsoft sign-in, discovery, automatic verification and opening an environment in the same release. Search and paging cover recent and request lookups. |
| Request and depth grouping, waterfall, accessible execution table, caller evidence and synthetic text inspection. | Registration enrichment, live role checks, phrase search, reports, sharing, watch mode and export. |
| Simulated continuation, replay, missing data, changed caller evidence and permission states. | Real service throttling, production session state and deployment. |

A demonstration with unrestricted synthetic text does not authorize production text access. The test reader must never be selectable in production.

**Required input.** Receive an immutable server-issued context for a single cloud, resource tenant, Dataverse organization, connected principal and Dataverse user, bound to owner, session, tab workspace, environment version, generation and policy. One saved environment per owner, cloud, tenant and organization can support different verified accounts in separate tabs. The displayed account comes from the current tab. A saved hint cannot authorize a request. Reject an absent or stale context. The domain receives authorized rows for exactly one scope established outside the trace payload.

## 2. Acceptance contract

The following scenarios refine P08, P09, P10, P11, P12 and P13. They cover the synthetic portions of P04, P14, P16, P17 and P22. F07 covers the investigation side of P36. F08–F10 cover P39, P40 and P41 with the verified environment supplied by Feature 002. Full live acceptance remains in the product test matrix.

### F01. Expand a selected hit

**Given** only C is visible as the result of a restricted search in `fault`, **when** the engineer opens it, **then** show V, A, B and C, three known requests and three exception-bearing rows when classification is permitted. Keep C selected. The original discovery filter must not suppress V. The engineer can open any other row and return to C.

**Verification** — AT01. Verify the reader received only the scope, correlation and optional anchor for expansion. Compare the known request groups to the full GUIDs in the fixture.

### F02. Distinguish membership and caller evidence

**Given** precise synthetic timing, **when** the engineer inspects C, **then** show B as an inferred caller with the containing interval and depth comparison. Following B offers A. V and A share a request and have no parent link to each other. Switching between Waterfall, Operation tree and Executions, including grouping by depth, preserves the selected execution. Highlighting only exceptions leaves the summary unchanged.

**Verification** — AT01 and AT11. Read the same explanation without color, a pointer or a tooltip.

### F03. Withdraw an inference when a page arrives

**Given** the `overlap` case without X on the first page, **when** the engineer opens C, **then** label B as provisional. **When** the next page adds X, **then** list B and X as possible callers and remove the unique caller. Keep C selected. Replaying the second page changes neither membership nor counts.

**Verification** — AT02 and AT05. Reverse page order and verify the same final graph. Compare by row IDs, independent of display aliases.

### F04. Separate delayed work

**Given** `async`, **when** the engineer selects E, **then** show the 80 ms exception-bearing background execution at +30 seconds. The synchronous window stays 250 ms. E has no inferred enqueueing parent. The accessible table conveys the offset, mode and duration.

**Verification** — AT03. The observed sync interval union equals 240 ms. The 10 ms gap has no assigned cause.

### F05. Preserve sparse and restricted evidence

**Given** `sparse`, **when** the investigation opens, **then** C retains depth 3 and a duration of 60 ms. Show no invented start, no time bar, no earlier levels and no sync window. Trace text is empty or restricted. A permitted exception remains readable.

**When** the current account loses detail and classification access, **then** clear the prior text, withhold classification counts and display only freshly authorized metadata. A disabled time policy on the complete `fault` fixture preserves its request groups without suggesting callers.

**Verification** — AT04, AT05 and the restricted-view portion of AT11.

### F06. Protect identity and selection

**Given** duplicate deliveries and repeated plug-in names, **when** one delivery repeats an existing row ID and another uses a distinct ID, **then** count one row for the repeated delivery and retain the distinct execution. Reject a whole page before merging if it contains a conflicting organization or has a foreign tenant binding. Two rows with empty correlations open individually.

**When** the selected execution disappears from a confirmed replacement snapshot, **then** clear its inspector and show an unavailable state. A late response for the prior selection cannot reinsert its text.

**Verification** — AT05, AT06 and the removed-selection portion of AT08.

### F07. Keep identical customer investigations separate

**Given** the [two customer bindings](../../examples/tenant-cases.json), load `fault` into two independent test workspaces. Clone the case per binding and substitute its organization on the case and every row. Replace C's message with the fixture's sentinel. Keep the environment label, correlation, request and trace IDs identical. Give Northwind detail access and Fabrikam metadata access only.

**When** both tabs open C, **then** each shows exactly four executions and three known requests. Only Northwind may receive its own marker. Fabrikam receives no text or classification counts. No combined result, merged caller or shared inspector is possible. Repeat with matching synthetic organization GUIDs to isolate tenant keying alone.

**When** an old Northwind detail response arrives after switching to Fabrikam, **then** drop it without modifying Fabrikam's selection or counts. Reject a Northwind cursor, link target substitution or download handle presented against the Fabrikam workspace. A failed switch leaves only the prior still-authorized workspace.

**Verification** — AT06, AT23 and AT24. Assert server responses, client state and rendered output independently. Also test the same target under a second owner or principal with fewer grants.

### F08. Inspect a failure in the reference layout

**Given** the reference sample in Contoso Production at 1366 × 768, **when** the user opens **Update account**, **then** the investigation shows six executions, three requests, maximum depth 3 and 920 ms observed. Keep the selected group visible in the results list. Its **First observed exception** banner identifies ValidateAddress. The banner is a navigation aid, never a root-cause verdict.

**When** the user selects **Inspect**, **then** expand the selected path, highlight ValidateAddress, move keyboard focus to its inspector and scroll the **Exception** tab and postal-code message into view. Changing view or theme preserves the group and row. With restricted detail, explain the missing text without exposing it to the browser. If chronology is inconclusive, omit the claim of being first.

**Verification** — P39, P40 and AT27. Compare the rendered hierarchy and interactions against the preview in both themes. Test the enhanced sample separately from the four native-shaped cases.

### F09. Follow the active environment and account

**Given** Contoso Production is open, **when** the user opens Fabrikam Development as Alex Morgan, **then** both the header and rail show Fabrikam Development. The selector identifies Alex as a guest. Clear the previous search, selected execution, inspector and pending responses before displaying Fabrikam evidence. Keep the other tab on its original customer and account.

**When** the user chooses **Environments → Switch account** for Fabrikam, **then** allow a verified member such as Riley Lee to open the same environment in this tab. Replace the previous investigation with a fresh authorized view. Keep one saved environment. A cancelled or denied attempt leaves the existing view intact only while still authorized. No separate account record needs to be created by the user.

**Verification** — P28, P36, P39, AT23 and AT27. Assert both rendered labels, allowed network requests and late-response rejection. The customer names in F07 deliberately differ from this UI walkthrough.

### F10. Complete the investigation without a pointer

**Given** keyboard and screen-reader use, **when** the user opens **Quick find** with Ctrl+K or Command+K, **then** they can reach Trace Explorer, focus search, open a result, navigate the visualization tabs and read the same timing and caller evidence in **Executions**. Escape closes a dialog and returns focus to its trigger. Announce selection, loading, denial and partial results. Show state with text and icons as well as color.

**When** the viewport narrows, **then** collapse navigation and stack the group selector and investigation. Keep environment and account reachable, wrap metric labels and confine horizontal scrolling to controls that require it. Preserve focus and selection across layout changes. Back restores the search only within the same authorized scope.

**Verification** — P41, Q04, AT11 and AT28. Exercise both themes, 200% zoom, a 390 × 844 phone and 320 CSS pixels. Compare the visible inspector with F08. Check focus, tab order and announcements manually alongside automated keyboard and layout tests.

## 3. Test oracle and clarification

Use `cases[].rows` as input and `cases[].expected` solely as an independent assertion. Never read expected outcomes to build the display. Resolve fixture aliases to row IDs for tests. Each inferred entry maps child to caller. Display arrows run from caller to child.

| Input | Precise synthetic timing | Disabled timing |
| --- | --- | --- |
| `fault` | A → B → C, V is a peer, 270 ms window, 262 ms union | Same rows and timing labels, no inferred edges. |
| `overlap` | A can explain B and X. C remains ambiguous between B and X. | No inferred edges. State that caller estimation is disabled. |
| `async` | A → B → C with separate D and E. | E remains separate. No inferred edges. |
| `sparse` | Unresolved C and null window. | The missing start remains the primary explanation. |

**Clarification outcome proposed for this feature.** Even when a candidate is unique, the label remains Inferred. Exact timestamp ties, unknown precision and unknown modes never justify a link. If there is no selected row, choose a deepest checked exception on the first usable result, then the first positioned row, then the earliest log creation with a stable ID tie-break. Keep selection stable as later rows arrive.

## 4. Working agreement for spec-driven development

Follow a lightweight [spec-driven development workflow](https://github.com/github/spec-kit/blob/main/spec-driven.md) for each independently testable change. The product document owns scope and targets. The technical design owns shared constraints and interfaces. This specification owns the feature's observable behavior. A feature plan should refer to those decisions and record only changes or local choices.

| Stage | Project-specific output and exit condition |
| --- | --- |
| Constitution | Agree once on a verified delegated customer scope per operation, read-only diagnostics, no invented lineage, explicit coverage and no sensitive logging. Reuse across features. |
| Specify | Describe one useful outcome, excluded work, stable requirement IDs and acceptance examples. This draft is the starting point. |
| Clarify | Resolve ambiguities that change expected results. Confirm the two timing policies, partial paging and restricted-text behavior before accepting the plan. |
| Plan | Map the feature to the domain component, test reader, interaction states and API contract. Record any deviations from the technical design. |
| Tasks | Order work around executable fixture assertions, grouping and timing logic, caller explanations, synchronized views, then browser checks. Assign each task a scenario ID. |
| Analyze | Check every scenario against a task and an expected test. Resolve conflicting defaults or missing coverage before implementation. |
| Implement | Build the smallest complete investigation. Report passed, failed, blocked and unrun tests separately. Update the specification when behavior changes. |

### Implementation tasks

| Task | Deliverable | Acceptance |
| --- | --- | --- |
| T01 | Define the tab-scoped input with Feature 002. Build the synthetic reader and fixture assertions, including mismatched and late deliveries. | F01, F06, F07, F09 |
| T02 | Implement scoped grouping, interval math, evidence labels and partial-result transitions. | F01–F06 |
| T03 | Build the shared shell, summary cards, filters, group list and linked investigation views. Bind selection and access to the current workspace generation. | F01, F02, F07–F09 |
| T04 | Implement the inspector, exception navigation, focus restoration, responsive layouts and theme switching. | F04, F05, F08, F10 |
| T05 | Run fixture, visual regression, keyboard and live two-tenant integration checks. Record build, scenario, result and review evidence without customer content. | F01–F10, AT23, AT27, AT28 and Feature 002 qualification |

**Definition of done.** Require automated evidence for F01–F10 and both timing policies, manual screen-reader and visual checks, and live qualification with Feature 002 before the first pilot. A reviewer can demonstrate why C changes from one possible caller to two. The production build excludes the test reader and simulated identities. Record synthetic and live outcomes separately. This specification does not certify that these checks have run.
