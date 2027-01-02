# 022 · Advanced search and coverage

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 3 · P65 · Prerequisites — [017](../017-audit-record-timeline/spec.md), [019](../019-audit-field-protection/spec.md), [021](../021-audit-policy-routing/spec.md)

## Required behavior

- **Record search.** In the first release, open a record from its URL, enter a table and record ID, or search for a record in the selected environment.
- **Environment search.** In the first release, filter audit events by date, table, user and operation. Apply limits to the query and let users open a record from the results.
- **Progressive search.** Automatically divide long ranges into smaller date windows. Show coverage as results arrive, let users pause, resume or cancel, and allow different limits for each environment.
- **Search by changed field.** Search all records within the selected table, dates and filters. Inspect permitted audit details progressively. Track how many events Studio has loaded and how many it has checked for the selected field.

## AT51 · Acceptance

With 1,000 candidates, 600 checked, 20 unavailable and 380 pending, show 42 matches so far. Resume without duplicate events. Finishing leaves the 20 gaps visible. Changing policy while paused invalidates the cursor.

Replay throttling, bad or repeated continuations, late rows, same-time events, cancellation and daylight-saving boundaries. Verify empty, incomplete, denied and known-disabled states independently.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
