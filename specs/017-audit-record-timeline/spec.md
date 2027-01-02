# 017 · One protected record timeline

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 1 · P60 · Prerequisites — [016](../016-audit-tool-access/spec.md)

## Required behavior

- **Timeline.** Follow changes in order and inspect the fields and actors behind each event.

## AT46 · Acceptance

Open the credit approval, inspect time, operation and actor alias, and distinguish summary-only from no results. Selecting another environment while the request runs discards the late response.

Use a scripted Web API and a shared renderer fixture in all three hosts. Run the same read with an authorized audit-only test account when available.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
