# 026 · Technical plan

**Owner.** Evidence and shared UI. **Dependencies.** [025](../025-audit-snapshot-evidence/spec.md).

Reuse reconstruction for recorded transitions, intervals between observations, repeated values and field-level comparison. Implement navigation from a field to actor, transaction, trace suggestion or comparison. Restore context after Back and abandon stale selections after identity changes.

## Design constraints

**Evidence objects.** Keep event ID, source organization, table, record, UTC timestamp, action, actor, calling user and optional transaction ID separate. For each field store its permitted typed observations, source event, side of change, confidence, completeness and access state. Preserve the distinction between an explicit clear, an omitted value and truncated text. Store references to evidence supporting each inference.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
