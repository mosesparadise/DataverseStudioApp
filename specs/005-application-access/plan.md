# Feature 005 · Authentication and access design

[Requirements](spec.md) · [Tasks](tasks.md) · [Technical design](../../docs/Technical-Design.md)

Keep the person who signs in to Studio separate from the identity that reads Dataverse. For example, Alex may use a personal Microsoft account for Detail access and a support application for Metadata in the same environment. The two tabs must never share results or cached privileges.

## From a card to a trace

1. **Choose a method.** After Microsoft sign-in, Alex opens Add environment or Accounts on an existing card. Show Microsoft account, Direct application and Assigned application. Identify the active account separately from the Studio owner. A new connection starts a pending attempt in this tab.

2. **Resolve the target.** Personal sign-in keeps the existing discovery flow. Direct setup accepts a commercial environment URL, resource tenant ID, application ID and credential. An assignment resolves the target and application from its server record. Neither application path requires the person to discover the environment.

3. **Verify access.** Check the endpoint before requesting a token. Confirm organization, tenant and Dataverse caller. Apply the current connection policy and assignment before a minimal trace metadata probe. A successful empty result is valid. Test never reads diagnostic text.

4. **Review and open.** Show the verified name, host, tenant, environment risk, acting identity, authentication method, storage choice and effective access. Use the current two-minute review receipt. Recheck before committing the card and replacing the active scope. Cancel discards temporary material and keeps any authorized prior workspace.

5. **Read on demand.** Search or reopen one correlation. A new scope must verify membership of each selected row before retrieving a single masked field. A disabled method, missing role or unavailable message must produce distinct, safe guidance.

## Changes to the current architecture

Keep the v4 React and TypeScript shell, the same-origin ASP.NET Core backend and the read-only Dataverse adapter. Keep `Studio.Correlation` independent of authentication. Use the current commercial cloud boundary and separate registrations for Studio sign-in and delegated access.

| Component | Responsibility in Feature 005 |
| --- | --- |
| `Studio.Client` | Extend `Environments.tsx` and `Shell.tsx` with method selection, assigned identities and management actions. Update `contracts.ts`, `api.ts`, `main.tsx` and `Workspace.tsx` for verified switches, expiry and safe failures. |
| `Studio.Web` | Retain the owner session. Extend `Workspaces.cs`, `Connections.cs`, `StudioSessions.cs` and `Traces.cs` to bind each request to the actor, target and credential revision. Keep policy checks server-side. |
| `Studio.Dataverse` | Separate target and caller verification from the trace probe in `DataverseClient.cs`. Reuse `DataverseTransport`, `ApiRead`, `ReadGate` and the existing restricted projections in `TraceContent.cs`. |
| Persistence and signing | `EnvironmentCards.cs` keeps the protected card format. `ApplicationStore` owns SQLite transactions for policies, assignments, credential versions and audit events. `IApplicationVault` and `IApplicationTokens` isolate remote secret storage and application authentication. |

**Identity boundary.** The existing server-only `IDelegation` token contract supports either a delegated person or an application. An explicit `AppBinding` distinguishes the acting application from the verified Studio owner. An application token is bound to the resource tenant and origin. The interactive owner and authorization checks stay outside that provider. A future job would need its own authorization model. This release creates no unattended caller.

### Verify a direct connection without personal discovery

**Constrain the address before authentication.** Accept only canonical HTTPS origins matching the commercial region rules in `DataverseTransport`. Reject arbitrary API hosts, credentials in URLs, custom ports, paths, queries and fragments. Keep redirect blocking, address checks at connection time and response limits. Construct the matching API origin server-side. Do not use a pasted URL as a generic HTTP destination.

**Resolve the application in the resource tenant.** Use MSAL confidential client authentication with a tenant-specific authority and the exact verified resource scope `<environment-origin>/.default`. The customer must have an enabled [Dataverse application user](https://learn.microsoft.com/en-us/power-platform/admin/manage-application-users) with appropriate read rights. Studio does not create application users, change roles or enable trace capture. [Dataverse OAuth guidance](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/authenticate-oauth)

**Bind the verified identity.** Match [organization metadata](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/organizationdetail?view=dataverse-latest) to the resource tenant, environment and allowed endpoint pair. Match the organization returned by [WhoAmI](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/whoamiresponse?view=dataverse-latest) and bind its Dataverse user ID separately from the Entra client ID. Pin both to the resulting connection. Reject stale targets or identity changes before reading traces.

**Feasibility gate.** Verify the target lookup with a restricted application user before finalizing this path. If organization metadata is unavailable, accept only a previously verified target backed by a trusted customer enrollment and a matching caller check. Keep independent direct setup unqualified until it works with the supported permissions. Never fall back to an unchecked URL.

## Storage and isolation

Use an application-owned relational store for the hosted service. Keep existing protected Windows cards readable through a versioned adapter. For local management records, use a transactional local store with equivalent uniqueness and revision checks. Store credential material separately from these records.

| Record | Ownership and safety rule |
| --- | --- |
| Environment card | Unique by Studio owner, cloud, resource tenant and organization. Store display hints, verified endpoints, risk and revision. A hint cannot open the card. |
| Connection option | Owned card, method, client ID or tenant-local user, Dataverse user ID, credential reference or assignment ID and revision. Multiple choices stay under one card. |
| Environment policy | Unique by cloud, resource tenant and organization. Record direct access mode, diagnostic ceiling and monotonic revision. Distinguish an absent policy from a failed policy lookup. |
| Shared application | Verified environment, application ID, Dataverse user ID, credential version, approval state and authorized signer. Never expose material to investigators or managers. |
| Grant | Verified person, target, application, capability or manager ceiling, issuer, revision and revocation state. Restrict joins to the verified organization. |
| Active scope | Browser session, tab, generation, principal, target, access revisions and cancellation. Snapshots contain authorized row IDs only. |
| Audit entry | Time, actor, acting application, target, action, decision, grant revision and request reference. Minimize personal identifiers. Exclude search values, trace content, certificates, secrets and tokens. |

**Cross-tenant people.** Use verified issuer, tenant and object IDs for the person. Keep the customer-local guest identity distinct from their home identity and the application user. Bind an assignment to an authenticated subject by a customer-approved enrollment or acceptance. Never join by email, display name or possession of an invitation link. Require proof of any guest-to-home mapping before applying access.

**Migration.** Treat old cards as delegated hints with no application grants. Preserve owner, target, favorites and alias where present. On first verified use, reconcile by the unique card key and check the revision. Test repeated migration and simultaneous opens. Back up the protected store and key material under existing operational controls before migration. Do not export secrets to a migration file.

## Credentials and signing

**Direct and temporary.** Keep one short-lived handle tied to the owner, tab, connection attempt, tenant and app. Use memory only until cancellation, disconnect, expiry or sign-out. Exclude input bodies from proxies, request logs, crash reports, telemetry, analytics, browser persistence and exports. Remove references to the credential, MSAL client and tokens on cleanup.

**Remembered and assigned.** When the user opts in, stage a protected credential and commit its reference only after successful Open. For shared apps, save only after a verified administrator confirms setup. Bind references to the owner or grant, tenant, organization, application, purpose and version. Failed commits must retire any staged copies. If storage fails, explain the failure and offer an explicit session-only retry.

**Local and hosted stores.** For local Windows use, propose a per-user OS-protected store with an application-specific purpose. For public hosting, use a managed secret store with separate signing controls and per-stage access. Protect each customer’s records independently. Only the server may resolve an opaque reference. Restrict local certificate selection to an approved local process and keys it can use. The hosted site cannot browse server or visitor certificate stores.

**PFX import.** Before upload, state that the host receives the private key and password. Stream the bounded upload with separate limits on file size, certificate count and import workload. Check private-key presence, validity and signing suitability. Avoid disk buffering and temporary key files. Discard the password after import. For remembered imports, explicitly require non-exportable key policy where available and test it. [ASP.NET Core upload buffering](https://learn.microsoft.com/en-us/aspnet/core/mvc/models/file-uploads?view=aspnetcore-10.0) · [Key Vault import defaults](https://learn.microsoft.com/en-us/azure/key-vault/certificates/tutorial-import-certificate)

**Customer vault signing.** Authorize the vault caller separately in the vault’s tenant. Bind an approved vault, exact key version, public certificate and permitted application to the customer and authorized person or assignment. Grant only required metadata and signing operations. A URL or application ID cannot authorize use of a shared signer. Keep the key in the vault. Fail closed on a blocked network, expired certificate or withdrawn key rights. [Vault authentication](https://learn.microsoft.com/en-us/azure/key-vault/general/authentication) · [Key permissions](https://learn.microsoft.com/en-us/azure/key-vault/general/rbac-guide) · [MSAL remote signing](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/web-apps-apis/confidential-client-assertions)

**Token lifetime.** Partition the cache by authority, resource, application or user, person or grant, credential version and session boundary. Test a new credential using an isolated, fresh exchange so a cache hit cannot validate a bad secret. A client credentials grant supplies no refresh token. Reacquire only while the credential and authorization remain valid. [Client credentials flow](https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-client-creds-grant-flow) · [MSAL force refresh](https://learn.microsoft.com/en-us/dotnet/api/microsoft.identity.client.acquiretokenforclientparameterbuilder.withforcerefresh?view=msal-dotnet-latest)

**Rotation and removal.** Validate the replacement before activating a new revision. Retire old handles and tokens after the change. If validation fails, preserve the previous credential only while authorized and valid. Forget stops Studio reuse immediately and schedules protected deletion with recovery rules disclosed. Removing Studio access does not remove an external key, revoke Entra consent or invalidate a credential held by another tool.

## Authorization and revocation

**Administrator proof.** Require a human sign-in to the resource tenant. Verify the target and the caller’s effective Dataverse System Administrator role there, including eligible team membership. Use the stable role template and verify removal. Do not rely on translated role names, consent redirects or the application’s own privileges. [Dataverse role templates](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/security-roles)

**Two checks precede every read.** First establish whether the person may use this method and application for this target. Then allow only the least access permitted by Dataverse, the tenant, the environment and any person-specific cap. A denied connection grants no metadata. Missing diagnostic permission defaults to Metadata only after the connection is authorized. A policy store outage blocks application reads.

| Situation | Required result |
| --- | --- |
| Direct setup allowed, no managed assignment | Verify the person, their supplied credential and target. Apply the tenant and environment limits. No access to stored shared credentials. |
| Assigned only | Require a current assignment and the approved shared connection. Reject direct entry or a remembered private credential for that target. |
| Same person and app via both paths | Apply the same individual ceiling. Never elevate by changing secret, certificate or entry path. |
| Access Manager | Check the manager’s current scope and ceiling on every change. Block self-grants, changes above their authority and edits to credentials or policies. Management grants no read capability. |
| Grant withdrawn | Block that person’s shared access immediately. Proposed safeguard: keep a denial for that person, app and environment so a direct attempt cannot silently restore withdrawn access. Explicit administrator action clears the denial. |

**Concurrent changes.** Recheck revisions before and after each upstream request, including cache hits, and before publishing a snapshot or opening a pending review. Cancel affected work on change. Reject stale handles on the server and late replies on the client. Clear restricted text, search matches, counts and comparisons after a downgrade. Preserve only authorized data. Propagate a revocation signal to active tabs and revalidate on resume.

**Trace boundaries.** Keep the classifier opt-in and bounded to 200 executions per read. Read one allowed field on demand from an active snapshot and return only masked content. No automatic diagnostic request on open. Treat a null trace message as empty or restricted. Dataverse may permit exception details while withholding trace messages. [Sensitive columns](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/logging-tracing#access-to-sensitive-columns)

## Implemented API and user interface

Keep `/api/v1`, secure owner cookies, `X-Studio-Tab`, `X-CSRF`, same-origin validation and `X-Studio-Scope` for active reads. Use opaque IDs with short expiry and revision checks. Retain strict JSON schemas. Isolate bounded PFX transfer in a dedicated endpoint with equivalent security checks instead of relaxing the global 64 KiB request limit.

| Contract | Implemented behavior |
| --- | --- |
| `GET /session` | Return permitted methods, safe hints, current effective access and management actions. No credential values or usable signer references. |
| `POST /environments/begin`, `/environments/verify` | Preserve the Microsoft challenge and authenticated discovery path. Require an explicit switch to change methods on an existing card. |
| `POST /applications/verify` | Start an isolated attempt and receive a single credential in the same request. Accept tenant ID, application ID, approved resource origin, label, credential and storage choice, or a saved option ID. Accept a card ID and intent for a pinned target. Use the active human and expected policy revision for shared setup. Limit only this route to 384 KiB, including the encoded PFX. Return a two-minute review card. |
| `POST /environments/open`, `/environments/cancel` | Bind the receipt to the owner, tab, method, target, caller and revisions. Reverify on Open and stage any opted-in credential. On cancellation dispose the pending signer. Retain the prior authorized scope until successful confirmation. |
| `POST /applications/share` | Consume only a shared receipt after fresh human administrator proof. Enroll or rotate the shared version and keep the human workspace open. |
| `POST /applications/admin`, `/applications/change` | Resolve the resource tenant and organization, authorize the human and return scoped applications, grants, assigned-only status and revision. Compare revisions on policy, grant, revoke, manager, unmanage and disable commands. |
| `POST /applications/forget`, `/environments/forget` | Forget a single personal credential by option ID or remove a private card and its saved credentials. Neither operation can delete shared applications or assignments. |
| `POST /traces/open` | After an explicit Switch and reopen, submit only the correlation ID using the new scope. Ignore stale results. Return unavailable for a denied, deleted or missing correlation. |

**Deployment boundary.** The current build uses one server process. Local HTTPS Development protects material with ASP.NET Core Data Protection. Hosted saves use protected envelopes in a dedicated Key Vault with versioned references and deferred cleanup. The SQLite database and key ring need persistent protected storage. Cross-process invalidation, independent tenant evidence and production operational controls are still release gates. See [setup and rollback](../../docs/Live-Setup.md#application-access).

**V4 experience.** Keep Environment and Account adjacent. Under one card, group personal, direct and assigned identities. Show method, verified host, tenant, app label, access level and expiry when known. Use a warning for production or unknown risk. Provide Test, Reconnect, Switch, Forget credential and Disconnect as distinct actions. Make access management visible only to eligible people and enforce it again on the server.

**Recovery.** Distinguish credential rejected, certificate expired, vault unavailable, administrator approval needed, application user missing or denied, identity changed, policy changed and throttling when evidence supports the cause. Use a neutral error for ambiguous cases. Do not include raw upstream responses. Offer retry, correction or an explicit account switch. Never substitute an identity automatically.
