# 031 · Live qualification, rollout and rollback

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 6 · P74 · Prerequisites — [030](../030-audit-desktop-qualification/spec.md)

## Required behavior

- **Windows desktop launch.** Provide the full Audit Explorer investigation experience in WPF, Avalonia and Electron, including collaboration for enrolled teams.
- **Web administration portal.** Let administrators manage environment policies and review approval requests in a browser. Browser-based audit investigations will follow in a later release.

## AT60 · Acceptance

All three desktop apps reproduce an authorized investigation under each supported route. A restricted user sees only authorized summaries. With new features off, existing Trace Explorer and saved sign-in flows continue.

Review live evidence, inherited gates, performance, storage recovery and security findings. A missing privilege profile, second tenant, package or unresolved disclosure blocks the affected release claim. Publication and deployment remain separate actions.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
