# 019 · Classification, masking and Privacy mode

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 2 · P62 · Prerequisites — [017](../017-audit-record-timeline/spec.md)

## Required behavior

- **PII masking.** Set separate limits on revealing personal information for Microsoft accounts and service principals in each environment.
- **Field classification.** Use built-in classifications and automatic suggestions from Dataverse metadata. Support custom rules, bulk configuration and manual overrides. Keep unclassified fields masked until review.
- **Standalone settings.** Users can configure masking locally without connecting to an enterprise service.
- **Personal masking.** Remember stricter masking preferences for each user and environment. Provide a one-click *Privacy mode* for screen sharing.

## AT48 · Acceptance

A consultant hides Credit limit, reveals an allowed sample email and enters Privacy mode. All open originals disappear. A late completion cannot repopulate them. Leaving Privacy mode requires fresh authorization for any new reveal.

Run redaction tests before React or Electron receives a result. Inspect display, accessible labels, copies, diagnostics and persisted preferences. With no enterprise service, standalone use remains available.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
