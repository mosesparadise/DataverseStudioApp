# 018 · Technical plan

**Owner.** Identity and web. **Dependencies.** [016](../016-audit-tool-access/spec.md).

Add an authenticated API beside `src/Studio.Web` using its existing human identity, assignment and access checks. Extend `desktop/Studio.Identity` for a separate Studio API session. Prove target-tenant delegated reads for members and guests, then read as an assigned application with credentials held by the service. Return a minimal masked projection.

## Design constraints

**Human and application access.** Give the service a dedicated API audience. Validate issuer, tenant, audience, subject and delegated scope. Recheck operator grants independently of Dataverse roles. Use the verified target tenant for delegated guest reads. For assigned applications use the service-managed credential and authorized organization. Deny an unsupported local credential on a service-only route. [Microsoft claims validation](https://learn.microsoft.com/en-us/entra/identity-platform/claims-validation) · [Guest delegation](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/web-apps-apis/on-behalf-of-flow)

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
