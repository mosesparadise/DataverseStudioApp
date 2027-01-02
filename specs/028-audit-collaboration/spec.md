# 028 · Sharing, retention and independent archives

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 5 · P71 · Prerequisites — [020](../020-audit-policy-portal/spec.md), [021](../021-audit-policy-routing/spec.md), [027](../027-audit-local-investigations/spec.md)

## Required behavior

- **Snapshot retention.** Require access to the original evidence by default. Administrators can authorize an independent masked archive for an environment, with separate permissions, retention periods and deletion controls.
- **Retention by content type.** Keep live references until deleted. Expire masked snapshots after seven days and shared annotations after 30 days by default. Each environment can set its own limits and control early deletion.
- **Storage and sharing.** Keep investigations in protected local storage by default. Enrolled organizations can share investigations, selected annotations and masked evidence snapshots with authorized colleagues under their environment policy.

## AT57 · Acceptance

Share selected evidence with a colleague who has fewer rights. Private notes stay local. A third user with the same app and copied link is denied. Only separately authorized archives can outlive unavailable source access.

Test retry after lost acknowledgment, duplicate invitations, simultaneous edits, role withdrawal, expiry, early deletion and restoration of backups. Enrolment alone never uploads a case.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
