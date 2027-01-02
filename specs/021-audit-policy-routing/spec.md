# 021 · Enforce processing and outage rules

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 2 · P64 · Prerequisites — [018](../018-audit-managed-identity/spec.md), [019](../019-audit-field-protection/spec.md), [020](../020-audit-policy-portal/spec.md)

## Required behavior

- **Configurable hybrid processing.** Administrators choose where each managed environment reads and masks audit data. Assigned service principals always use the enterprise service. Standalone connections run locally.
- **Policy service outages.** By default, pause the affected managed environment immediately. Administrators can allow existing masked results to remain visible for up to five minutes from the last successful policy check.

## AT50 · Acceptance

Require service processing while a direct batch is in flight. Old results and counts disappear. Restart with new authorization and fresh coverage. An outage pauses immediately unless the approved grace period applies to existing masked results.

Use fake clocks and delayed responses in host and API tests. Compare identical fixture outputs on both paths. Verify that a local certificate or secret cannot move to the service and an assigned app never switches to direct access.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
