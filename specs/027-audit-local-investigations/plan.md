# 027 · Technical plan

**Owner.** Desktop and storage. **Dependencies.** [026](../026-audit-field-lifecycle/spec.md).

Create a versioned protected store, separate from credentials, in the desktop host. Save case names, safe filters, references, comparisons, pins and private notes. Add explicitly captured masked copies, retention and deletion. Exclude pasted URLs, original values and reusable access handles from durable query state.

## Design constraints

**Storage proposal.** Use a separate protected local store owned by the desktop host. Partition settings and cases by local user, operator, target tenant, organization and applicable identity. Protect payloads and keys using the existing supported OS protection boundary. Fail safely when protection is unavailable. Do not put audit cases in the credential store, browser storage or renderer logs.

**Retention.** Default live references to until deleted, masked copies to seven days from capture and shared annotations to 30 days from creation. Never reset deadlines on access, edit or share. Display the impact of early deletion on local and shared copies. Recheck access and expiry while open, on resume and before sharing. Deny expired access before deferred cleanup. Reapply stricter masking without recreating omitted values.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
