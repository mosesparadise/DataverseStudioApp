# Dataverse Studio technical design

**Plug-in Trace Explorer · Release 1.0 architecture · v4 interface**
Proposed implementation for engineering, security, testing and operations. This document specifies planned behavior. It contains no live environment measurements.

[Dataverse Studio v4](../Dataverse-Studio-v4.html) · [Product requirements](Product-Requirements.md) · [Feature 001](../specs/001-correlation-investigation/spec.md) · [Feature 002](../specs/002-connection-profiles/spec.md) · [Feature 003](../specs/003-investigation-workspace/spec.md) · [Synthetic test data](../examples/trace-cases.json)

## 1. Architecture and constraints

Use a **modular ASP.NET Core 10 web application** with a React and TypeScript client served from the same origin. A server-side adapter calls Dataverse under the delegated identity of the active account in the tab's verified environment. A pure C# component turns an authorized set of trace rows into request groups, timing intervals, relationship explanations and metrics. The browser, reports and export share that result.

The first deployable build serves independent Microsoft Entra customers from one public service. A consultant may keep a home organization and several customer organizations open concurrently. Every live read belongs to exactly one connected identity in one customer tenant and one Dataverse organization. The initial proposal covers Dataverse Online in the commercial cloud. There is no persistent trace database, mandatory plug-in change or Application Insights dependency.

**Design contract.** [Dataverse Studio v4](../Dataverse-Studio-v4.html) is the interaction reference. The hosted implementation uses the server contracts in sections 2 and 6. The shared interface is specified in section 7. The design iteration and the public release number are independent.

### Offline reference and hosted implementation

| Concern | Offline v4 | Hosted release 1.0 |
| --- | --- | --- |
| Build | [Portable HTML builder](../prototype/build.mjs) bundles local CSS, JavaScript and fixtures. Run `node prototype/build.mjs` and `node --test prototype/test/*.mjs` from the repository root. | ASP.NET Core and React with generated API contracts. Exclude the fixture reader, mock account selectors, privilege simulation and raw file loaders from deployment. |
| Data | 5,612 starting correlations and 24,417 executions in eight synthetic environments across four tenants. The 14-day archive, generated activity and guided cases use a sample clock. Local imports replace a separate in-memory dataset. | Explicit authenticated reads from exactly one organization. Default recent window 15 minutes. No historical mirror. Current access and upstream availability bound every query. |
| Identity | One synthetic owner. Browser and tab state simulate remembered choices, account switching, approval, denial and revocation. All fixtures are accessible to the person controlling the file. | Private owner metadata, authenticated tenant-local accounts and policy checks per request. The server issues and revokes all workspace grants. |
| Persistence | Local preferences, display aliases, account choices, sample progress, notes and explicitly saved searches. A local reset clears this demo's stored data. | Protected application store for environment metadata, identity hints and allowed structured view preferences. No persistent diagnostic content or trace search values in browser storage. |
| Handoff | Local import of JSON up to 32 MB and 20,000 rows, raw diagnostic JSON, metadata CSV, sanitized summary and a distinct environment configuration format. | Recipient verification for links, policy-approved sanitized summary and optional reviewed environment configuration only. No raw trace downloads or diagnostic file import. |

The offline UI illustrates scope changes. Browser filtering of bundled fixtures cannot provide tenant isolation for a hosted application. Run live tests separately from local regression suites.

```text
Browser
  Studio shell → Environments → Trace Explorer → Inspector / Analytics
       │ same-origin HTTPS, session cookie and anti-forgery token
       ▼
Studio.Web ────────────── Microsoft Entra ID
  Studio owner → Customer directory → Member or guest account
       ├── Delegated discovery → verified target → per-tab scope
       ├── Private saved environments and account hints
       ├── Isolated delegated token cache
       │
       ▼
Studio.Traces ─────────── Studio.Correlation
  Use cases               Normalized rows → evidence → metrics
       │
       ├── Session-scoped snapshots and continuations
       ├── Policy checks, safe export and audit events
       └── ITraceReader
              ├── Studio.Dataverse → verified customer Dataverse Web API
              └── FixtureReader    → test host only
```

### Decisions and trade-offs

| Decision | Why it fits | Consequence and revisit condition |
| --- | --- | --- |
| One same-origin deployment | Keeps token handling, policy and data reduction at one boundary. Allows reauthorized investigation links. | The server handles sensitive data in transit. Revisit a desktop host if organizational policy bars that processing. |
| Delegated reads | Dataverse enforces the caller's access. Studio can further restrict it. | A restricted column stays restricted. No service-account fallback. |
| Live reads with session state | Avoids creating an independent store of diagnostic text. | Results can expire and refresh can differ. Historical reporting requires a separate decision. |
| Native evidence first | Works for existing plug-ins with available logs. | Causal links may be missing. Optional telemetry is a distinct source with its own access checks. |
| Modular monolith | One deployment and clear dependency boundaries suit the first module. | Split services only for demonstrated scaling or isolation needs. Keep the correlation component internal until a second consumer justifies packaging. |

### Host decision

Build a public web application first. A common deployment simplifies updates and incident links for consultants and in-house teams. Publish the hosting region, data flow, consent requirements and deletion policy so each customer can decide whether to allow hosted trace processing.

| Criterion | Web application | Desktop application |
| --- | --- | --- |
| Sharing an investigation | A link reopens under the recipient's own verified account for that environment. | Requires a registered link handler or manual ID entry and a compatible client version. |
| Saved environments | One private entry per owner and target follows the user across devices. Each tab verifies the selected identity. | Workstation-local entries and broker or token cache. Moving to another device requires setup or sync. |
| Diagnostic data boundary | The approved backend processes authorized trace data in transit. Central access policy and audit apply. | Can keep diagnostics and tokens on the operator's device. Device security and updates become deployment concerns. |
| Multiple customer tenants | One multitenant service with customer consent, delegated discovery and isolated customer workspaces from launch. | Device sessions still need customer consent, tenant-specific authentication and Dataverse privileges. |
| Distribution | One release updates all users. Requires a hosted service and operations support. | Requires packaging, distribution and version management. Can integrate directly with local tooling. |

Reconsider desktop if an approved backend cannot reach the organizations, if trace processing must remain on a workstation, or if local development tools become the main use case. Keep the correlation domain independent of the host. A desktop client would need its own public-client authentication flow. Do not distribute confidential web credentials.

### Projects and dependency direction

| Proposed project | Responsibility and boundary |
| --- | --- |
| `Studio.Correlation` | Immutable domain types, grouping, interval math, candidate rules, summaries. No HTTP, UI, session, storage or Dataverse dependencies. |
| `Studio.Traces` | Application handlers for search, open, continue, refresh, inspect, compare, save structured views, report and export. Owns interfaces for the reader, policy, session store, audit and clock. References Correlation. |
| `Studio.Dataverse` | Implements reader and capability probes with typed, allowlisted GET requests and streaming JSON. Maps source DTOs before returning. References application interfaces. |
| `Studio.Environments` | Owns private cards, aliases, favorites, account hints, capability testing, configuration validation and activity summaries. Saves verified organizations, coordinates scoped Microsoft sign-in and consent, performs discovery and checks, and opens one immutable account and target context per tab. |
| `Studio.Web` | Composition root, Microsoft.Identity.Web, OIDC schemes, target registry, authorization, validation, cookies, problem responses, rate control and static files. |
| `studio-client` | Shell, Environments, accessible correlation list, Waterfall, Operation tree, Executions, inspector, comparison, saved views and reports. Consumes generated API types and server evidence. |
| `tests` | Domain, adapter, contract, UI, performance and authorized sandbox suites. A separate test host supplies the fixture reader. |

Expose a build-time module registration containing key, route, title, required capabilities and read/write classification. The shell supplies immutable environment context, cancellation, routing and audit hooks. Register only the Trace Explorer read module. A new module must define its own server policies. A hidden menu item is never an authorization check.

## 2. Identity, access and isolation

### Feature 005 implementation

The [application access design](../specs/005-application-access/plan.md) extends the delegated flow below. Studio always authenticates the human first. Application setup is available only after authentication. The browser supplies either a single credential for verification or an opaque saved option. A verified application can serve a person who has no personal discovery entry. Customer Entra and Dataverse configuration remains external to Studio.

| Component | Runtime responsibility |
| --- | --- |
| `ApplicationEndpoints`, `ApplicationConnections` | Gate JSON upload by session, tab, origin and CSRF. Validate the commercial origin, acquire a dedicated token and match organization, tenant, API pair and effective user. Authorize before the metadata probe. Recheck the receipt at confirmation. |
| `ApplicationTokens`, `ApplicationSigners` | Isolate MSAL state per attempt. Accept one secret, PFX or approved signing alias. A fresh test cannot borrow a warm token. Release signers on expiry, cancellation, replacement or logout. |
| `ApplicationStore` | Keep versioned grants, assignments, administrative audit and protected references in a single-host SQLite database. Stage material outside the session lock. Publish on confirmation, compensate a failed card update and retire abandoned vault material. |
| `ApplicationAdministration` | Prove the active delegated user’s System Administrator role on the target. Check direct and team roles. Bound manager rights to the Studio owner, environment, application and ceiling. Compare revisions on changes. |
| `ApplicationSessions`, `Traces` | Intersect caller and customer limits, invalidate changed scopes, link cancellation to the active tab and reauthorize before returning results. Discard obsolete snapshots when a new selection starts. |

The setup guide documents [configuration, offboarding and rollback](Live-Setup.md#application-access). Single-process revocation and controlled tests are the development boundary. Public hosting, workload identity rollout and operational checks remain subject to the [qualification record](../specs/005-application-access/live-validation.md).

### Saved environments and per-tab access

A saved environment is the only user-managed access record. The Studio owner, the principal selected in the **resource tenant**, and the Dataverse system user in a specific organization serve different purposes. For example, Alex can be a member in Contoso and a guest in Fabrikam. Neither an email match nor a shared home directory proves that the customer identities are interchangeable. Never expose a separate account directory, connection editor or credential record.

| Record | Identity and fields | Storage and rules |
| --- | --- | --- |
| Studio owner | Cloud, validated issuer, owner tenant ID and owner object ID. | Derived only from the primary sign-in. Use [validated tenant and object claims](https://learn.microsoft.com/en-us/entra/identity-platform/claims-validation#validate-the-subject). An alternate owner identity has a separate saved environment list. |
| Customer policy | Cloud, resource tenant ID, policy revision, blocked status and capability limits. | Server-controlled restrictions over conservative defaults. A new supported tenant can begin onboarding without a pre-created entry. First use grants no customer administration rights. |
| Environment flow | Random ID, owner session, tab ID, expected generation, intent, tenant, optional pinned target and expected principal, candidate handles, protected transaction state, expiry and policy revision. | Short-lived server state. Isolate candidate credentials from the active workspace. Clear on cancellation, rejection, expiry, sign-out or consumption. |
| Verified target | Cloud, resource tenant ID, organization GUID, optional Power Platform environment ID, resource and API origins, risk classification, version and random `targetRef`. | Server-maintained from trusted discovery and verification. Unique active binding per cloud, tenant and organization. Display labels may collide. No public enumeration. Retire old references on rebinding. |
| Saved environment | Random `savedEnvironmentId`, owner key, cloud, resource tenant ID, organization GUID, trusted target reference, private alias, favorite flag, last verified account reference, last opened UTC and revision. | One private row per owner and organization in its tenant. Changes to preferences never change the pinned target. No password, token, trace, permission grant or user-managed account name. |
| Account hint | Owner-scoped environment key, tenant-local principal key, protected minimal display hint and last verified time. | Deduplicate under that card. Remembering an account authorizes no operation. Keep no credentials. Prefer the active tab's verified identity to any hint. |
| Saved view | Private namespace defined below, opaque view ID, name, versioned criteria, sort, favorite, default and revision. | Unique optional default per namespace. No result handles or signal of another principal's views, including counts. |
| Active workspace | Opaque workspace ID, owner session, saved environment ID, cloud, resource tenant, target version, verified tenant-local object ID, Dataverse user ID, capabilities, policy revision and generation. | A snapshot of the account actually verified for this tab. Never resolve active identity through a mutable last-used hint. |

Use an application-owned relational store with an enforced unique key `(ownerKey, cloud, resourceTenantId, organizationId)`. Use an owner-scoped foreign key for the workspace's saved environment and a corresponding tenant and organization constraint on the trusted target. Apply owner filters to every lookup, join, edit, dependency query and deletion. Encrypt metadata at rest. A saved environment is created only by a successful Open. Expired access can leave the private card visible with a Reconnect action.

**Concurrency.** Concurrent first opens for the same key converge on a single row using an atomic insert or update. Update the hint only from a successful commit. The last successful commit wins for display on future opens. Hint revisions do not invalidate another tab. Use separate target and policy versions for access control. Never mutate the tenant or organization in place. On origin drift, suspend the target and require rediscovery and confirmation. A changed organization requires Add environment. Retire obsolete shared references.

### Card preferences and account controls

Use a distinct preferences revision for alias and favorite edits. Show the discovery label and verified host even when an alias is present. Filter private card metadata by label, tenant, permitted account hint and hostname. Do not initiate discovery or trace reads while typing. Sort favorites first, then use a stable label and key order. A missing or expired account prompts the user. Never automatically choose the next identity.

- **Test** is an explicit, isolated capability probe. Reuse the current target validation and minimal metadata check under the intended account. Report organization, identity, metadata result, applicable detail policy, capture setting and observation time. If text usability has not been observed under a permitted request, return unknown. Do not fetch diagnostic bodies to determine permission. Test returns neither credentials nor an Open receipt. Its result cannot replace the normal verification.
- **Sign out of account** invalidates the indicated owner's active account binding to this environment, ends affected workspace generations and releases unreferenced cache entries. Keep the hint marked as requiring sign-in. **Forget account** also removes the hint, its saved views and any reference to it as last used after impact review. Preserve other principals and the environment. **Studio sign-out** terminates the Studio session across tabs.
- **Activity log** is an owner-private presentation of environment actions. Keep it separate from operational and security audit streams. Display only permitted targets, UTC, action, outcome and a minimal account label. Exclude query values, access tokens, trace IDs, notes and diagnostics. Remove personal activity references on forget. The offline log keeps the 50 most recent entries. Set a live retention and deletion policy before enabling the feature.

### Public sign-in and application registrations

Use two publisher-managed [multitenant Entra registrations](https://learn.microsoft.com/en-us/entra/identity-platform/single-and-multi-tenant-apps) per deployment stage. Select **Accounts in any organizational directory** (`AzureADMultipleOrgs`). Both use confidential web clients. Public distribution describes who can use the service. Only the backend holds the client certificates. Splitting the clients keeps signing in to Studio independent of granting Dataverse access in an owner's directory.

| Registration | Authority and callback | Minimum permissions and purpose |
| --- | --- | --- |
| Studio sign-in | `https://login.microsoftonline.com/organizations/v2.0` for entry. Dedicated `/signin-studio` callback and `/consent/studio` admin return. | OIDC `openid profile` to establish the owner. No Dynamics or Graph data access. |
| Studio Dataverse connector | `https://login.microsoftonline.com/{resourceTenantId}/v2.0` for a selected GUID. Separate `/signin-connector` and `/consent/connector` handlers. | OIDC `openid profile`, `offline_access` for session renewal and delegated Dynamics CRM `user_impersonation`. Request tokens separately for discovery and the selected environment. No application permissions, directory listing or background harvesting. |

Register exact HTTPS callback and sign-out URLs. Disable implicit flows and public-client fallback. Use server-side [authorization code with PKCE](https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-auth-code-flow#request-an-authorization-code), Microsoft.Identity.Web and MSAL. Use separate named schemes, state protectors and temporary connector authentication. Only the owner scheme can establish the primary cookie. Keep signing credentials in a managed vault, rotate with overlap, separate stages and remove unused default permissions. [Verify the publisher](https://learn.microsoft.com/en-us/entra/identity-platform/publisher-verification-overview) for both registrations as a product release gate. Publish both client IDs, verified domain, privacy and support links.

### Add, open, reconnect and switch accounts

1. **Establish the owner.** Validate the sign-in through Entra middleware with issuer validation enabled for multitenant sign-in. Check trusted cloud metadata, signature, issuer corresponding to the GUID `tid`, audience for this scheme, lifetime, nonce and nonempty `oid`. Apply owner restrictions. No automatic role assignment. Owner sign-in does not require the publisher to invite the user.
2. **Begin the action.** Add environment takes a selected customer tenant GUID. Saved-target actions derive the tenant and organization from the owner's entry. Construct the authority on the fixed commercial host. Start a flow with a 10-minute lifetime and one-use authorization transaction. Bind random state, nonce and PKCE verifier to the authenticated owner, session, tab, expected generation, intent, tenant, expected principal where applicable, app, exact redirect and allowlisted local return route.
3. **Select the identity.** Use a tenant-specific Microsoft challenge, including for B2B guests. Validate the connector ID token independently as in step 1. Require the expected tenant and consume state atomically. Reject a foreign, changed, expired or replayed response. Apply the intent rules below and complete any required consent. The connector cannot replace the owner cookie.
4. **Discover eligible targets.** Acquire a separate discovery token for that exact account and resource tenant. Add shows only eligible candidates from that flow. A saved-target action rediscovers and pins the exact organization. An endpoint, tenant or organization mismatch blocks access. Show the verified URL, risk and target identity. Display names do not participate in matching.
5. **Verify the organization.** Request `{resourceOrigin}/.default` using the same account and tenant. Use the separate API origin to call [WhoAmI](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/whoamiresponse?view=dataverse-latest) at `GET /api/data/v9.2/WhoAmI`. Require its `OrganizationId` to equal the discovered organization and its `UserId` to be nonempty. Bind the Dataverse user separately from the Entra object. Reject unexpected changes before any trace call. Treat [downstream access tokens as opaque](https://learn.microsoft.com/en-us/entra/identity-platform/access-tokens).
6. **Check access automatically.** Issue a minimal authorized read of `GET /api/data/v9.2/plugintracelogs?$select=plugintracelogid&$top=1`. Discard the row, if any. Success includes an empty collection. A denial blocks Open. Return only a safe result, verified target and identity summary, observation time and required confirmation. Probe the capture setting separately. Denial of that optional read displays Unknown.
7. **Commit Open.** Require confirmation for a new environment, a changed account, Production or Unknown. For an unchanged nonproduction entry, explicit Explore or a selector choice can initiate verification and finish Open in one interaction. Recheck session, target, principal, organization, policy and effective access at commit. Repeat discovery and the delegated probes if the evidence expired or changed. No trace content is displayed before the commit.

| User action | Identity rule | Successful outcome |
| --- | --- | --- |
| Add environment | Choose customer and Microsoft account. The offline picker uses samples before sign-in. Live organization choices come from the authenticated discovery response. | Save or reuse a single verified target after review. |
| Explore or select | Resolve the tab's existing principal for the current target, otherwise show the saved hint. A missing or unusable hint requires explicit Microsoft selection and review. | Reopen under fresh authorization. An already active destination can resume its still-authorized workspace. |
| Switch account | Keep the organization fixed. Start explicit account selection in that resource tenant and verify the new principal. | Change only the initiating tab on Open. Update the same saved entry's last-used hint. |
| Reconnect | Pin the interrupted workspace's tenant-local principal and target. Reject account substitution and offer a separate Switch account action. | Create a newly verified generation and refetch any requested evidence. |

**Atomic transition.** Keep a candidate flow separate from the current authorized view. Permit only one current flow per workspace. Starting a new one supersedes the old transaction. The server binds a one-use Open receipt to the flow, owner, session, tab, generation, verified principal, target, versions and risk. Expire the receipt after two minutes or at the earlier flow expiry. Production and Unknown require an explicit action naming that target and account. A changed target, grant or classification invalidates the receipt.

After successful checks, compare the expected generation and revocation state and commit the saved entry, refreshed hint and new workspace generation together. Invalidate the previous generation synchronously. Cancel old requests, clear search, selection, scoped history, detail text, event rows, comparison handles, scoped view lists, private drafts, timers, reports, exports and continuations. Drop stale replies at both server and client. Cancellation or failed verification discards only the candidate. Purge the existing workspace too if it lost access. Section 6 defines the request and conflict handling.

### Consent and customer approval

[Entra consent policies](https://learn.microsoft.com/en-us/entra/identity-platform/howto-convert-app-to-be-multi-tenant) determine whether a member can consent or an administrator is required. The owner directory may require approval of Studio sign-in. A customer directory separately controls the connector. Explain the client ID, target tenant, publisher and permissions at each step. A successful approval in A has no effect on B.

| Situation | Server and user behavior |
| --- | --- |
| User consent permitted | Let Microsoft present the permission prompt. On success finish the original validated challenge. A consent record is never sufficient to read a trace. |
| Administrator required | Stop the affected flow. Offer the customer's existing approval process or a tenant-specific admin handoff for the correct app. Provide instructions that can be copied without a user session, code, token, trace ID or return URL. The original user can retry later. |
| Administrator opens instructions | Start a fresh, independent, expiring transaction in the admin’s browser. Support first use even when the requester cannot sign in. Construct a tenant-specific [v2 admin consent request](https://learn.microsoft.com/en-us/entra/identity-platform/v2-admin-consent) with fixed client ID, exact app-specific redirect, reviewed scopes and single-use state. Use `openid profile` for the Studio app or the Dynamics resource `/.default` for the connector. Review every static permission included by `/.default`. Explain the organization-wide impact. |
| Approval callback | Check and consume state. Ignore returned `tenant` and `admin_consent` as authority. Show a receipt or error only. Never attach the administrator's account to the requester's session, open an environment, or set a global authorized flag. Require the original user to run a new tenant-specific challenge and verification. |
| Consent declined, admin pending or policy denial | Give a safe reason, target directory and support reference. Offer retry or explicit account selection. No prompt loop, automatic alternate tenant or broader scope. Pending instructions survive only as guidance after transaction expiry. |

### Trusted discovery and target validation

Use the [Global Discovery Service](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/discovery-service) with its own target-tenant token. Use the confidential client's [Dataverse scope convention](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/authenticate-oauth#use-the-accesstoken-with-your-requests) with the commercial discovery origin, then separately with the selected organization resource. Validate both resource requests in the two-tenant qualification run.

```http
GET https://globaldisco.crm.dynamics.com/api/discovery/v2.0/Instances?$select=TenantId,Id,EnvironmentId,Url,ApiUrl,FriendlyName,State
```

- Keep enabled records (`State == 0`) whose `TenantId` equals the verified connector tenant. `Id` is the expected organization GUID. `EnvironmentId` is an optional string. Derive resource origin from `Url` and API origin from `ApiUrl`. Apply platform and customer restrictions. A friendly name is display text.
- Accept only canonical HTTPS origins on port 443 with exact supported commercial Dataverse host patterns from a maintained cloud catalog. Reject user-info, extra paths, queries, fragments, redirects, IP literals, private destinations and unsupported cloud regions. Restrict outbound traffic. Treat a pasted URL solely as a filter over already trusted results. Never send a token to a caller-supplied host.
- Empty discovery can reflect membership, security groups or discovery limitations. Organizations accessible only by delegated administration are [omitted from discovery](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/discovery-service#limitations) and outside the initial support boundary. Offer rediscovery, a different account or customer-admin help. No manual bypass. Test B2B discovery explicitly. A [guest restriction](https://learn.microsoft.com/en-us/power-platform/admin/security/guest-access), Conditional Access, licensing, environment membership or [application policy](https://learn.microsoft.com/en-us/power-platform/admin/control-app-access-environment) may independently prevent access. Report the precise cause only when the dependency establishes it.
- Discovery does not establish production status. Use trusted administrative classification where available. Default to **Unknown** with the same confirmation as production. A display label cannot lower the risk classification.

Illustrative verified target record. The origins are deliberately non-routable examples. Never use this record to seed an actual customer.

```json
{
  "targetRef": "target-example",
  "version": 1,
  "displayName": "Sales Test",
  "cloud": "Commercial",
  "resourceTenantId": "f636e50a-76c8-4aad-9cd4-424eba35ccad",
  "organizationId": "71b76a1a-0182-48d1-aa54-6601126adf16",
  "resourceOrigin": "https://sales.example.invalid",
  "apiOrigin": "https://sales.api.example.invalid",
  "classification": "Unknown",
  "timingPolicy": "disabled",
  "watchEnabled": false,
  "exportEnabled": false
}
```

### Authorization model

Effective access is the intersection of a valid Studio owner session, the tab’s verified account and environment, current customer and Studio policy, the action grant, and Dataverse enforcement under the selected principal. An external user needs no membership in the publisher's tenant. A valid new customer starts with metadata only after the trace probe succeeds. Positive grants for additional capabilities must come from trusted policy scoped to the resource tenant, organization and principal. Deny on policy lookup failure. A feature flag can remove access only. Dynamics CRM delegated access is broader than read-only. Enforce the explorer's read-only contract through typed GET operations and verify it at the HTTP boundary.

| Capability | Permitted server behavior | When absent |
| --- | --- | --- |
| `Trace.Read` | Project metadata and open authorized correlations. Required for all other capabilities. | Reject the operation. On revocation clear all protected state. |
| `Trace.Classify` | Inspect bounded exception content in memory, return presence state only. | Do not request exception content or show exception totals. |
| `Trace.Detail` | Requires Classify. Return policy-masked exception or trace text on demand. Permit masked exception phrase search and its match counts. | No text, snippets, phrase matching, or phrase-derived counts. |
| `Trace.Enrich` | Read a selected current registration and permitted organization information. | Show unavailable or unknown. Never infer historical stage. |
| `Trace.Export` | Allow preview and sanitized export of authorized evidence after validation. | No downloadable payload. |

[Microsoft's tracing guidance](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/logging-tracing#access-to-sensitive-columns) documents restricted access to `messageblock`. Let Dataverse decide what the caller can read. When the source returns null show “Empty or restricted”. Do not ask for elevation or test alternate credentials.

**Session lifecycle.** Use a protected [MSAL token cache](https://learn.microsoft.com/en-us/entra/msal/dotnet/how-to/token-cache-serialization) outside saved environment storage. Isolate delegated cache partitions by deployment, client, cloud, owner, session, resource tenant, tenant-local object ID and the exact MSAL account key. Preserve MSAL's own account, tenant, client and resource selection. No tokens in application cookies, browser storage or environment metadata. Disconnect releases one workspace. Evict credentials when the last authorized reference in that partition is released. A remembered account hint is never such a reference. Studio sign-out invalidates every tab in that session, clears its token partitions and cancels outstanding challenges. Neither action promises global sign-out from Microsoft. Use Secure, HTTP-only session cookies and SameSite settings compatible with the identity middleware. Enforce [anti-forgery validation](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0) on authenticated POST routes. The 10-minute investigation idle timeout is independent of the sign-in lifetime. On session expiry clear handles and content. On investigation expiry retain sign-in if still valid and offer a fresh read.

**Expiry and revocation.** Bind the exact MSAL account in the verified tenant and session partition and use the tenant-specific authority for every token request. Never choose the first cached account or fall back to the owner. Encrypt cache entries and restrict key access. Use a temporary transaction partition until Open commits. Expire it on cancellation. Silent renewal must not change the tenant or account. For interaction, including MFA or a Conditional Access claims challenge, suspend affected work, clear sensitive output and start a fresh bound challenge. Pass claims only through the trusted identity library. Reverify before reopening. Do not automatically replay a download.

| Event | Invalidation boundary and recovery |
| --- | --- |
| One account loses environment access | Stop that principal's work on the affected organization across tabs and sessions. Drop snapshots, cursors, previews, queued responses and pending exports. Keep unrelated scopes valid. Do not infer a tenant-wide revocation from a single 403. |
| Customer or platform disables the connector for a directory | On a verified block bump its policy revision and invalidate dependent handles, pending challenges and token partitions across replicas. Refuse new access until permitted and verified again. A customer administrator can withdraw grants or restrict the enterprise application in Entra. |
| Disconnect this tab | Invalidate the workspace generation, cancel this tab's outstanding flows and purge its results. Retain the saved entry and leave other tabs alone. |
| Forget environment | Show the affected workspaces across this owner's sessions. Require explicit confirmation against a fresh impact check. Revoke dependent workspaces and pending flows before deleting the saved entry, account hints, saved views and private activity references. Evict unreferenced credentials. Never delete a global target referenced by another owner. |
| Forget customer | Apply the same confirmed operation across this owner's environments, candidate flows and cache partitions for the selected resource tenant. No changes to other owners, Entra grants or Dataverse roles. |
| Studio owner session lost | Invalidate every tab and delegated partition in that session, across resource tenants. Saved environments survive ordinary sign-out. Account deletion purges owned metadata under the published retention policy. |

External revocation can take time to surface. Recheck local policy and generation on every request and before returning output. Reprobe delegated trace read before resuming an idle workspace, serving a cached report or releasing an export. On detected denial revoke affected handles immediately, notify active clients and recheck on tab focus. Expire idle state even when a client is disconnected. Document the limits of external revocation and previously downloaded files. Never promise instant Entra revocation.

## 3. Data contracts and normalization

Use the [Plug-in Trace Log Web API entity](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/plugintracelog?view=dataverse-latest) under `/api/data/v9.2/plugintracelogs`. Keep a fixed projection for each operation. Parse timestamps as `DateTimeOffset`, normalize to UTC, preserve fractional precision server-side and serialize ISO 8601. All durations and offsets below are milliseconds.

| Native logical fields | Domain representation and rule |
| --- | --- |
| `plugintracelogid`, `organizationid` | Nonempty row GUID is mandatory. Scope comes from the verified workspace. A conflicting returned organization aborts the read. An omitted organization requires the already verified origin and a data-quality warning. |
| `correlationid`, `requestid` | Nullable GUIDs. Normalize missing, malformed and zero to absent with reason. Never use an absent value as a shared grouping key. |
| `typename`, `pluginstepid` | Optional class name and step GUID. Keep raw class spelling. Never deduplicate by type or registration. |
| `messagename`, `primaryentity` | Optional operation label and table. Support custom messages, missing table and multiple labels per request. |
| `mode`, `operationtype` | Mode 0 sync, 1 async. Code kind 0 unknown, 1 plug-in, 2 workflow activity. Preserve unknown numeric codes. |
| `depth` | Positive integer or unknown. Preserve invalid source values in diagnostic flags. No hard-coded maximum depth assumption. |
| `performanceexecutionstarttime`, `performanceexecutionduration` | Nullable start and nonnegative integer duration. Checked addition derives end. Negative values, overflow and malformed fields cannot supply a usable interval. |
| `performanceconstructorstarttime`, `performanceconstructorduration` | Optional separate constructor interval. Display independently. Exclude from execution and window calculations. |
| `createdon` | Log creation instant for discovery and fallback display order. Never substitute it for execution start. |
| `exceptiondetails`, `messageblock` | Restricted detail projections only. Keep raw text outside the domain model and snapshot. Store classification state only after an authorized check. |

Never select `configuration`, `secureconfiguration` or `profile`. The SDK [execution context](https://learn.microsoft.com/en-us/dotnet/api/microsoft.xrm.sdk.iexecutioncontext?view=dataverse-sdk-latest) includes information absent from native trace rows. In particular, `OperationId` represents a related system job. An execution cannot be joined to a job, business record, user action or historical stage by assuming that such a column is present.

### Captured context and event evidence

Keep optional context separate from the native DTO. Permit a source adapter to supply a provenance label, capture time where known, captured assembly version, business reference, customer label, record identifier, initiating principal and job identifier. Each value must be linked to the authorized execution or correlation. Preserve an unavailable field as unknown. A current registration lookup cannot supply a historical assembly version. Never parse arbitrary trace text into claimed identities, authoritative record links or an event clock.

An event carries its source execution key, source sequence, measured offset in milliseconds from that execution's start or a trusted absolute source timestamp, severity and permitted message. Stable order uses measured time and then source sequence. Show the offset only when supplied or when both timestamps are comparable. Keep missing or invalid offsets out of the timed plot. The selected event does not alter execution duration, exception classification or inferred callers. Hide unavailable evidence and explain why. Access to text-bearing events requires Detail and an authorized source. Do not transfer hidden fields for client-side suppression, search suggestions, report groupings or comparison labels.

In the reference sample, the execution starts before the address dependency. HTTP 422 appears at +614 ms relative to `ValidateAddress`. A native trace with the same words but no reliable timestamp has only trace lines. The hosted release can ship with the Events empty state until an independently authorized source is present.

### Keys and state

```text
Scope         = (cloud, resourceTenantId, verifiedOrganizationId)
ExecutionKey  = (Scope, traceRowId)
Investigation = (Scope, correlationId) or singleton(ExecutionKey)
RequestGroup  = (Investigation, requestId) or unassigned(ExecutionKey)
Owner         = (studioOwner, session, workspaceId, savedEnvironmentId,
                 connectedTenantPrincipal, dataverseUser, Scope, targetVersion, generation)
Snapshot      = (Owner, handle, revision, queryKind, asOfUtc, policyVersion,
                 rowMap, checkedStates, groups, relationships, coverage)
```

Verify the response's bound request context against Owner and Scope **before** deduplication, aggregation or inference. A foreign tenant, unexpected organization or superseded binding aborts that page without merging any of it. A source trace row need not contain a tenant field. The tenant comes from the verified request context. Use distinct tagged types for singletons and actual GUID groups. Scope data never crosses a principal boundary in caches, work queues or responses. Unknown request rows receive individual placeholders outside known request counts. Invalid primary keys are quarantined and counted. A conflicting duplicate row cannot overwrite a verified observation silently. Mark it contested, suppress related inference, re-read it once under the same scope and omit it with a warning if the conflict persists.

| Independent state | Allowed values or fields |
| --- | --- |
| Metadata read | `loading`, `more`, `exhausted`, `interrupted`, `limited`. Also record count, cause, as-of time and whether a stale revision is visible. |
| Capture | Current `off`, `exceptions`, `all` or `unknown` with read time. Historical coverage always unknown. |
| Exception scan | Eligible, checked, unavailable and unchecked counts. Row status `recorded`, `noneRecorded`, `unavailable` or `unchecked`. |
| Selected content | `notRequested`, `available`, `emptyOrRestricted`, `denied`, `unavailable` or `clipped`, held only for the active inspector. |
| Timing | Source precision policy, valid interval count, unknown starts, unusable durations, inference enabled, and reason for suppression. |

## 4. Query plans and bounded reads

### Discovery

Validate a typed input union. Exactly one of an ID lookup or a bounded creation-time window is allowed. Normalize GUIDs, require positive range widths, reject an end before the start and cap searches at 366 elapsed days. Convert the start of the first local calendar day and the start of the day following the selected end date to UTC. Use half-open windows so clock changes and month boundaries are handled consistently. Rolling 3, 7 and 30 day presets use elapsed time. Validate the time range, integer limits, filter names and lengths before constructing a query.

Define `M` as the following projection. `C` is M plus both constructor fields. The notation below shows the logical query before URL encoding. The server replaces the named projection and placeholders, escapes string literals by doubling apostrophes, then encodes exactly once.

```text
M = plugintracelogid,organizationid,correlationid,requestid,createdon,
    typename,pluginstepid,messagename,primaryentity,mode,operationtype,
    depth,performanceexecutionstarttime,performanceexecutionduration

GET /plugintracelogs?$select={M}
  &$filter=createdon ge 2026-05-12T09:30:00Z and
           createdon lt 2026-05-12T09:45:00Z and depth ge 3
  &$orderby=createdon desc,plugintracelogid asc
Prefer: odata.maxpagesize=100
```

Use [OData filtering](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/query/filter-rows) with exact matches for message, table, type, step and mode and range comparisons for depth and duration. Omit inactive filters. Return matched rows grouped by investigation key, ordered by latest match and stable key. Match counts refer only to loaded matches.

**Filter granularity.** Evaluate all execution predicates against one authorized row, including its own classification, duration, depth and captured version. Intersect matching row IDs before grouping by correlation. Apply genuine group predicates such as evidence coverage to those groups. A business reference may identify a group only when its source explicitly assigns it there. Do not satisfy several execution predicates using different siblings. If an enabled adapter supports a predicate outside M, evaluate it on the bounded authorized projection, track checked, unknown and remaining counts and continue on the original cursor. Never request fictional native fields. Disable an unsupported filter with a reason. Distinguish metadata-only permissions, source coverage, historical uncertainty and partial pages.

Within the six-execution address failure, `NormaliseContact` is depth 2. A minimum-depth-3 search naming it must exclude that row, even though `ValidateAddress` is at depth 3. Searching for the latter contributes one row to the search metrics. Expanding it loads six contextual records without changing that denominator.

| Input | Read plan |
| --- | --- |
| Correlation GUID | Open the scoped correlation directly. Omit recent dates and all discovery filters. |
| Request GUID | Query `requestid eq {guid}` using M without a time predicate. Page until exhausted or limited. Show the choices, including singletons, if ambiguous or paging is incomplete. Never silently use the first match. |
| Trace GUID | Read `/plugintracelogs({guid})?$select={C}`. Verify the selected row, then expand its correlation or show only the singleton. |
| Presence or phrase | Fetch the structured metadata page, classify eligible IDs and retain matches only. Keep track of unchecked IDs and scanned pages for continuation. |

### Expand and pin

When opening a search hit, verify its row by ID, verify any supplied correlation and reserve one slot for that anchor. A mismatched pair returns a generic unavailable result. A valid correlation triggers a new request. Log creation time orders the upstream pages. Domain ordering is independent.

```http
GET /api/data/v9.2/plugintracelogs?$select={C}
  &$filter=correlationid eq 5c17be32-ec17-4747-93c2-5b98feac1384
  &$orderby=createdon asc,plugintracelogid asc
Accept: application/json
OData-Version: 4.0
OData-MaxVersion: 4.0
Prefer: odata.maxpagesize=250
```

Count the anchor once. Add rows by execution key. If the pinned row arrives in a later page, deduplicate. If a page crosses the remaining row budget, retain only a bounded, authorized remainder for the next continuation, or stop with `limited` and an explicit cause. Never discard a page suffix and then claim complete paging.

### Classify exceptions and inspect details

Avoid general predicates on large text columns. [Dataverse query guidance](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/query-antipatterns) motivates a second, bounded read over known IDs. For a permitted scan, group at most 25 authorized IDs per request.

```http
GET /api/data/v9.2/plugintracelogs?$select=plugintracelogid,organizationid,correlationid,exceptiondetails
  &$filter=(plugintracelogid eq 6b8921e3-39a1-4f91-a813-999c7123ffd4
        or plugintracelogid eq 64a198ea-39a1-4f91-a813-999c7123ffd3)
```

For each matching, scope-verified row, classify a nonblank value as recorded. A successfully inspected blank field is none recorded. A denied or missing row stays unavailable. A deferred read stays unchecked. For phrase matching require Detail, use an ordinal case-insensitive literal substring of masked text, limit the input to 120 characters, and discard text after checking. Never evaluate a user-supplied regular expression. Empty matches on the first page still allow continuing.

Read one selected field on demand, limited to `exceptiondetails` or `messageblock` plus identifying fields. Require that the row belongs to the active snapshot, then verify its authorization, organization and correlation again. Clear the prior inspector on selection change. Never include raw text in a bulk response, model cache or exception object.

Optional reads are `organizations({organizationId})?$select=plugintracelogsetting` and `sdkmessageprocessingsteps({stepId})?$select=name,stage,rank,modifiedon`. Deduplicate step lookups in the active authorized investigation. Source a step ID from a visible row. Mark the result **Current registration**. [Organization fields](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/organization?view=dataverse-latest) and [processing step fields](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/sdkmessageprocessingstep?view=dataverse-latest) define these optional projections.

### Resource limits and retry policy

| Proposed pilot budget | Action at the limit |
| --- | --- |
| 100 metadata rows per discovery page, 250 per correlation page | Use the original size on continuation. First paint after the first usable page. Do not block metadata rendering on text scans. |
| 1,000 unique correlation rows automatically, 5,000 unique rows per interactive snapshot | Require explicit continuation after the automatic threshold. At the hard limit, report a limited sample if work remains. |
| 8 MiB of decoded metadata per automatic read batch | Pause with resumable progress where possible. Enforce a per-snapshot memory allowance of 32 MiB, including buffered metadata and indexes. Otherwise return limited. |
| 200 rows or 2 MiB decoded text per scan, 128 KiB per inspector field | Require continuation. Mark truncated detail and any indeterminate phrase result. Never turn a partial nonmatch into a definitive negative. |
| Two in-flight Dataverse reads per user and organization across tabs, one request per paging chain | Queue with cancellation, prioritize selected content and pause secondary work when the environment is busy. |
| 20 seconds per interactive read attempt including retries | Return progress or a retryable error. A longer upstream cooldown must still expire before new work is permitted. |
| 10 minutes idle per handle with an initial ceiling of four handles per session | Invalidate oldest inactive handles first. Enforce a process memory ceiling, evicting idle state before rejecting new work. Expired handles return 410. |

Follow the exact [Dataverse next link](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/query/page-results) after checking HTTPS, the exact API origin of this verified binding, expected resource path and absence of user-info, redirect or fragment. Never use `$skip`, append parameters or rebuild the skip token. Stop on repeated links. A cursor is a random reference to server-side progress bound to the full Owner tuple, query kind, criteria, revision, task, page state and expiry. For phrase continuation compare a session-keyed digest of the resubmitted phrase. Do not store the phrase in a URL or cursor.

On 429 honor [Retry-After](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/api-limits) across the affected cloud, resource tenant, Dataverse user and organization. Retry idempotent reads on transient network or 5xx failures at most twice with jitter inside the deadline. Avoid compounded middleware retries. Let identity middleware attempt silent renewal once for an expired token. Authorization denials and invalid queries are terminal for that attempt. Apply separate per-owner, per-customer and service-wide concurrency budgets. Do not let one busy customer exhaust the public service or learn another customer’s activity.

## 5. Correlation algorithm

Build an immutable result from an authorized snapshot and a versioned policy. The core function has no external side effects. Search filters never enter it. Build the observed request hierarchy separately from candidate execution-to-execution relationships. [Execution depth](https://learn.microsoft.com/en-us/dotnet/api/microsoft.xrm.sdk.iexecutioncontext.depth?view=dataverse-sdk-latest) is diagnostic evidence. Equal depths or adjacent records alone establish no parent.

### Ordering, precision and placement

1. Normalize GUIDs, deduplicate row IDs and validate scope. Group by correlation, then known request, then message and table for display. Preserve every unique execution.
2. Build positive intervals for valid starts and durations. A zero duration is a point marker and valid for duration statistics. Exclude point markers from caller inference and interval coverage. Missing-start records retain valid duration labels and no positioned bar.
3. Sort positioned rows by UTC start, ascending depth with unknown last, descending end with unknown last, then canonical GUID text in ordinal order. Sort unplaced rows afterward by creation time, with missing last, then ID. This ordering supports stable display only.
4. Partition by mode. Use separate axes for async and sync where gaps would compress the display. Retain absolute UTC times and a labeled offset from the earliest valid synchronous start. The unknown-mode lane never contributes to a synchronous window.
5. Build an interval index by synchronous depth. Keep untimed or otherwise uncertain candidates visible to the decision rule. Assign stable aliases within a session without renumbering already displayed requests on new pages.

### Candidate policy v1

Default live policy is **disabled**. Controlled sandbox trials must justify conservative endpoint error bounds, including time resolution, clock variation and duration rounding. Represent an endpoint with recorded value `t` and bound `e` as `[t−e, t+e]`. A strict enclosure requires both `latest(p.start) < earliest(c.start)` and `earliest(p.end) > latest(c.end)`. A tie at either boundary cannot establish strict enclosure. Use zero bounds only for the precise synthetic fixture suite. Revert to disabled when measurement quality changes.

```text
For each normalized execution c in its investigation
  if mode is async or unknown     return independent(mode)
  if correlation absent           return standalone
  if depth unknown                return unresolved(unknownDepth)
  if depth is 1                   return topLevelObserved
  if c lacks a positive interval  return unresolved(unplaced)
  if policy disabled              return unavailable(precisionUnverified)

  P = all same-scope sync rows at exactly c.depth - 1
  S = members of P that strictly enclose c under both error bounds
  U = remaining members of P for which containment cannot be ruled out

  if the candidate budget ran out return unresolved(candidateLimit)
  if count(S) >= 2                return ambiguous(S, U)
  if U is nonempty                return unresolved(uncertainTiming, S, U)
  if count(S) == 1                return inferred(single(S))
  return unresolved(noEnclosingCaller)
```

A member goes into U when its timing is missing or too uncertain to exclude it, including ties. With finite bounds, rule out a candidate if its earliest start is later than the child's latest start or its latest end is earlier than the child's earliest end. No jump over a missing depth. Different requests and messages are allowed. Repeated type, entity, execution order, creation timestamp, current rank and log text cannot break ties. An async job might trigger separate sync work. The engine never fabricates that bridge.

Return status, nullable chosen parent, strict and uncertain candidate IDs, reason codes, compared endpoints, policy version and a provisional flag. Set parent only for an inferred link. Mark inferences provisional whenever metadata paging has outstanding work, conflicts or limits. The source may still be incomplete after all pages are read. Withhold definitive caller claims in every native-only state.

**Complexity.** Sorting and an interval index support roughly `O(n log n + k)` work for n rows and k reported candidates. Avoid unbounded enumeration for highly overlapping intervals. Precompute missing-time counts per depth. Initially budget 100 displayed candidates per row and 20,000 candidate evaluations per snapshot in stable order. On exhausted work mark affected links unresolved. Never select a sole caller from a truncated list. Each inferred edge decreases depth on traversal toward the caller, preventing cycles.

### Worked decision

In `fault`, the precise child C uses [90, 150] ms. The B interval [45, 215] ms encloses C with margins 45 and 65 ms. The earlier depth-1 V cannot be C's caller. In `overlap`, X at [65, 200] ms also encloses C. The UI drops the B-only link and shows B and X. This change must happen without moving the selected execution.

### Metric definitions

| Metric | Computation |
| --- | --- |
| Observed synchronous window | Maximum end minus minimum start among positive sync intervals. Return null when none exist. Label approximate when precision is unverified. |
| Synchronous union | Sort positive sync intervals by start. Maintain the maximum current end. Merge overlaps or touching boundaries and sum disjoint lengths. Return null without intervals. |
| Gaps | Window minus union. For `fault`, the union is 12 + 250 = 262 ms and the gap is 8 ms. No claim about what filled the gap. |
| Longest execution | Maximum valid duration per mode, including untimed durations. Keep all ties. Constructor time remains separate. |
| Exception rows | Count recorded rows over checked rows only. Return an unavailable count without permission. Count distinct known affected correlations separately from uncorrelated rows. |
| Duration report | Partition by type, message, table and mode. Use all valid durations. Median averages the middle pair for even samples. At n ≥ 20 use the one-based rank `ceil(0.95 × n)` for p95. |
| Repetition | Within a correlation group by type, step, message and table. Highlight repeated instances at increasing observed depths as a diagnostic lead. Do not classify recursion automatically. |

### Comparing investigations

The comparison is a read-only projection over two immutable investigation revisions. It never modifies their grouping, caller estimates, historical versions or the source search population. Display the two selected cases and direction explicitly.

1. **Validate scope.** Resolve both handles again against the same Owner, Scope, generation, policy and current grants. Require distinct correlation IDs. Reject a singleton, a stale revision or scope mismatch. A second tab or a different principal cannot supply a comparison side. Check both sides again before sending the projection.
2. **Select candidates.** Identify each root operation from consistent observed top-level request evidence. Require equal root message **and** primary table, equal known root mode and compatible evidence coverage. Exclude conflicting or missing root identity. An equally unknown native capture history may be compared only as observed data with the same limitations displayed. Do not present partial or exception-only data as a full run. Retain both scope labels and warn about unavailable evidence. Offer a clear empty state instead of matching by message alone.
3. **Align calls.** Partition by full plug-in type, message, table and mode. Within each side assign occurrence ordinals in deterministic execution order from section 5. Join the two partitions by tuple and ordinal, preserving unmatched rows on both sides. Never pair by short type name or collapse repeated calls. Show when repeated instances are paired by order only. Keep depth, step and captured version as side-by-side evidence rather than using version to exclude a change. Mark unknown identity, uncertain ordering and incomplete counterparts explicitly.
4. **Calculate differences.** Use `comparisonMs − baselineMs` for a comparable timed pair and `100 × differenceMs / baselineMs` only for a positive baseline. Never coerce null to zero. An extra row on either side has a presence label and no numeric delta. Report differing known captured versions independently of timing. Do not infer a release regression from two samples.
5. **Render.** Anchor each side to its own first measured execution and use a common elapsed scale for the two waterfalls. Apply the same scale on zoom. Place untimed calls in the table without bars. Compute each observed sync window from its own intervals and label any total span including async activity separately. Linked row selection navigates to the precise source execution under the same authorization. The table remains usable without color, hover or a wide viewport.

Build indexes once, sort calls deterministically, then join by key. The sort costs O(n log n) and the projection uses O(n) additional memory for n loaded executions. Both input snapshots count toward section 4 limits. Do not fetch the whole environment to populate a selector. Page through eligible authorized candidates and fully open a candidate before final validation. Do not silently switch either side after refresh.

## 6. API and state transitions

Publish versioned same-origin routes under `/api/v1` with an OpenAPI contract and generated client types. Use JSON request bodies for sensitive queries. Only the application calls Dataverse, exclusively with authorized GET operations. Resolve opaque target references and all service origins server-side. Requests that read an existing snapshot include `scopeHandle`, `handle` and `revision`. Never accept caller-supplied arbitrary data sets, URLs or native queries.

| Route | Additional input | Successful response |
| --- | --- | --- |
| `GET /environments` | Studio owner session | Saved targets, private card metadata, last-used account hints, classifications and revisions. No discovery data from other owners. |
| `POST /environment-flows/{id}/open` | Verified single-use receipt, workspace generation and any required risk confirmation | A new scope handle, workspace generation, authorized account and target summary, effective capabilities and capture status. |
| `POST /traces/search` | Scope handle, lookup or structured window, approved filters | Search handle and revision, grouped hits, counts, coverage and cursors. |
| `POST /traces/open` | Scope handle, correlation ID or row ID, optional selected row | Investigation handle and revision, normalized metadata, selection, links, metrics, warnings and cursors. |
| `POST /traces/continue` | Opaque cursor and task kind, phrase if needed | New revision, current rows and relationship changes or next scan results. |
| `POST /traces/refresh` | Selected row ID if any | A separately assembled replacement with new revision and as-of time. |
| `POST /traces/detail` | Visible row ID and allowed section | One masked field or current step metadata, availability and clipping state. |
| `POST /traces/report` | Approved dimension and measure | Groups, values, exclusions, denominator and opaque contributor references for the active revision. |
| `POST /traces/export` | Preview or download, preview token for download | Policy-approved preview and short-lived token, or freshly validated JSON attachment. |
| `POST /traces/compare` | Scope handle and two distinct investigation handle/revision pairs named baseline and comparison. | Immutable comparison rows, independent coverage and timing, match basis and per-side references. Incompatible operations return a validation result without any foreign row data. |
| `POST /saved-views/list` | Current scope handle and generation. | Active private view definitions with revision, default and favorite flags. No records or contributor handles. |
| `POST /saved-views` | Scope, display name, schema version, validated filter set, sort and flags. For updates supply opaque ID and expected revision. | Store an authorized structured definition and return the current revision. Enforce one default transactionally. |
| `DELETE /saved-views/{id}` | Owned ID, active scope and expected revision. | Remove the view and any default pointer atomically. Do not silently assign another default. |

### Environment workflow API

The server derives ownership from the session. Mutations require anti-forgery validation, version checks and an opaque client request ID for retry detection. Only the pre-sign-in consent handoff can start without an owner session. It cannot touch saved data. All these routes change Studio state only. The browser receives no Microsoft tokens, arbitrary endpoints or authorization cache keys.

| Route | Contract |
| --- | --- |
| `POST /workspaces` | Create a new workspace on tab startup. Return an opaque ID with an empty scope and generation zero. Do not select a tenant from a shared cookie. |
| `POST /environment-flows` | Accept `workspaceId`, `expectedGeneration` and intent `add`, `open`, `switch-account` or `reconnect`. Add takes a customer tenant GUID. Other actions take an owned `savedEnvironmentId`. Return a flow ID, expiry and next step. |
| `POST /consent/start` | Begin an independent admin handoff for the fixed application and directory. Support Studio sign-in approval using a transient browser session with anti-forgery validation and rate limits. A callback cannot open an environment. |
| `GET /environment-flows/{id}/candidates` | Require the verified connector principal. Return eligible labels, validated URL, tenant, classification and short-lived candidate handles for this flow only. A pinned flow may return only its original target. |
| `POST /environment-flows/{id}/verify` | Accept the chosen candidate handle or pinned saved target. Run checks automatically. On success return the safe review fields, confirmation requirement and expiring Open receipt. Exclude trace data. |
| `POST /environment-flows/{id}/open` | Consume the receipt under a generation and policy check. Commit the single saved entry and per-tab scope as defined in section 2. Return the new generation and the authoritative shell model. |
| `DELETE /environment-flows/{id}` | Cancel a pending flow, destroy temporary credentials and release any pending confirmation. A late callback cannot reopen a cancelled flow. |
| `POST /workspaces/{id}/disconnect` | Compare expected generation, cancel pending work and increment to an empty generation. Keep the saved entry. |
| `POST /targets/resolve` | Resolve a link against this owner's saved environments. Return the exact matching entry or one generic setup response for all unmatched, unknown and retired targets. Always reverify on open. |
| `POST /removal-previews` | Accept an owned saved environment or a resource tenant the owner uses. Return only that owner's affected entries and workspace counts, with a one-use impact receipt bound to the set and revisions. |
| `DELETE /environments/{id}` | Require explicit confirmation, impact receipt and entry revision in request headers. Recheck the impact and invalidate affected sessions and flows. Forget only this owner's saved target. |
| `POST /customers/forget` | Require the tenant-scoped impact receipt and explicit confirmation. Remove the owner's affected targets and hints, end corresponding work and evict affected credentials. |
| `PATCH /environments/{id}/preferences` | Accept private alias, favorite flag and expected revision only. Reject a target, principal or access change. |
| `POST /environments/{id}/test` | Validate the owned target and account choice. Reuse an authorized scope or verify a separate intent without opening it. Return per-check state and observation time. |
| `POST /environments/{id}/account-actions` | Require an owner-bound account hint reference, intent to sign out or forget, affected-context confirmation and revision. Invalidate dependent bindings. |
| `GET /environments/activity` | Return recent allowed action summaries for this owner within the approved retention budget. Omit diagnostic content and other owners. |
| `POST /environments/{id}/template` | Optional. Require owner and configuration-sharing policy. Return an allowlisted document after explicit review of the tenant and origin fields. |

The server must use distinct typed request and response contracts for template metadata and trace summaries. Applying a view uses `POST /traces/search` with freshly validated criteria. A view ID grants no read, compare or export rights. Apply the same anti-forgery, scope, optimistic concurrency and retry checks to preference writes as to environment changes. An inaccessible preference ID yields a generic unavailable result.

### Environment configuration format

The v4 format contains only the following fields. This example has a fictional organization and directory. Reuse a template to prepare a target for verification, never to restore a session.

```json
{
  "kind": "dataverse-studio-environment",
  "schemaVersion": 4,
  "name": "Example test",
  "environmentUrl": "https://example.crm.dynamics.com",
  "tenantId": "9be957c1-867b-4154-b7df-b764c18a4311"
}
```

Read a bounded file locally. The demo accepts a legacy v3 tenant slug only when it matches the exact catalog host. Always emit v4 with the catalog tenant GUID. For hosted imports accept only the approved schema with a tenant GUID, normalized nonempty labels, a valid tenant hint and an allowed HTTPS origin without user information, path, query, port overrides or fragment. Reject malformed inputs. Never copy unspecified fields into state. Generate the output afresh rather than serializing a saved environment or account. The prototype resolves only sample catalog pairs and can save a reviewed card without sign-in. For live use, require fresh discovery and successful Open before saving a new target. The server accepts the tenant GUID as routing input. A supplied origin can only narrow the verified list. Never call an imported endpoint.

### Private views and investigation references

```text
PreferenceOwner = (studioOwner, savedEnvironmentId, Scope,
                   connectedTenantPrincipal, dataverseUser)
SavedView       = (PreferenceOwner, viewId, schemaVersion, name,
                   acceptedCriteria, sort, favorite, isDefault, revision)
Selection       = (Owner, handle, revision, investigationKey, executionKey)
```

`PreferenceOwner` survives a verified reconnection to the same account. `Owner` from section 3 changes when the tab generation changes. Resolve the former from the latter on the server. Never trust a caller-supplied user, environment label or email. A local import in the prototype has its own dataset namespace. It cannot supply a live preference owner.

- Accept a trimmed, case-insensitively unique name of 1–80 characters and up to 30 definitions per namespace. Enforce a unique filtered index for the optional default. Moving the default and clearing the previous flag form one transaction. Fail conflicting edits with 409 and offer reload. Purge on Forget account, environment, customer or owner under the deletion policy.
- Preserve the selected lookup mode, relative duration or exact zoned custom bounds, outcome, sync/async mode, message, table, source, version, coverage, range of depths, duration threshold, permitted type and step criteria and ordering. Normalize types explicitly. A relative interval advances against the new clock, while fixed bounds retain their instants. Never serialize the UI object, subset IDs, report contributors, disabled fields, rows, owner credentials or cursors. Reject an unknown schema until migration is available.
- Local v4 can persist a nonempty query only with explicit consent. In the hosted service, exclude free text, phrases, sensitive identifiers and raw trace values. Explain unsupported criteria before saving. If omitted criteria would broaden a search, offer an explicit choice to save the remaining fields or cancel. Validate the retained definition against current grants at apply time. If a criterion is unavailable, show the problem and wait for the user to revise the view. Do not substitute an unrestricted predicate.
- Explicit links, saved investigation selections and user actions take precedence over the default. Restore a valid default on an ordinary environment open. Otherwise start with 15 minutes. An auto-applied view must never authorize a previously hidden field or change accounts. Clear stale selection, page and report subset before executing a view.
- Reopen a scoped investigation reference by exact execution key on a fresh authorized result. Do not silently redirect an unavailable anchor. Preserve hosted bookmarks only within the permitted session. Local notes in the offline reference must be partitioned with their owning environment, account or dataset. Enforce ownership for lookup, mutation, deletion, badge counts and command search.

**Transitions.** The client renders the server's next action. It cannot pass an account claim as proof of identity.

```text
Begin → sign in if needed → discover → select or match → verify → ready → Open
             ↓                                             ↓
       consent required                              blocked or expired
             ↓                                             ↓
     approved → new challenge                      retry, change account or cancel
```

Return a generic 404 for foreign identifiers, 409 for stale generations or changed removal impact and 410 for expired flows. An expired verification can restart without losing a still-valid workspace. Accept a repeated commit only as an idempotent lookup of the same completed request for the same owner, tab and current generation. Never commit twice or revive a superseded scope. If a response is lost, reconcile with the server before showing the new account. Prevent a delayed Open after Forget by invalidating matching pending flows, including add flows for the same target.

**Two-tab example.** Alex opens Fabrikam in tabs A and B. Tab B switches to Riley and commits generation 4 while its last generation 3 read is in flight. Reject that response on arrival. Tab B renders Riley. Tab A continues with Alex, its own generation and token partition. The private list contains one Fabrikam card. Its latest hint may be Riley, but the active card in A still shows Alex.

Use separate middleware routes outside `/api/v1` for Entra responses. Require protocol correlation, issuer and nonce checks for sign-in, one-use state for consent handoff, and zero callback query logging. Forbid production return URLs that point to staging or development. Never accept a client-chosen authority, client ID, scope, role, claims payload or redirect URI. Redirect to a clean local page on completion. Use `Cache-Control: no-store` and `Referrer-Policy: no-referrer` on identity and investigation surfaces.

| Outcome code | Next action |
| --- | --- |
| `interaction_required` or `consent_required` | Reauthenticate that account or show the approval guide. The current Studio session remains usable when only the connector is challenged. |
| `consent_declined` or `policy_blocked` | Stop this flow. Explain how the appropriate administrator can review access. |
| `identity_mismatch` or `target_mismatch` | Reject the new binding. No trace request. Offer Switch account for an identity change or rediscovery for a target mismatch. |
| `no_environments` | The targeted lookup succeeded with no eligible results. Show account, directory and troubleshooting options. |
| `trace_read_denied` | Identity and organization checks passed but the metadata probe was refused. Refer the user to the customer Dataverse administrator. |

### Example opening request and response

```json
{
  "scopeHandle": "scope-example",
  "correlationId": "5c17be32-ec17-4747-93c2-5b98feac1384",
  "selectedRowId": "6b8921e3-39a1-4f91-a813-999c7123ffd4"
}
```

Response extract after exception checks in the synthetic precision profile. For brevity this excerpt shows only the selected node. The actual response includes every loaded node, the complete request groups and cursor state.

```json
{
  "schemaVersion": 1,
  "handle": "investigation-example",
  "revision": 3,
  "asOfUtc": "2026-05-12T09:43:00Z",
  "correlationId": "5c17be32-ec17-4747-93c2-5b98feac1384",
  "coverage": {
    "fetch": "exhausted", "loaded": 4, "checked": 4,
    "currentSetting": "all", "historicalCompleteness": "unknown"
  },
  "selectedRowId": "6b8921e3-39a1-4f91-a813-999c7123ffd4",
  "metrics": {
    "knownRequests": 3, "maxDepth": 3, "exceptionRows": 3,
    "syncWindowMs": 270, "syncUnionMs": 262, "timedSync": 4
  },
  "nodes": [{
    "id": "6b8921e3-39a1-4f91-a813-999c7123ffd4",
    "requestId": "102ba508-7277-4955-9708-8227dab8bfd3",
    "type": "ResolveRate", "message": "RetrieveMultiple",
    "table": "productpricelevel", "depth": 3, "mode": "sync",
    "startUtc": "2026-05-12T09:42:00.090Z", "durationMs": 60,
    "exception": "recorded", "traceText": "notRequested",
    "caller": {
      "kind": "inferred", "provisional": false, "policyVersion": 1,
      "parentId": "64a198ea-39a1-4f91-a813-999c7123ffd3",
      "candidateIds": ["64a198ea-39a1-4f91-a813-999c7123ffd3"],
      "uncertainIds": [],
      "reasons": ["SYNC", "ADJACENT_DEPTH", "STRICT_CONTAINMENT"]
    }
  }]
}
```

### Snapshot ownership and race handling

- **Open.** Verify the selected row and issue a fresh handle. With no supplied row, prefer the deepest checked exception on the initial result, breaking ties in domain order. Otherwise choose the earliest positioned row, then earliest creation and stable ID. Never steal focus as classification progresses.
- **Continue.** Serialize changes per handle. Compare expected revision, generation, cursor purpose and owner. Commit an immutable next revision and recompute affected groups and links. Make a repeat of the last successful cursor idempotent for its owner while that revision is current. Reject superseded work with 409. The client discards out-of-order results.
- **Refresh.** Stage a new read separately. Keep the prior authorized version labeled stale during a transient failure. Never union generations. On a successful replacement, retain the selected row by ID, or show it as unavailable if the fresh read confirms removal. If visibility is still undetermined, offer a scoped row check. Do not silently replace it.
- **Watch.** Only while the page and correlation are active, start another refresh after 15 seconds without overlapping previous work. End after five minutes. Pause for throttling, stop on switch or sign-out and enforce the same read budgets as manual refresh.
- **Permission change.** On detected grant loss, clear the affected snapshots, pending output, client memory and detail text. Revalidate source access before disclosing cached evidence to a new operation. Treat role changes between reads as a real risk. Already delivered content cannot be remotely recalled.
- **Compare.** Stamp both inputs and the resulting view with the generation, policy version and pair of revisions. Clear cached pairs on switch, grant loss, refresh, source replacement or expiry. A late response from either side cannot replace a new pair. Revalidate selection and both original revisions before drilling into a side.

### Failure contract

Return sanitized Problem Details with `status`, `code`, user-safe `title`, independent `supportId` and optional `retryAfterSeconds`. Never pass through upstream bodies. A successful read with zero visible rows returns 200 with empty data. A later transient failure can return 200 with explicit interrupted coverage, a usable revision and a continuation. Never downgrade an authorization failure to partial success.

| Status | Client response |
| --- | --- |
| 400 | Point to the invalid ID, date or filter. Do not retry unchanged input. |
| 401, 403 | Reauthenticate or explain denied capability. Purge affected protected state. |
| 404 | Show an inaccessible or unavailable row with no existence disclosure. Handle optional registration absence locally. |
| 409, 410 | Superseded revision or expired handle. Refresh or reopen the query under a verified scope. |
| 429 | Display the server's cooldown and allow cancellation. Honor the wait across tabs via server policy. |
| 502, 503, 504 | Dependency failure or exhausted budget. Give a safe support identifier and bounded retry action. |

## 7. Client behavior and reporting

Implement the [v4 UI baseline](../Dataverse-Studio-v4.html) with one shell store. Derive the sidebar, header, active environment card, action permissions and investigation heading from one verified workspace snapshot. Use a separate pending flow state for dialogs. Render neither the candidate nor the saved hint as the active account. The Open response replaces the shell and clears protected view state in a single client update.

Key the investigation reducer by workspace ID, saved environment ID, generation, active handle, revision and selected execution ID. Store view mode, expanded groups, highlights, zoom, focus, list position and inspector tab separately. On scope or selection changes cancel outstanding requests and compare response keys before rendering data. Reject mismatched responses even if the trace IDs coincide.

### Visual and interaction contract

Use the prototype's compact system type, dark navigation rail, neutral panels, restrained teal selection cues, light and dark themes, and monospace identifiers. Start desktop layout with a 218 px rail, a sticky header sized to its two-line account details, a 296 px group list and a flexible investigation pane. Treat these as reference dimensions. Allow text zoom and localization to change sizing. Reserve red for observed exceptions or errors, provide text for risk and state, and ensure focus is visible in both themes.

| Component | Behavior and state source |
| --- | --- |
| Studio shell | Observability includes Overview, Trace Explorer, Analytics and Compare. Workspace includes Investigations, Saved views and Environments. Keep Settings reachable. The reference adds Scenario library for offline learning. Quick find searches only authorized routes and results. Purge suggestions on scope change. |
| Environment and Account | Render two adjacent controls from a single active binding. Show PROD or Unknown in text on risk targets. Provide account and guest status, tenant ID and verified host. Cards distinguish current and last-used identities, alias and favorite. Searching does not initiate reads. Activity log and Test are separate from opening a target. |
| Add and account dialogs | Provide empty-state Add environment, selector and card entry points. Show the target customer before Microsoft sign-in. Render approval, interaction required, empty discovery, automatic verification, ready, denied and expired states. Support Cancel, Choose another account, Reconnect, Open environment and explicit production or unknown confirmation. Restore focus to the invoking control on cancel. |
| Summary strip | Use four search-revision metrics in the preview order. Count distinct real correlations, matched row IDs, distinct known correlations with checked exceptions, and p95 of valid matched execution durations. Show uncorrelated and unchecked coverage separately. Suppress classified counts without permission. Label mixed modes and insufficient samples. Draw sparklines only with meaningful scoped data. |
| Secondary views | Overview and Analytics project permitted reports. Investigations stores in-memory references tied to the active scope and reauthorizes on reopen. Settings changes theme and row density. The demo's access toggles, privileged examples and local persistence cannot override server policy. |

### Trace Explorer

| Surface | Rendering and interaction |
| --- | --- |
| Search and correlation list | One search field with explicit GUID type, time, outcome and Filters with a Saved views action above the split view. Use the 15-minute live default. Display match counts, capture and coverage. Opening a result issues a fresh correlation read. Back restores selection and scroll only while the same scope remains authorized. |
| Waterfall | Place bars against a shared mode axis using start offset and end. A zero-width marker gets an accessible numeric label. Provide zoom, independent async scale, unplaced rows and explicit original time units. Never use bar width to calculate duration. |
| Operation tree | Group by observed request ID and actual depth. Show missing levels, unsupported parents and alternatives. Use dotted and explicitly labeled inferred edges. Keyboard navigation expands the selected branch. Grouping by depth preserves the selected execution. |
| Inspector | **Inspect** expands the path, selects the recorded exception, opens Exception, scrolls the inspector into view below the sticky header and moves keyboard focus to it. Render Trace messages, Exception, Events, Context and Evidence when applicable. Fetch authorized details on demand. Show timing and optional current registration in Context. Escape output, support local find and restrict next or previous to checked exceptions. |
| Executions | Provide every row with sortable fields, relationship text and keyboard selection. For large sets combine virtualization with a paged alternative accessible to screen readers. Avoid color-only status and focus loss. |
| Reports | Group by the requested allowed dimension on the referenced search matches or investigation revision. Return exclusion counts and known denominators. Keep contributor keys in server state. A drill-down validates the same handle and revision. |
| Compare | The header action starts with the selected investigation. Provide an explicit baseline, eligible selector, aligned times, signed differences, version changes, missing rows and a nonvisual equivalent. A comparison cannot overwrite the original search's metrics. |
| Saved views | Provide accessible save, apply, favorite, default and delete actions in the active namespace. Show any scope-limited or unsupported criterion. Reapply against fresh authorized data. |
| Scenario library | Offline-only guide catalog backed by synthetic identifiers. Search guide text and filter by sample environment. Require the standard access workflow on crossing environments. Isolate native imports and never enumerate them as guides. |

Show the synchronous window with interval coverage and mode. Never describe it as user latency. Show partial warnings in the header, report, link explanation and export. At 19 valid samples hide p95. At 20 values from 1 to 20 ms show p95 of 19 ms and median 10.5 ms. Never aggregate rows added by investigation expansion into the original search population.

**Responsive behavior.** Test 1366 × 768 and 1440 × 950 desktop layouts against the preview. At tablet widths collapse the rail and reflow search controls. At 390 × 844 and 320 CSS pixels, keep the target and account discoverable, stack the summary cards and let users move from list to detail and back without losing focus or position. Contain horizontal scrolling inside the timeline and provide an equivalent table. Use an accessible dialog focus loop, Escape to cancel and a live region for verification, scope changes and failures. Validate 200% zoom, keyboard-only navigation, reduced motion and both themes.

**Reference cases.** Use the enhanced Update account sample and its `ValidateAddress` exception at depth 3. Compare the healthy 388 ms run (2.4.0) with the failing 920 ms run (2.4.1). With the healthy run as baseline the observed span increases by 532 ms. Keep the +614 ms address event relative to the selected execution. Use the [trace fixtures](../examples/trace-cases.json) for native timing and grouping, and the [tenant fixtures](../examples/tenant-cases.json) for colliding IDs. These examples cannot qualify the live connector.

## 8. Security, sharing and operations

### Data boundaries

| Risk | Control and verification |
| --- | --- |
| Cross-customer access | Bind tenant and principal to every delegated call. Reject unsupported origins and redirects. Test identical GUIDs and display names, foreign target handles, cache partition mix-ups and callbacks returning to an unrelated session. |
| Sensitive content in browser or logs | No persistent browser storage, service worker caching or third-party replay on diagnostic routes. Send `Cache-Control: no-store` and `Referrer-Policy: no-referrer`. Suppress parameters, bodies, request IDs and upstream exceptions in automated instrumentation. |
| Untrusted trace content | Render text nodes only. Remove control characters except line breaks and tabs. Apply an approved masking policy for credentials and personal data before release. Masking is imperfect. Disable text processing where prohibited. |
| Data leakage through counts | Require Detail for every phrase-derived result and count. Classify can expose only permitted exception presence. Recompute reports when grants change. |
| Shared links and attachments | Treat URLs as sensitive. Verify recipient access independently. Preview an allowlisted export and refuse a changed scope, grant, membership or revision before download. |
| Shared computer, stale saved view or switched account | Partition titles, notes, views, default choice and recently opened records. Never replay another principal's saved values through Back or Quick find. Trigger reauthorization before revealing active evidence. |
| Imported configuration | Treat the file as untrusted metadata. Keep tenant and host visible for review. Require discovery and verification. Exclude identities, privileges, telemetry and secrets from the format. |
| Writes or expansion of permissions | Strict adapter operation allowlist, dedicated read-only module registration and integration test asserting all upstream requests are approved GETs. |

**Deep link.** Use `/#/target/{targetRef}/traces/{correlationId}/row/{rowId}` or `/#/target/{targetRef}/row/{rowId}` for a singleton. The random, non-secret reference maps to one immutable cloud, resource tenant, verified organization and target version. Never recycle it. Resolve only against the recipient's own matching environment. A missing match, retired reference or unknown target gives the same generic setup option with no target details. Never fall back to a matching name or the active tab. Confirm the target and account and repeat the authorized Open flow before reading. The reference carries no permissions. Exclude private entry IDs and account hints, session handles, phrases and text. Browser history can retain the identifiers.

**Export.** Create document-local aliases for execution, type and request. Allow schema version, export time, relative intervals, duration, mode, depth, checked exception state, alias-based links, reason codes and coverage warnings. Exclude raw IDs, execution timestamps, class or table names, organization, URL, accounts, text and search criteria. Bind a one-use preview token to the owning scope, revision and selected alias map for two minutes. At download reauthorize and verify each contributing row is still visible using bounded batched ID reads. Abort on changed evidence, incomplete revalidation or policy loss. Send a JSON attachment only after all checks succeed.

**Operations.** Keep a separate restricted audit stream with pseudonymous owner, connected principal, customer and target keys, action, grant outcome, time, count bucket and export decision. Use low-cardinality performance events for latency, retries, partial queries, evictions and ambiguous links. Keep raw external IDs and trace text out of both. Approve audit retention before pilot. Alert on abnormal read failures, access denials or sustained throttling. Disable watch first during a load incident.

**Public operations.** Log safe event codes for sign-in, consent handoffs, policy denial, target verification, offboarding and revocation. Omit callback payloads, tenant names, emails, token claims, account hints, endpoints, trace IDs and raw exception content. Restrict operator access and segregate any customer-facing audit view by verified tenant. Publish a data flow covering browser, hosted service, Microsoft identity, discovery, Dataverse, metadata backups, retention periods, region and support access. Prove deletion against the chosen backup policy. Verify the two registrations and the consent, access withdrawal and incident response guides with a customer administrator.

## 9. Delivery, validation and future integrations

### Implementation sequence

| Increment | Depends on | Demonstrable outcome |
| --- | --- | --- |
| 001. Correlated investigation | Tenant-scoped synthetic rows and a test-only reader | Open the pricing example, inspect the evidence, navigate caller alternatives and handle late pages deterministically. |
| 002. [Environments and cross-tenant access](../specs/002-connection-profiles/spec.md) | Two independent test tenants, publisher registrations, saved environment storage and trusted discovery | Deliver member and guest onboarding, automatic verification, switching and revocation. Integrate 001 before the first live pilot. |
| 003. [Investigation workspace](../specs/003-investigation-workspace/spec.md) | Scoped search, UI state and independent investigation revisions | Deliver private views, optional event context, exact bookmarks and matched comparison. Verify sample-only routes and local data boundaries separately. |
| 004. Live search, paging, reporting and handoff | Production reader, revision and detail policies | Resolve IDs, discover recent hits, classify exceptions and resume paging. Integrate 001–003 with bounded reports, recipient checks and sanitized export controls. |
| 005. Public release readiness | Prior increments | Validate accessibility, performance, support diagnostics, retention controls, rollback and conditional feature settings. |

Start 001 and 002 together against the same verified-scope contract. The fixture host is a development aid. Neither a fixture-only nor a single-tenant build is releasable. Implement each increment from a short feature specification. Record consequential choices and acceptance changes before writing its plan and tasks. For bug fixes add a reproducing scenario to the relevant feature. Avoid parallel copies of the same requirement.

For the v4 reference, integrate P0 workspace and account controls first, P1 investigations and comparison next, then P2 guided learning, configuration and activity history. Confirm frontend contracts with fixtures before wiring hosted access. No permission or cross-tenant gate can be deferred from the first live pilot.

### Requirement and test coverage

| Requirements | Design responsibility | Verification |
| --- | --- | --- |
| P01, P02, P03, P24 | Host, environment registry and environment lifecycle | AT06, AT12, issuer and account mismatch, optional capability denial, denied module registration. |
| P25, P26, P27 | Saved environment uniqueness, intent-bound challenge, automatic verification and atomic Open | AT13, AT14, AT16, duplicate adds, concurrent account switches, cross-owner lookup and callback replay. |
| P28, P29, P30 | Per-tab scope, trusted production confirmation, cleanup and personal links | AT15, AT17, AT18, expired confirmation, simultaneous opens, remote grant loss and logout across tabs. |
| P31, P32, P33 | Multitenant schemes, issuer validation, separate admin and user flows | AT19, AT20, AT21, wrong issuer or audience, replay, denied consent and account substitution. |
| P34, P35, P36 | Discovery, organization probe, scoped handles and customer links | AT22, AT23, AT24, unsupported origins, blocked guest, same-name collision and foreign cursor rejection. |
| P37, P38, Q07 | Invalidation, public disclosures, customer control and qualification | AT25, AT26, two independently managed test tenants, consent withdrawal, offboarding and privacy review. |
| P39, P40, P41 | Shell, cards, investigation state, accessible inspector and responsive layouts | AT27, AT28, reference comparisons in both themes, keyboard focus after Inspect, synchronized target indicators and stale reply rejection. |
| P42, P43, P44, P45 | Account context, card metadata, isolated diagnostics, history and configuration | AT29, AT30, AT31, duplicate aliases, metadata-only account and mismatched templates. |
| P46, P47, P51, Q08 | Row predicate intersection, versioned view definitions and exact bookmarks | AT32, AT33, AT34 and AT38. Exercise a second identity, reload, revoked permissions, stale comparison and report subsets. |
| P48, P49, P50, Q09 | Event provenance, root matching, repeated instances, mode separation and delta math | AT35, AT36, AT37, missing evidence, timing ties and a zero baseline. |
| P52, Q09 | Sample library, retention boundaries and production composition | AT39 and AT40, case navigation, local imports and test-only reader exclusion. |
| P04, P05, P06, P07 | Typed discovery and bounded scan | AT01, AT06, AT07, invalid and zero IDs, DST ambiguity, empty match continuation, exact lookup beyond search window. |
| P08, P09, P10 | Scoped expansion, normalized key map and view reducer | AT01, AT02, AT05, AT06, AT11, pinned anchor beyond page cap and replayed cursor. |
| P11, P12, P13 | Domain relationship and interval policies | AT01, AT02, AT03, AT04, AT05, equal boundaries, zero duration, coarse precision and overlap budget. |
| P14, P15 | Inspector and optional enrichment | AT04, AT07, AT11, AT12, late detail response and removed step. |
| P16, P17, P18 | Revision store, dispatcher and watcher | AT02, AT08, AT12, virtual-clock tests for hidden tab, five-minute stop and retry deadlines. |
| P19 | Bounded report projection | AT10, median, repeated type, per-mode maximum, distinct correlated and uncorrelated exceptions. |
| P20, P21, P22, P23 | Sharing, capability filters, audit and safe output | AT07, AT09, AT11, expired preview token, strict field allowlist, sentinel strings in logs and no upstream writes. |
| Q01, Q02, Q04 | Pilot usability and deterministic correctness | Ten timed investigations, AT01 through AT40 in the applicable environments, randomized page order, keyboard and screen-reader checks. |
| Q03, Q05, Q06 | Load, isolation and resilience suites | Warm load profile, failure count, zero leakage, interruption, cancellation, stale sessions and revoked grants. |

### Release gates and rollback

1. **CI.** Build the server and client, validate API compatibility, run unit and invariant tests over real fixture JSON, then replay sanitized upstream pages with errors and timing variations. Browser tests verify keyboard focus, zero and partial states and safe text rendering. Fail if a forbidden projection, write verb or test reader enters production composition. Include a fake identity provider and discovery adapter in the test host. Cover tenant/issuer/audience mismatch, stale nonces, credential partition selection, cross-owner references and denied callback replay. Run the UI walkthroughs with controlled data, compare the reference layouts and verify the exception is readable without a second manual scroll. Test view round trips, disallowed comparison pairs, event suppression, rejected identity substitution, two concurrent adds of one organization and tab-local account switches. Do not ship fixture routes, sample accounts, raw import or demo export code.
2. **Two independent test tenants.** Test fresh onboarding with no publisher tenant configuration. Run a member in each tenant and a guest from A in B. Exercise user consent in A, admin-required consent in B, refusal, approval, a blocked guest, step-up authentication, denied trace reads, a directory-specific grant withdrawal and recovery. Verify separate discovery and organization tokens. Record sanitized results against AT19 through AT26, separating live checks from simulated collisions and races. Under authorized nonproduction access, record the original trace setting. An administrator can temporarily enable controlled capture. Trigger nested, repeated, failing and async paths with independent reference times. Compare source values, visibility under two roles, ID continuity and timestamp bounds. Restore and verify the prior setting in cleanup. Retain sanitized observations only.
3. **Capacity.** Measure at least 100 warm interactions per tested path with 10 concurrent investigators. Track p95 from action to usable display. Test 100-row discovery, 250-row waterfall, 1,000-row local highlights and a 5,000-row dense overlap. Record separately cold sign-in, scanned bytes, throttling, errors and timeouts. Compare with Q03.
4. **Release.** Deploy one versioned package to a restricted staging slot on an approved HTTPS host such as Azure App Service. Separate app registrations, secrets and environment registries by deployment stage. Require Q07 and verified publisher, privacy, support and deletion evidence before admitting the public. Start with one instance. To scale out, coordinate protected token caches, session keys, handle revisions, throttling and revocation across replicas or require new sessions on failover.
5. **Rollback.** Block a single affected customer or suspend the connector globally on isolation risk. Never switch silently to another tenant. Disable inference on precision drift, free-text handling on disclosure risk and watch on overload. Revert the package, invalidate incompatible sessions and check read access with a restricted test account. No Dataverse schema rollback is required.

### Optional telemetry path

The future Azure Monitor adapter requires a separately authorized resource and a tested environment discriminator. The [Power Platform telemetry export](https://learn.microsoft.com/en-us/power-platform/admin/set-up-export-application-insights) requires a Managed Environment and documents a 24-hour delivery SLA. Native investigations must remain available independently.

Validate [plug-in dependency telemetry](https://learn.microsoft.com/en-us/power-platform/admin/telemetry-events-dataverse) against a controlled request. Where populated, confirm that [the correlation dimension](https://learn.microsoft.com/en-us/dynamics365/guidance/resources/cs-dataverse-appinsights#most-failed-plugins-query) agrees with the native correlation. Associate a matched group with the telemetry operation. Use recorded parent and span IDs only inside their verified telemetry graph. Do not equate a telemetry operation ID, job ID and trace request ID. Keep external rows out of native counts.

For controlled plug-ins, an optional [ILogger integration](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/application-insights-ilogger) can add versioned invocation and parent identifiers when a tested propagation mechanism exists. Reject duplicate endpoints, cycles, self-links and unverifiable cross-environment references. Never bridge correlations from timing alone.

## Audit Explorer

This module follows the approved desktop-first host decision. Existing web Trace Explorer remains supported. Administration uses Studio.Web. The investigation workspace uses the desktop React bridge, with a host-owned scope, independently authorized trace reads and protected settings. All processing must respect the active environment and route.

[Feature and dependency register](../specs/Audit-Explorer.md) · [Qualification gates](Audit-Verification.md)

The following contracts describe the target design. Implementation and qualification status are tracked separately in the feature register.

### Connection and data flow

**Module boundaries.** `Studio.Dataverse` handles authorized requests, transport and typed parsing. The shared `Studio.Audit` library handles evidence, privacy decisions, reconstruction and report projections. The .NET desktop host or managed API runs those rules. The shared React interface receives display-safe models. Keep platform-specific code to identity, native dialogs, activation and the application bridge.

**Scope.** Bind operations to verified tenant, organization, human operator where applicable, Dataverse caller, method, session generation, tool, policy revision and processing route. Treat host-issued investigation, cursor and item handles as temporary. Recheck before dispatch and before delivering results. Switching any bound subject invalidates prior handles.

**Desktop operations.** Introduce explicit operations for start, next batch, pause, resume, cancel, inspect, compare, reveal, mask, pin and export. Extend `desktop/ui/host.ts`, `desktop/Studio.Desktop/DesktopSession.cs`, `desktop/WebViewBridge.cs` and Electron `main.cjs`, `preload.cjs` and `policy.cjs` together. Validate allowed fields, sender, size, ownership, state and cancellation. Never accept a raw query, token, arbitrary URL, file destination or authority override from the renderer.

**Search request.** Include a verified scope handle, validated target, fixed UTC interval, permitted filters and budget. Parse pasted URLs locally and accept only a matching verified environment, supported table and ID. Resolve metadata and record access with the active connection. Leave other environments disconnected. Prevent direct launches and imported links from bypassing review.

**Search response.** Return a search ID, generation, sanitized event summaries, match count, checked, unavailable and pending counts, dates covered, continuation availability and explicit limitations. Keep paging URLs or cookies inside the authorized reader. A completed scan can still have gaps. Never return a hidden-value match count.

**Supported sources.** Page the audit table for event summaries and call the bound `RetrieveAuditDetails` function for each inspected event. The Web API history collection functions can omit the audit row, so history and field search use this same per-ID path to preserve evidence attribution. Never join by position. Fetch the current record separately with the permitted projection. Handle non-field detail types explicitly. Do not parse ChangeData or infer field changes from AttributeMask. [Microsoft audit retrieval](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/auditing/retrieve-audit-data) · [Audit table and transaction identifier](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/reference/entities/audit#transactionid)

**Permission outcomes.** Distinguish access to audit summaries, record history and detail, table metadata, current records and plug-in traces. Handle actual denials per operation. Studio policy can restrict an allowed read further. A 403 on one tool preserves unrelated permitted work. A caller or tenant mismatch invalidates the whole affected connection.

**Evidence objects.** Keep event ID, source organization, table, record, UTC timestamp, action, actor, calling user and optional transaction ID separate. For each field store its permitted typed observations, source event, side of change, confidence, completeness and access state. Preserve the distinction between an explicit clear, an omitted value and truncated text. Store references to evidence supporting each inference.

**Correlation.** A transaction is established by a nonempty recorded transaction ID within the same environment. A relationship needs a named source and observation time. A trace suggestion lists matching facts and uncertainties. Never equate an audit transaction ID with a trace correlation ID. Identical timestamps may support presentation order but cannot prove execution order.

### Repeatable investigations

The [investigation regression contract](../specs/032-audit-live-regressions/spec.md) applies to all desktop hosts.

- Preserve each unchanged UTC endpoint verbatim through the millisecond editor. Validate intervals in 100 ns ticks. Request the inclusive lower bound and exclusive upper bound and reject rows outside them.
- Classify action 102 before applying record operations. Keep the table setting in general timelines and reports. Exclude it from record-field scans and trace suggestions. Count actual record detail denials as gaps.
- Capture the comparison plan, event references and filter choices on explicit pin. Persist the plan without field values. Reauthorize on reopen, recompute over available pins and label the evidence scope. A missing legacy Changed only flag defaults to false. Reject stale evidence after a changed or denied read.
- Protect the desktop shell during entry, rechecks and exit. Restore it only after confirmation. Withheld record identifiers prevent a distinct count. Keep the event count and label the record count hidden.

### Temporary event disclosure

The [event reveal contract](../specs/033-audit-event-reveal/spec.md) extends the audit command with `revealAll`. Only the scope, search ID and selected event ID identify the target. The host determines eligible masked fields and obtains native consent under the effective policy. A fresh detail read and metadata check produce a temporary inspector projection. The protected cache remains the source for all other views. Cancel the request on a masking transition and discard any delayed response. The Electron bridge validates the event command before forwarding it to the same host implementation.

### Enterprise service and policy

**Human and application access.** Give the service a dedicated API audience. Validate issuer, tenant, audience, subject and delegated scope. Recheck operator grants independently of Dataverse roles. Use the verified target tenant for delegated guest reads. For assigned applications use the service-managed credential and authorized organization. Deny an unsupported local credential on a service-only route. [Microsoft claims validation](https://learn.microsoft.com/en-us/entra/identity-platform/claims-validation) · [Guest delegation](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/web-apps-apis/on-behalf-of-flow)

**Policy lifecycle.** Identify an enrolled environment by tenant and organization, independent of its display name or entry method. Bind an invitation to the intended organization and person. Verify an IT-managed configuration before use. A delegated manager can tighten rules immediately. Any reduction requires a System Administrator’s approval against the current version. Invalidate mismatched bulk edits and record the reason and actor without field values.

**Policy order.** Enforce the route first, then Dataverse permissions and available data, central classification and reveal ceilings, stronger user settings, temporary Privacy mode and purpose-specific restrictions. Apply the strongest applicable protection. A permitted screen reveal does not authorize searching hidden values, disclosure through a lookup label, persistence or export.

**Operations.** Keep enrollment, policy, case, invitation, archive and deletion duties behind separate permissions. A manager of an existing application receives no implicit audit-policy or case grant. Policy management needs schema identifiers and review history. Keep investigation content out of the administration portal.

### Storage, compatibility and recovery

**Storage proposal.** Use a separate protected local store owned by the desktop host. Partition settings and cases by local user, operator, target tenant, organization and applicable identity. Protect payloads and keys using the existing supported OS protection boundary. Fail safely when protection is unavailable. Do not put audit cases in the credential store, browser storage or renderer logs.

**Enterprise schema.** Add isolated records for enrolment, scoped grants, policy versions, proposals and approvals, cases, evidence references, annotations, snapshots, recipient grants, expiry and deletion. Include tenant and organization in every authorization lookup. Use a durable transactional store with version checks and a cleanup worker. Prove restore, concurrent access and capacity before choosing a production topology.

**Upgrade sequence.** First add optional schema and version negotiation. Test reads of old cards and new records by compatible versions. Deploy readers before writers. Enable the portal and policy checks before enrolling clients. Reject a managed client that cannot enforce the minimum policy version. Old standalone trace clients retain their existing behavior.

**Idempotency.** Use one operation ID scoped to the person, tenant, organization and action. A retry with the same authorized payload returns its existing outcome. Reject changed payloads and stale revisions. After a lost acknowledgment, read the result before retrying a save, grant, invitation, approval or deletion. Preserve deletion markers through backup recovery.

**Retention.** Default live references to until deleted, masked copies to seven days from capture and shared annotations to 30 days from creation. Never reset deadlines on access, edit or share. Display the impact of early deletion on local and shared copies. Recheck access and expiry while open, on resume and before sharing. Deny expired access before deferred cleanup. Reapply stricter masking without recreating omitted values.

**Rollback boundary.** Disable new writers, routes and collaboration independently. Preserve policies, revocations, key access needed for deletion, expiry and reconciliation. Never revert a service-only environment to direct reads. Restore only a compatible store after replaying deletions. A downloaded report remains outside Studio’s recall capability.
