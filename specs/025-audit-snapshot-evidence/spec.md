# 025 · Reconstruction and Snapshot Compare

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 4 · P68 · Prerequisites — [024](../024-audit-deleted-records/spec.md)

## Required behavior

- **Snapshot Compare.** At launch, compare two audit events, two dates and times, or a past state with the current record. Show the evidence for each field and flag gaps in coverage.
- **Historical values.** Label each inferred value and link it to the recorded evidence. A *Recorded only* filter hides inferences and keeps gaps visible.

## AT54 · Acceptance

At 09:00 the account has £25,000 recorded. At 13:00 the checked interval supports an inference. Recorded only hides it. An intervening gap makes it unknown. A masked or truncated value cannot prove equality or change.

Run deterministic tests for clears, absent columns, lookup IDs versus labels, choices, amounts and currency, date behavior, conflicting values, ambiguous ties, deletion, restoration and record reuse.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
