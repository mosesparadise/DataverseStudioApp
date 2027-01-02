# 028 · Technical plan

**Owner.** Enterprise API and storage. **Dependencies.** [020](../020-audit-policy-portal/spec.md), [021](../021-audit-policy-routing/spec.md), [027](../027-audit-local-investigations/spec.md).

Add case grants, selected annotations, invitations, snapshot metadata, expiry and deletion records before enabling collaboration. Bind links to the intended environment and human recipient. Add separate archive permissions and current-policy checks. Extend desktop activation review without weakening Feature 014.

## Design constraints

**Enterprise schema.** Add isolated records for enrolment, scoped grants, policy versions, proposals and approvals, cases, evidence references, annotations, snapshots, recipient grants, expiry and deletion. Include tenant and organization in every authorization lookup. Use a durable transactional store with version checks and a cleanup worker. Prove restore, concurrent access and capacity before choosing a production topology.

**Idempotency.** Use one operation ID scoped to the person, tenant, organization and action. A retry with the same authorized payload returns its existing outcome. Reject changed payloads and stale revisions. After a lost acknowledgment, read the result before retrying a save, grant, invitation, approval or deletion. Preserve deletion markers through backup recovery.

**Retention.** Default live references to until deleted, masked copies to seven days from capture and shared annotations to 30 days from creation. Never reset deadlines on access, edit or share. Display the impact of early deletion on local and shared copies. Recheck access and expiry while open, on resume and before sharing. Deny expired access before deferred cleanup. Reapply stricter masking without recreating omitted values.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
