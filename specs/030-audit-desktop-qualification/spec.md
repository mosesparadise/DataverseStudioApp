# 030 · Host parity and build gates

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 6 · P73 · Prerequisites — [029](../029-audit-masked-reports/spec.md) and all prior increments

## Required behavior

- **Windows desktop launch.** Provide the full Audit Explorer investigation experience in WPF, Avalonia and Electron, including collaboration for enrolled teams.

## AT59 · Acceptance

From a clean checkout the same SHA passes both pipelines and produces the portal package and all three desktop ZIPs with verified checksums. Extracted hosts contain no test defaults, credentials, evidence or sample records.

Exercise packaged startup and the separate full investigation harness. A forbidden file, missing audited assembly, unexpected IPC command, failed test or scan must stop the affected publication.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
