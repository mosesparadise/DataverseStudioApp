# 022 · Technical plan

**Owner.** Dataverse and desktop. **Dependencies.** [017](../017-audit-record-timeline/spec.md), [019](../019-audit-field-protection/spec.md), [021](../021-audit-policy-routing/spec.md).

Extend the audit reader and shared search form for pasted URL, table and ID, scoped record lookup and bounded environment queries. Add table, actor, operation, field, permitted value, presets and custom dates. Split windows, page summaries, inspect details in bounded batches, and add pause, resume, cancel, refresh, calendar and table views.

## Design constraints

**Search request.** Include a verified scope handle, validated target, fixed UTC interval, permitted filters and budget. Parse pasted URLs locally and accept only a matching verified environment, supported table and ID. Resolve metadata and record access with the active connection. Leave other environments disconnected. Prevent direct launches and imported links from bypassing review.

**Search response.** Return a search ID, generation, sanitized event summaries, match count, checked, unavailable and pending counts, dates covered, continuation availability and explicit limitations. Keep paging URLs or cookies inside the authorized reader. A completed scan can still have gaps. Never return a hidden-value match count.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
