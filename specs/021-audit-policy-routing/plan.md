# 021 · Technical plan

**Owner.** Desktop host and service. **Dependencies.** [018](../018-audit-managed-identity/spec.md), [019](../019-audit-field-protection/spec.md), [020](../020-audit-policy-portal/spec.md).

Bind desktop and service reads to a verified policy revision. Resolve the permitted route for discovered, saved and directly entered targets. Apply central controls before service results leave the service and personal controls before rendering. Cancel and invalidate reads, handles, previews and reveals on access changes.

## Design constraints

**Scope.** Bind operations to verified tenant, organization, human operator where applicable, Dataverse caller, method, session generation, tool, policy revision and processing route. Treat host-issued investigation, cursor and item handles as temporary. Recheck before dispatch and before delivering results. Switching any bound subject invalidates prior handles.

**Policy order.** Enforce the route first, then Dataverse permissions and available data, central classification and reveal ceilings, stronger user settings, temporary Privacy mode and purpose-specific restrictions. Apply the strongest applicable protection. A permitted screen reveal does not authorize searching hidden values, disclosure through a lookup label, persistence or export.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
