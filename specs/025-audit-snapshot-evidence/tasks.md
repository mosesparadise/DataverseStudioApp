# 025 · Delivery record

- [x] AE025-T01 · [Specify P68 and AT54](spec.md) for reconstruction and snapshot compare.
- [x] AE025-T02 · Evidence and shared UI — document [the design](plan.md) and exercise the first failing acceptance case.
- [x] AE025-T03 · Integrate reconstruction and snapshot compare after [024](../024-audit-deleted-records/spec.md). Keep the disabled path compatible.
- [ ] AE025-T04 · Run deterministic tests for clears, absent columns, lookup IDs versus labels, choices, amounts and currency, date behavior, conflicting values, ambiguous ties, deletion, restoration and record reuse.

**Local progress.** All three comparison modes use typed evidence. Unknown values, ties, clear events and partial intervals have deterministic tests. Currency changes and date precision need expanded fixtures.

Record automated results in the [shared evidence log](../Audit-Explorer.md). Live and operational outcomes belong in [the release record](../031-audit-release-readiness/live-validation.md).
