# 032 · Audit Explorer investigation accuracy and privacy

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Verification](tasks.md)

This corrective slice extends AT46, AT48, AT51, AT52, AT54 and AT56. It applies to the shared desktop experience. Verify the packaged WPF host using the existing, authorized development history. Preserve the opt-in flag, authorization and read-only boundary. No new tenant writes, telemetry, publication or credential changes.

| Case | Acceptance |
| --- | --- |
| AE32-01 · Comparison | Compare before an initial update with after the next one. With Recorded only and Changed only, a single recorded change remains visible after pin, save and reopen. Distinguish the filtered count from the comparison scope and label a recheck based on fewer pinned events. Never persist raw values or replace missing evidence with guesses. Legacy cases open safely. |
| AE32-02 · Table auditing | Action 102 remains visible as a table audit setting change with the original action code. It is not a record update, trace candidate or field-history gap. With seven row events and one settings event, a six-match field scan checks seven rows and completes. A real detail denial still creates a gap. |
| AE32-03 · Exact interval | Reopening or editing a search preserves both UTC boundaries including seconds and fractions. Include an event just before the end, exclude one at the end, and reject reversed or over-limit intervals. Editing one boundary keeps the other exact, independent of workstation time zone. |
| AE32-04 · Private correlation | One recorded transaction spanning two records shows two events and two distinct records in normal mode. In Privacy mode show the event count with a hidden-count label, never zero from withheld IDs. Do not expose an ID, stable alias or hidden counter to compute this. |
| AE32-05 · Private shell | While Privacy mode is active, remove account and environment labels, addresses, initials and identifiers from global controls, titles, accessibility names and navigation. Protect pending transitions. Keep sign-out and explicit exit available. Normal chrome returns after a successful exit. |

Scope includes regression coverage through the host, renderer and IPC where affected. Managed deployment, additional tenants and other identities remain separate qualification tasks.
