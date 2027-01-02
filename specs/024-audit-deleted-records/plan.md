# 024 · Technical plan

**Owner.** Dataverse and evidence. **Dependencies.** [022](../022-audit-progressive-search/spec.md), [023](../023-audit-correlation/spec.md).

Build a retained-deletion search in the shared reader and UI. Accept old links, identifiers, table, actor and date filters. Match permitted historical values within the correct lifetime. Support actor and calling user, transaction context, related evidence and trace leads without a current record read.

## Design constraints

**Evidence objects.** Keep event ID, source organization, table, record, UTC timestamp, action, actor, calling user and optional transaction ID separate. For each field store its permitted typed observations, source event, side of change, confidence, completeness and access state. Preserve the distinction between an explicit clear, an omitted value and truncated text. Store references to evidence supporting each inference.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
