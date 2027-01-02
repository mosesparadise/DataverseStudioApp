# 032 · Delivery record

- [x] Specify [AE32-01 through AE32-05](spec.md) from the previous live report.
- [x] AE32-01 · Comparison options, evidence scope, compatibility and bridge tests.
- [x] AE32-02 · Configuration classification, field scan and inspector tests.
- [x] AE32-03 · Exact range round-trip and boundary tests.
- [x] AE32-04 · Private transaction summary and normal counts.
- [x] AE32-05 · Private shell, transitions and restoration tests.
- [x] Build a fresh WPF package. Check runtime composition, archives and viewer inventory.
- [x] Repeat the saved investigation, normal transaction and field and deletion queries.
- [x] Recheck private transaction counts and shell labels on the running WPF host.
- [x] Rebuild Avalonia and Electron and repeat all five checks on the same controlled history.

## Verification on 2027-01-02

The previous renderer and Electron policy failed the initial six focused checks. The [current suite](../Audit-Explorer.md#automated-checks) passed 744 checks across the six .NET projects, desktop renderer, Electron policy, client, portal and prototype. Counts exclude reruns. The WPF package SHA-256 is `B11211770CAA102620BF94841120695874724BA1AEFF02D2A2A096F7ABAC52CF`. The WPF and Avalonia viewer inventories matched the tested bundle. The initial live run covered WPF.

| Case | Automated coverage | Live WPF result |
| --- | --- | --- |
| AE32-01 | AuditPinTests, renderer and Electron policy. Legacy loading, stale access, immutable pins and explicit Changed only. | Passed. One visible field out of 29 persisted on pin. After reopening both filters and the same recorded change survived, with one of two fields shown and the narrower evidence scope explained. |
| AE32-02 | AuditConfigurationTests, AuditReaderTests and renderer. Denied details still count as gaps. | Passed. Eight summaries included a table change. The field scan checked seven record events, found six matches and left no unavailable or pending rows. |
| AE32-03 | Chromium in a DST-observing zone, seven fractional digits, range limits and reader rejection at the exclusive end. | Passed. The original and new investigations retained seconds and milliseconds on both boundaries through review and editing. |
| AE32-04 | Two distinct record IDs in one transaction. The private host projection retains the group and omits both IDs on transition and fresh search. The UI reports a hidden record count. | Passed. The normal group showed two events and two known records. Privacy mode showed **2 events · Record count hidden** before and after a fresh cross-record search. Two matches, zero unavailable, zero pending. |
| AE32-05 | Renderer DOM, accessibility tree, title, controls, delayed exit and stale recheck after a paused entry. | Passed. The window title was generic. The shell showed **Environment hidden** and **Account hidden**. The accessible labels withheld the connection and record identifiers. Both inspectors masked old and new values. Sign out and Exit Privacy mode remained available. |

## Avalonia and Electron

Both local win-x64 Release builds passed runtime, package contents and viewer inventory checks. Their viewer SHA-256 inventory matched the WPF build at `D2EF020288D63AA8A32236871A0E594F257764AA949C3AE544BF6D5A10E5807C`. The repeat run passed 149 desktop, 133 reader, 33 renderer and 16 Electron policy tests. Those 331 results are reruns within the earlier suite.

| Case | Avalonia | Electron | Observed in both live sessions |
| --- | --- | --- | --- |
| AE32-01 | Passed | Passed | The loaded and pinned comparison showed 1 of 29 fields. A fresh local save and reopen retained both filters, both recorded endpoints and the 1 of 2 rechecked scope. Avalonia also reopened the WPF case. Electron reopened the Avalonia case. |
| AE32-02 | Passed | Passed | Eight summaries included Table auditing changed (102). Six matches across seven checked records with no pending or unavailable details. |
| AE32-03 | Passed | Passed | Both UTC bounds kept seconds and milliseconds through reopen, scope change, rerun and editing. |
| AE32-04 | Passed | Passed | Two known records in normal mode became **2 events · Record count hidden** in Privacy mode. The group survived a fresh cross-record search with no gaps. |
| AE32-05 | Passed | Passed | Generic titles, hidden environment and account, no visible connection or record identifiers in the accessible controls, hidden actor and four masked values in each of the two inspectors. Sign out and Exit Privacy mode remained available. |

The record lifecycle, two-event, two-time and current comparisons and deletion attribution agreed across hosts. The chosen update returned no relationship reference or nearby trace. Only those empty states were exercised. User-enabled Privacy mode stayed on. Exit and delayed transition checks remain automated.

The [qualification log](../031-audit-release-readiness/live-validation.md) tracks remaining routes. The live checks used existing synthetic development history. No changes to tenant settings, records or privileges were needed during the repeat run.
