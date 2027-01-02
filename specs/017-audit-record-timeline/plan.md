# 017 · Technical plan

**Owner.** Dataverse and desktop. **Dependencies.** [016](../016-audit-tool-access/spec.md).

Use the bounded audit summary reader in `src/Studio.Dataverse` and the evidence model in `src/Studio.Audit`. Connect `DesktopSession.Audit.cs` and shared `src/Studio.Client/src/audit` views. Begin with table and ID, a fixed UTC window, aliases, one page and a selected event. Keep field values hidden until 019.

## Design constraints

**Search request.** Include a verified scope handle, validated target, fixed UTC interval, permitted filters and budget. Parse pasted URLs locally and accept only a matching verified environment, supported table and ID. Resolve metadata and record access with the active connection. Leave other environments disconnected. Prevent direct launches and imported links from bypassing review.

**Supported sources.** Query summaries and use the bound RetrieveAuditDetails function for attribution to a specific event. The history collection Web API functions can omit AuditRecord. Fetch the current record separately under the permitted projection. Handle non-field detail types explicitly. Do not parse ChangeData or infer field changes from AttributeMask. [Microsoft audit retrieval](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/auditing/retrieve-audit-data)

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
