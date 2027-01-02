# Managed Audit Explorer administration

Managed Audit Explorer is an **opt-in evaluation feature**. Leave it disabled for public deployment. Start with an isolated Studio.Web installation and synthetic test records. A pilot still needs the two-tenant, access, recovery and deployment checks in [Audit verification](Audit-Verification.md).

## Configure the service

1. Complete [Studio web setup](Live-Setup.md) for the owner and connector. Serve Studio over HTTPS. A managed desktop must trust that origin. Protect the server’s Data Protection keys and keep request bodies and authorization headers out of logs.
2. Use a separate multitenant confidential application for the Audit API with a dedicated certificate. Place its private key in the Studio service account’s Current User personal certificate store. Configure delegated Dynamics CRM access and version 2 access tokens. Expose the delegated scope `api://<API application ID>/Audit.Access`. Configure the desktop public client to request that scope. Follow the target tenant’s consent process. [Expose an API](https://learn.microsoft.com/en-us/entra/identity-platform/quickstart-configure-app-expose-web-apis)
3. Create protected, local directories outside web content for the database and its checkpoint. Only the service account and trusted recovery operators should have access. Keep the checkpoint outside database restores.
4. Supply the following settings through deployment configuration. Double underscores replace colons in environment variable names.

| Setting | Value |
| --- | --- |
| `Studio:Audit:Enabled` | `true` enables the portal and managed API at startup. The default is off. |
| `Studio:Audit:ClientId` | Audit API application ID, distinct from both web registrations and the desktop ID |
| `Studio:Audit:Thumbprint` | 40 hexadecimal characters for the Audit API certificate, distinct from the two web certificates |
| `Studio:Audit:DesktopClientId` | Approved desktop public client application ID |
| `Studio:Audit:Directory` | Existing absolute directory for `audit.db` |
| `Studio:Audit:CheckpointDirectory` | Existing absolute directory for `audit.checkpoint`. Defaults to the database directory for local tests. |

5. Restart Studio.Web. The browser uses the existing signed-in tab, origin, anti-forgery token and active environment. The desktop uses protocol 1 with a separate bearer token. The service checks the signature, issuer, target tenant, expiry, audience, desktop client, human identity and delegated scope. Guest users sign in to the resource tenant. Delegated reads use that tenant’s on-behalf-of flow. [Validate claims](https://learn.microsoft.com/en-us/entra/identity-platform/claims-validation) · [Guest delegation with MSAL.NET](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/web-apps-apis/on-behalf-of-flow)
6. For assigned applications, also configure [Studio application access](Live-Setup.md). Use the existing service-managed credential and grant each person a separate application assignment and audit grant for that client ID. An application assignment alone grants no audit permission. Never send personal certificates or secrets to the Audit API.

## Enrol and manage one environment

Open the target environment in the web app using a Microsoft account. A target Dataverse System Administrator selects **Audit administration → Enrol environment** after verifying the tenant, organization and delegated account. The initial policy requires service processing, masks sensitive values, disables sharing and pauses immediately on policy outages. Enrolment sends no desktop investigations to the service.

**Access** uses the person’s object ID in the target tenant. Leave the assigned application field blank for delegated reads. **Set access** replaces a grant. **Create invitation** generates a recipient-bound ID valid for 24 hours. Deliver the ID through an approved private channel. Use the verified machine configuration to link the desktop to this tenant and organization and include the ID for first use. Remove the ID after redemption. **Revoke** withdraws the grant and invalidates outstanding reads.

| Permission | Effect |
| --- | --- |
| Policy manager | A delegated user can tighten rules and propose other edits. Grant this separately from investigation rights. |
| Read audit | Required for managed investigations. The verified Dataverse caller also needs access to the requested data. |
| Receive cases | List and open cases shared with this person and sign-in method. No onward sharing. |
| Share cases | Receive, create and share selected references with permitted colleagues using the same delegated or assigned identity type and client ID. |
| Use archives | Additional permission for independent archives if enabled by policy. |
| Early deletion | Additional permission for an owner to delete a shared case when allowed by policy. |

**Policy** sets query budgets, field rules, route, reveal ceilings, trace lookup, outage behavior and retention. Use lowercase logical names, one rule per line, such as `mask contact.emailaddress1`. A `review` rule allows eligible values through safety checks. Protected fields, unknown metadata and sensitive content can remain masked. Service-side reads always apply masking. Local settings may be stricter. Assigned applications always use the service.

Select **Review changes** to compare the complete edit with the active version. A delegated manager’s relaxation waits for an independent target System Administrator. Review that exact version before approval. Intervening changes invalidate pending proposals. After a timeout, reload and check **Decisions** before resubmitting. The portal shows identifiers and policy decisions only. Investigations run in the desktop apps.

## Sharing, retention and recovery

Sharing is explicit. Select up to ten event references. Personal notes stay local. Shared annotations use the fixed choices review, verified and follow-up. Service snapshots contain field identifiers only. Default retention is seven days for snapshots and 30 days for shared annotations, from capture. Reading or resharing does not extend a deadline. Live references remain until deletion. Opening a case requires source access unless a separately authorized independent archive is available. Even archived access requires an active operator grant and verified Dataverse connection. Verify archive behavior in the intended client before relying on it.

This evaluation store supports one service host, SQLite rollback journals and protected per-environment documents. It limits each organization to 500 cases, 50 per owner, 20,000 mutation receipts and 8 MiB per document. The cleanup worker runs every ten minutes. Reads enforce expiry immediately. Do not deploy across replicas or use network storage.

Stop the service for a consistent local backup. Retain the Data Protection keys and the latest checkpoint separately. A stale database with a newer checkpoint blocks the affected environment. Restore a matching, current copy and reconcile deletions, assignments and expiry before reopening. **Rolling both files back together defeats this check.** Keep the service disabled if a trusted current checkpoint is missing. Automatic recovery, replicated storage, live Entra consent and production capacity remain unqualified.

To roll back the feature, set `Studio:Audit:Enabled` to `false` and restart the web app. Preserve protected data and machine enrolment. Managed clients must pause when policy checks fail. Existing trace functionality remains independent.
