# 029 · Standard and internal reports

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 5 · P72 · Prerequisites — [027](../027-audit-local-investigations/spec.md), [028](../028-audit-collaboration/spec.md)

## Required behavior

- **Report exports.** Support PDF, Excel (.xlsx), JSON and CSV in the first release.
- **Export privacy.** Use a sanitized standard report by default. Authorized users can include selected identifiers, precise timestamps and reviewed annotations in an internal technical report. Both profiles keep sensitive values masked.

## AT58 · Acceptance

Preview and save the same case in all eight format and profile combinations. The current on-screen reveal never enters a file. Revoke export permission after preview and the save is denied.

Parse each artifact independently. Inspect values, properties, hidden workbook parts, spreadsheet formulas, CSV cells, PDF text and metadata, links and temporary files. Verify deleted or expired evidence cannot reappear.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
