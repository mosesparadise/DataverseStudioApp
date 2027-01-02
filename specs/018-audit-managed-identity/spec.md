# 018 · Human identity and service reads

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 2 · P61 · Prerequisites — [016](../016-audit-tool-access/spec.md)

## Required behavior

- **Configurable hybrid processing.** Administrators choose where each managed environment reads and masks audit data. Assigned service principals always use the enterprise service. Standalone connections run locally.

## AT47 · Acceptance

Two people sharing an application retain separate authorization. A guest in the target tenant can perform a permitted read. A home-tenant mismatch, invalid audience or withdrawn assignment denies access without a direct retry.

Test with scripted issuers and isolated stores in `Studio.Web.Tests`. Require live evidence on two independent test tenants before enabling managed access for a pilot. Carry forward Feature 005 gates.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
