# 023 · Transactions, relationships and trace handoff

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 3 · P66 · Prerequisites — [022](../022-audit-progressive-search/spec.md)

## Required behavior

- **Correlation.** At launch, distinguish recorded transactions, related records and suggested connections. Show what supports each match.
- **Trace Explorer integration.** Open a suggested plug-in execution in Trace Explorer and see why Studio suggested it.
- **Trace lookup.** Each environment starts with on-demand lookup. Users can enable automatic lookup when they select an audit event.

## AT52 · Acceptance

Open the three-record approval. The timeline preserves the group and Back restores the original selection. A similar trace 200 ms earlier stays a suggestion. Empty transaction IDs, matching times and shared actors never create a recorded group.

Use graph, paging and navigation tests. Reject cross-organization collisions. With denied traces, missing service support or a stale link, retain audit access and never substitute a different caller.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
