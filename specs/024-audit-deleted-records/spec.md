# 024 · Deleted records and lifecycle boundaries

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 3 · P67 · Prerequisites — [022](../022-audit-progressive-search/spec.md), [023](../023-audit-correlation/spec.md)

## Required behavior

- **Deleted Records.** Find retained deletion events using an old URL, table and record ID, date, actor or permitted historical field value. Inspect prior values, field history, recorded transactions, related records and suggested traces where evidence is available.

## AT53 · Acceptance

Find Account 23 by a prior credit value omitted from the deletion. Identify the supporting event and the later missing details. A failed current read alone is insufficient to declare deletion.

Test denied, missing and purged data, two lifetimes with one GUID, recorded restore and an unrecorded reappearance. Enforce read-only operation through every entry path.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
