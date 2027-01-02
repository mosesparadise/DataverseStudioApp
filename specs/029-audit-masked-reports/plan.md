# 029 · Technical plan

**Owner.** Reporting and desktop. **Dependencies.** [027](../027-audit-local-investigations/spec.md), [028](../028-audit-collaboration/spec.md).

Create one authorized reporting model and a protected native save path. Render PDF, XLSX, JSON and CSV from the same masked projection. Standard reports use scoped aliases and relative time. Authorized technical reports may include approved IDs, precise times and reviewed annotations.

## Design constraints

**Policy order.** Enforce the route first, then Dataverse permissions and available data, central classification and reveal ceilings, stronger user settings, temporary Privacy mode and purpose-specific restrictions. Apply the strongest applicable protection. A permitted screen reveal does not authorize searching hidden values, disclosure through a lookup label, persistence or export.

**Rollback boundary.** Disable new writers, routes and collaboration independently. Preserve policies, revocations, key access needed for deletion, expiry and reconciliation. Never revert a service-only environment to direct reads. Restore only a compatible store after replaying deletions. A downloaded report remains outside Studio’s recall capability.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
