# 019 · Technical plan

**Owner.** Privacy and desktop. **Dependencies.** [017](../017-audit-record-timeline/spec.md).

Extend `Studio.Audit`, `Studio.Dataverse` metadata reads, desktop protected settings and the shared inspector. Classify table and field pairs, labels and free text. Separate Microsoft and application reveal ceilings. Support bulk rules, stricter personal choices, per-field reveal and session reveal where allowed. Default unknown fields to hidden.

## Design constraints

**Policy order.** Enforce the route first, then Dataverse permissions and available data, central classification and reveal ceilings, stronger user settings, temporary Privacy mode and purpose-specific restrictions. Apply the strongest applicable protection. A permitted screen reveal does not authorize searching hidden values, disclosure through a lookup label, persistence or export.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
