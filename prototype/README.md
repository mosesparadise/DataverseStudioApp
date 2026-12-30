# Dataverse Studio v4

[Open the offline prototype](../Dataverse-Studio-v4.html) · [Product and engineering review](../docs/Review.html) · [Workspace acceptance scenarios](../specs/003-investigation-workspace/spec.md)

Open **Dataverse-Studio-v4.html** in Edge, Chrome or a recent desktop browser. The entire application is in that file. No server, account or installation is required. The prototype simulates directory and Dataverse access. It uses no Microsoft credentials and makes no network requests.

![The failed Update account investigation with context and an execution waterfall](trace-explorer.png)

## Five-minute investigation

1. Start in **Contoso · Production**. The selected **Update account** for **ACC-00941** has six executions across three requests. Select **Inspect** to open the first observed exception.
2. Open **Events**. The address check starts at +28 ms. At +614 ms the dependency returns HTTP 422 for a missing postal code. Use **Context** for the record and version and **Evidence** for the parent link. When timing was never captured the viewer preserves the original trace lines.
3. Use **Next** on the Exception tab. Select the bookmark icon to save the new selection with a note. Open **Investigations** to return to that execution.
4. Open **Compare**. The successful 388 ms baseline ran version 2.4.0. The selected 920 ms run used 2.4.1 and recorded three exceptions. The increase of 532 ms is an observation. A version difference alone does not establish a cause. Use the swap button, zoom both waterfalls, or select either bar to inspect the corresponding execution.
5. Search **NormaliseContact** with minimum depth 3. Its depth-2 row cannot match. Change the search to **ValidateAddress**. The matching execution opens with the five other executions in the correlation.
6. Clear the filters. In **Filters** choose table **account**, assembly **2.4.1** and coverage **Instrumented sample**. Choose the folder beside Filters, then **Save current view**. Name it, mark it as a favourite and make it the default. Reload to see the filters restored. A saved view records the filter definition. A bookmark points to a specific investigation.
7. Open **Switch account**, choose the **Support analyst** and confirm opening production. Verify that your earlier notes and views are absent. The analyst sees metadata only. Switch back to Alex to recover your work.

![The aligned waterfalls and the change from 388 ms to 920 ms](comparison.png)

## Practice with sample data

**Scenario library** offers 15 guided investigations. Search for **retry**, **recursion**, **timeout** or **missing**. The sample carrier incident opens 61 rate-limited correlations. The four native fixtures replace the in-memory import and demonstrate inferred callers, ambiguity, delayed work and sparse data.

![The guided scenario library](scenario-library.png)

| Environment | Groups | Executions |
| --- | ---: | ---: |
| Contoso · Production | 1,908 | 9,329 |
| Contoso · Sandbox | 521 | 1,244 |
| Contoso · UAT | 301 | 1,242 |
| Fabrikam · Production | 301 | 1,243 |
| Fabrikam · Development | 920 | 3,907 |
| Northwind · Service operations | 300 | 1,237 |
| Northwind · Sandbox | 1,060 | 4,976 |
| Adventure Works · Integration | 301 | 1,239 |
| **Initial archive** | **5,612** | **24,417** |

The demo clock starts at **28 December 2026, 10:42 UTC**. Trace Explorer initially shows 15 minutes. Choose **Last 14 days** for the full synthetic archive. In Contoso Production the initial Analytics report includes 273 groups with exceptions. Select a metric to see the contributing rows and open a result to see its context. **Refresh** advances the active sample clock by one minute and generates three more groups. **Settings → Reset local data** restores the initial sample and removes this browser's saved demo data.

## Try cross-tenant access

- Seven environments are saved initially. Choose **Environments → Add environment → Northwind** to add **Sandbox**. Try the restricted Sam Davis example, then verify Alex Morgan as a guest. The account control also lets you select a member or sign out without creating a second card.
- Try administrator approval, policy denial, an empty directory or an organization mismatch in the add flow. Approval requires the original user to retry sign-in. Each tab holds its own active account. Signing out preserves private views and investigations. Confirming Forget removes them for the affected account or environments.
- Use **Test** on a card to inspect organization, account, trace metadata, payload availability and capture coverage. Review the action in **Activity log**. Test does not grant access.
- Export an environment configuration and reimport it through **Import environment**. Review the catalog URL and label. The file carries the tenant hint and target metadata only. No account choice, credentials, claims or trace text are transferred.
- Saved searches are limited to 30 per environment and account, with one optional default. A nonempty search term requires explicit consent before saving locally. Report selections cannot be saved as filters. Avoid sensitive notes or search text. Browser storage and local identity choices simulate isolation and are unsuitable for protecting customer data.

## Import, export and persistence

**Import logs** accepts a JSON array of native plug-in trace records, a Dataverse response with a `value` array, or a
Studio diagnostic file with a `records` array. Use one organization per file, up to 20,000 records and 32 MB. The
importer does not fetch additional pages. The native examples in the **Scenario library** use the same import pipeline.
A new import replaces the previous local dataset.

**Export** can target the selected investigation, matching explorer rows or the entire active environment. JSON contains
native fields and correlation evidence. Reimport reconstructs a graph from the native fields. Enhanced sample
instrumentation, notes and UI state are outside that round trip. CSV contains execution metadata. **Preview sanitized
summary** replaces plug-in names and request IDs with aliases and omits raw IDs, timestamps and free text.

Imported rows stay in memory until replaced or reloaded. When browser storage is available, Studio remembers demo
choices, refresh counters, settings, saved views and investigations locally. A copied link carries identifiers and selection
state. Opening it requires access to the same dataset. Protect diagnostic files, copied links and any saved notes. Use
synthetic or redacted data when evaluating this prototype.

## Verification record

The v4 bundle passed 29 Node tests. The offline checks below used isolated Chromium sessions against the same HTML served from loopback. Browser profiles and local storage were kept separate from real accounts.

| Check | Observed result |
| --- | --- |
| P46–P47 · Same-row filters and private views | A depth-2 call could not match depth 3 through a sibling. The default account view retained table, assembly 2.4.1 and instrumented coverage across reload and manual application. |
| P43, P51 · Switch accounts | The Support analyst saw zero views and no Alex investigation. Switching back restored Alex's saved view and note. |
| P44–P45 · Configuration | Test and export appeared in Activity log. The exported JSON contained format, version, display name, origin and tenant hint. Reimport opened the review step. A guest could then add Northwind Sandbox. |
| P48 · Events | The sample showed +614 ms and HTTP 422. A native record without event timing displayed an explanation. |
| P49–P50 · Compare | The matching pair produced +532 ms (+137.1%). Swapping produced −532 ms (−57.8%). A single native correlation had no baseline. |
| P52 · Archive and reports | Contoso Production showed 1,908 correlations and 9,329 executions over 14 days. Drilling into groups with exceptions returned 273 groups. Searching for retry opened the throttling scenario. |
| Native diagnostic round trip | The pricing failure exported to JSON and reopened with four executions, one group, two inferred links and the original exception text. |
| Keyboard and layout | Ctrl+K opened Quick find. Escape dismissed it. The slash key focused trace search. Narrow checks included a 320 px viewport and a 390 px comparison. A 1366 × 768 desktop and 683 × 384 viewport were also checked. |

**Remaining release checks.** A reduced viewport does not test actual browser zoom. Complete the 200% zoom, screen-reader and full keyboard walkthroughs before declaring accessibility conformance. The offline build cannot verify Microsoft sign-in, real tenant consent, policy revocation or Dataverse permissions. The [two-tenant release criteria](../specs/002-connection-profiles/spec.md) and [workspace criteria](../specs/003-investigation-workspace/spec.md) describe the evidence needed for hosted release.

## Build and verify

From the repository root, run the following commands with a recent Node.js installation. No packages are needed.

```powershell
node prototype/build.mjs
node --test prototype/test/*.mjs
```

Edit [the sources](src/) and rebuild [the v4 bundle](../Dataverse-Studio-v4.html). The builder also embeds [the four native fixtures](../examples/trace-cases.json). It leaves the [previous prototype](../Dataverse-Studio-Prototype.html) intact. The [tests](test/) exercise the sample archive, cross-tab identity changes, filtered search, comparison, private views, export and import.

For loopback browser testing run `python -m http.server 58642 --bind 127.0.0.1` from the repository root and open [the local preview](http://127.0.0.1:58642/Dataverse-Studio-v4.html). Saved settings are specific to the browser and origin.
