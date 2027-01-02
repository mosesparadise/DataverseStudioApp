# 020 · Central administration and approvals

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 2 · P63 · Prerequisites — [018](../018-audit-managed-identity/spec.md), [019](../019-audit-field-protection/spec.md)

## Required behavior

- **Web administration portal.** Let administrators manage environment policies and review approval requests in a browser. Browser-based audit investigations will follow in a later release.
- **Optional central administration.** At launch, administrators can set environment policies for enrolled Studio clients through an enterprise service.
- **Policy approvals.** Delegated Studio Access Managers can review fields and increase masking within their assigned scope. A Dataverse System Administrator must approve any change that reduces protection.

## AT49 · Acceptance

A delegated manager can mask a tax ID immediately. A relaxation remains pending until a target-environment System Administrator approves that exact version. Reject stale requests, self-elevation, cross-environment actions and unrelated application grants.

Use API authorization, migration, retry and portal browser tests. Confirm the web portal performs administration only and does not render raw event content.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
