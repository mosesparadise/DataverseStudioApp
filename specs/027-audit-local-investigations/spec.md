# 027 · Protected local investigations

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 5 · P70 · Prerequisites — [026](../026-audit-field-lifecycle/spec.md)

## Required behavior

- **Live investigations.** Save references to selected evidence, search filters, comparisons and notes. Check current access and masking rules when the investigation reopens.
- **Masked evidence snapshots.** Authorized users can preserve a masked copy of selected evidence when the environment policy permits.

## AT56 · Acceptance

Save a comparison, close Studio, reopen as its owner and recheck access. A current observation refreshes. A vanished event leaves a gap and the source-dependent copy stays withheld. Another local user cannot open the case.

Test interrupted writes, older formats, restart, corruption, expiry while open, offline cleanup, revoked permissions and forgetting an environment. Keep trace bookmarks and credential cleanup unchanged.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
