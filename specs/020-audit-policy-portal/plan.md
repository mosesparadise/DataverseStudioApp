# 020 · Technical plan

**Owner.** Web and storage. **Dependencies.** [018](../018-audit-managed-identity/spec.md), [019](../019-audit-field-protection/spec.md).

Add versioned policy, review, delegation and decision records before enabling writers. Extend `Studio.Web` and the web route in `Studio.Client`. Enrol by invitation or IT configuration. Manage environment routing, authentication-specific limits, classification, search budgets, lookup, retention and outage behavior. Explicitly scope audit delegation.

## Design constraints

**Policy lifecycle.** Identify an enrolled environment by tenant and organization, independent of its display name or entry method. Bind an invitation to the intended organization and person. Verify an IT-managed configuration before use. A delegated manager can tighten rules immediately. Any reduction requires a System Administrator’s approval against the current version. Invalidate mismatched bulk edits and record the reason and actor without field values.

**Operations.** Keep enrollment, policy, case, invitation, archive and deletion duties behind separate permissions. A manager of an existing application receives no implicit audit-policy or case grant. Policy management needs schema identifiers and review history. Keep investigation content out of the administration portal.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
