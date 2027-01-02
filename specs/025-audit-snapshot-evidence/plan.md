# 025 · Technical plan

**Owner.** Evidence and shared UI. **Dependencies.** [024](../024-audit-deleted-records/spec.md).

Implement ordered, typed per-field observations and evidence references in `Studio.Audit`. Compare before or after two events, two UTC times, and history against a fresh authorized observation. Add Recorded only, Changed only, source links and meaningful unknown states.

## Design constraints

**Evidence objects.** Keep event ID, source organization, table, record, UTC timestamp, action, actor, calling user and optional transaction ID separate. For each field store its permitted typed observations, source event, side of change, confidence, completeness and access state. Preserve the distinction between an explicit clear, an omitted value and truncated text. Store references to evidence supporting each inference.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
