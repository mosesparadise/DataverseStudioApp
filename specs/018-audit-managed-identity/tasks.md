# 018 · Delivery record

- [x] AE018-T01 · [Specify P61 and AT47](spec.md) for human identity and service reads.
- [x] AE018-T02 · Identity and web — document [the design](plan.md) and exercise the first failing acceptance case.
- [x] AE018-T03 · Integrate human identity and service reads after [016](../016-audit-tool-access/spec.md). Keep the disabled path compatible.
- [ ] AE018-T04 · Test with scripted issuers and isolated stores in `Studio.Web.Tests`. Require live evidence on two independent test tenants before enabling managed access for a pilot. Carry forward Feature 005 gates.

**Local progress.** Protocol 1 requires a separate human access token. Scripted service tests exercise delegated and assigned reads. Live guest and assigned access remain unqualified.

Record automated results in the [shared evidence log](../Audit-Explorer.md). Live and operational outcomes belong in [the release record](../031-audit-release-readiness/live-validation.md).
