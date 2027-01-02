# 016 · Technical plan

**Owner.** Identity and desktop. **Dependencies.** Start here.

Split environment verification from trace probes in `src/Studio.Dataverse/DataverseClient.cs`. Keep `WhoAmI` and target checks mandatory. Extend `desktop/Studio.Identity`, `desktop/Studio.Desktop/DesktopWorkspace.cs`, `desktop/ui/host.ts` and `main.tsx`. Open an authorized tool without automatically loading traces.

## Design constraints

**Scope.** Bind operations to verified tenant, organization, human operator where applicable, Dataverse caller, method, session generation, tool, policy revision and processing route. Treat host-issued investigation, cursor and item handles as temporary. Recheck before dispatch and before delivering results. Switching any bound subject invalidates prior handles.

**Permission outcomes.** Distinguish access to audit summaries, record history and detail, table metadata, current records and plug-in traces. Handle actual denials per operation. Studio policy can restrict an allowed read further. A 403 on one tool preserves unrelated permitted work. A caller or tenant mismatch invalidates the whole affected connection.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
