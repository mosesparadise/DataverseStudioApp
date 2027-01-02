# 023 · Technical plan

**Owner.** Evidence and trace integration. **Dependencies.** [022](../022-audit-progressive-search/spec.md).

Group same-environment audit rows by recorded transaction ID, extend a selected group across permitted records and explain scope expansion. Keep recorded relationships separate from current lookups. Add per-environment on-demand or automatic trace metadata lookup and a service-backed handoff in `DesktopSession.Reads.cs`, `Studio.Web` and Trace Explorer.

## Design constraints

**Correlation.** A transaction is established by a nonempty recorded transaction ID within the same environment. A relationship needs a named source and observation time. A trace suggestion lists matching facts and uncertainties. Never equate an audit transaction ID with a trace correlation ID. Identical timestamps may support presentation order but cannot prove execution order.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
