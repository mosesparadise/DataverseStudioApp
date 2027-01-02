# 027 · Delivery record

- [x] AE027-T01 · [Specify P70 and AT56](spec.md) for protected local investigations.
- [x] AE027-T02 · Desktop and storage — document [the design](plan.md) and exercise the first failing acceptance case.
- [x] AE027-T03 · Integrate protected local investigations after [026](../026-audit-field-lifecycle/spec.md). Keep the disabled path compatible.
- [ ] AE027-T04 · Test interrupted writes, older formats, restart, corruption, expiry while open, offline cleanup, revoked permissions and forgetting an environment. Keep trace bookmarks and credential cleanup unchanged.

**Local progress.** Protected local cases, explicit comparison pins, schema-only snapshots and fresh source checks have restart tests. Offline cleanup and prior-version migration remain open.

Record automated results in the [shared evidence log](../Audit-Explorer.md). Live and operational outcomes belong in [the release record](../031-audit-release-readiness/live-validation.md).
