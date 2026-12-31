# Run Dataverse Studio locally

The live application uses Microsoft Entra ID and the Dataverse Web API. It runs as one HTTPS web application on a
Windows development machine. The standalone v4 HTML file runs a separate simulation. Signing in to Studio never opens a
customer organization automatically.

## Start a configured checkout

Use .NET 10 SDK, Node.js 24 with npm and PowerShell 7. From the repository root run the following commands.

```powershell
dotnet dev-certs https --check --trust
npm --prefix src/Studio.Client ci
npm --prefix src/Studio.Client run build
dotnet run --project src/Studio.Web
```

Open [https://localhost:7243](https://localhost:7243). Keep the terminal running. Stop with Ctrl+C. A fresh checkout
needs the two application settings below. The server shows setup guidance when either is missing. If the HTTPS check
fails, review the local certificate first and use `dotnet dev-certs https --trust` to install a trusted development
certificate. Rebuild the client after UI changes.

Use the same application content root when restarting a configured development host. ASP.NET Core Data Protection
can isolate protected cards by host path. If Studio signs in but cannot load existing cards after switching to
a temporary publish folder, start from the original checkout with the command above. Preserve the cards and key
ring. Starting the server with a different working directory does not migrate that protected state.

## Investigate a trace

1. Select **Sign in with Microsoft** and use the work or school account that should own your saved environments.
2. Choose **Add environment**. Use your Studio tenant or enter the customer’s **Directory (tenant) ID** as a GUID.
   Select the member or invited guest account that has Dataverse access in that directory. Microsoft may require
   consent, MFA or administrator approval. Ask the customer's administrator through their existing process if blocked.
3. Select an organization from authenticated discovery. Choose **Verify access**. Studio checks organization, user and
   read access to Plug-in Trace Log. An empty table is a valid result.
4. Review the URL, tenant, account and organization before **Open now**. Treat an unverified environment type as
   production. A review expires after two minutes.
5. **Trace Explorer** reads the last 15 minutes of metadata. Choose a preset up to 30 days or an inclusive custom date range of up to 366 elapsed days, filter by plug-in and operation or
   enter an exact request or correlation ID. Opening an execution retrieves the available correlation independently of
   the search filters. Read across requests, plug-ins and depths. Check warnings for incomplete results. Depth alone
   cannot establish a parent.
6. Use **Switch account** to choose a different identity. **Reconnect** checks the prior identity. **Disconnect** closes
   the current tab's workspace. **Forget** removes the saved environment and closes matching workspaces for this owner.
   Signing out invalidates the Studio browser session across tabs. Microsoft browser sign-in and tenant grants are
   managed separately.

No data is generated for an empty table. Check the time range, permissions, tracing mode and retention with the
environment administrator. Studio performs read-only operations. It does not change the tracing setting or invoke a
plug-in to produce traffic.

### Read a trace or exception

Select an execution, then choose **Trace messages** or **Exception**. Both tabs require Detail access in the active
environment. The reader loads one masked field on demand. An empty or restricted field cannot confirm success.

- Choose **Expand** to switch between the two fields in a larger window. Use the close button or Escape to return.
  With a search in focus, Escape may clear the search first. Drag the bottom-right corner of the inline reader
  to make it taller.
- Use **Find in text** to highlight matches. Enter and Shift+Enter move between them. Choose **Show matching
  lines only** to hide surrounding text. A folded stack opens automatically when a match is inside it.
- Use **Jump to** to find warnings, exceptions, stacks or JSON. The arrows in the footer go to the beginning or
  end. Adjust text size and wrap long lines independently of the rest of Studio.
- **Formatted** highlights reported times, plug-in components, fields and exceptions. The summary links to
  details found in the text. Use the first stack frame as a starting point for investigation.
  **Plain text** shows the masked server response with its original line breaks. Use this view for source line
  numbers when formatting has expanded JSON. A truncation warning applies to both views.

## Provision a development machine

Skip this step on a configured workstation. The following script creates two directory applications in the selected
**publisher** tenant. Run it only with authorization to create those applications. It requires Azure CLI signed into
that directory, Windows certificate cmdlets and the ability to register apps. Read the active directory before running
it.

```powershell
az account show --query "{directory:tenantDefaultDomain,id:tenantId}" -o table
./scripts/Register-Development.ps1 -TenantId '<publisher tenant GUID>'
```

The script creates two **Accounts in any organizational directory** confidential web registrations, each with a separate
six-month RSA signing certificate in `Cert:\CurrentUser\My`. The private keys are non-exportable. Only public
certificates are uploaded. The script checks the signed-in tenant and existing registrations, refuses ambiguous or
mismatched settings and writes only the client IDs and certificate thumbprints to .NET user secrets. It grants no admin
consent. Repeating setup requires the original private keys. For a second machine use separately provisioned development
credentials.

| Registration                               | HTTPS callbacks under `https://localhost:7243` | Access                                                                                          |
|--------------------------------------------|------------------------------------------------|-------------------------------------------------------------------------------------------------|
| Dataverse Studio - Development - Owner     | `/signin-studio` and `/consent/studio`         | Organizational sign-in with `openid profile`. No Graph or Dataverse API permissions configured. |
| Dataverse Studio - Development - Connector | `/signin-connector` and `/consent/connector`   | Customer-tenant sign-in, `offline_access` and delegated Dynamics CRM `user_impersonation` only. |

The consent return addresses are reserved. This increment does not initiate admin consent, accept a consent receipt as
proof of access or change a tenant's policy. The server independently challenges and verifies each connection. For
manual provisioning configure `Studio:Owner:ClientId`, `Studio:Owner:Thumbprint`, `Studio:Connector:ClientId` and
`Studio:Connector:Thumbprint` with `dotnet user-secrets set` for `src/Studio.Web`. Use the fixed localhost callbacks and
disable implicit and public-client flows. Rotate each certificate before expiry by adding an overlapping public
credential, updating its thumbprint, restarting, checking sign-in and retiring the old key after validation. Reconcile
the registration to a single active credential before rerunning the script.

## Application access

Sign in to Studio with your organizational Microsoft account first. A local HTTPS loopback host running in
Development enables this feature by default. Other deployments default off. Start with an approved test
organization and a dedicated customer app. Do not reuse either Studio registration.

### Direct and assigned applications

1. Have the customer confirm the resource tenant, organization URL and app ID. The app needs an enabled
   Dataverse application user with permission to read the intended data. Studio makes no changes to user roles,
   trace capture, consent or app registrations. [Dataverse application users](https://learn.microsoft.com/en-us/power-platform/admin/manage-application-users)
2. Open **Add environment** or **Switch account** on an existing card. **Direct application** accepts an
   environment origin such as `https://example.crm4.dynamics.com`, resource tenant ID, app ID, a display label
   and one credential. Use a descriptive, non-sensitive label. For **Assigned application**, select the
   administrator-provided entry. Both paths work independently of personal discovery.
3. For direct setup, leave **Remember credentials** unchecked to keep access limited to the session.
   Verify and review the target and identity. The signed-in human remains the Studio owner. Dataverse sees the
   application user. The verifier checks organization metadata, WhoAmI and a minimal trace read. An empty result
   can pass. Cancellation drops the candidate. Open within two minutes to activate the verified identity.
4. Use **Switch only** for a fresh workspace. **Switch and reopen** asks for the selected correlation again in
   the same organization. Reopen trace text manually after the switch. **Reconnect** uses this tab’s last caller.
   Choose **Switch account** explicitly to use another identity.
5. To remove personal storage use **Forget credential** in Accounts. Forgetting an environment removes its personal
   credentials and card. A shared assignment remains until it is revoked by an authorized person. Signing out ends
   active access across the session. Session-only credentials also expire on disconnect or server restart.

### Share and manage an application

Open the organization with a human Microsoft account that holds the Dataverse System Administrator role.
Choose **Manage access**, add a shared application, verify and confirm. Studio checks the administrator’s
effective role again when saving. Enrollment leaves the human workspace open. Grant access separately.

Use the recipient’s **Studio owner tenant ID and object ID** shown in their signed-in account menu. Confirm
both with the recipient through an approved channel. A guest object in the customer directory may differ
from the identity used to sign in to Studio. Never infer a match from a name or email.

- **Metadata** is the default. **Classify** adds an opt-in exception check. **Detail** allows individual masked
  fields on demand. The stricter Studio tenant or environment limit and Dataverse permissions still apply.
- A **Studio Access Manager** can grant or revoke investigator access only for the assigned application and
  within their ceiling. The role grants no automatic trace access. A System Administrator can restore a withdrawn
  grant. Administrative roles and policy changes require fresh authority.
- **Assigned only** blocks direct and remembered personal applications in that organization. The default allows
  direct access. An investigator’s cap or withdrawal for the same application also applies to direct credentials.
- Rotate by verifying the replacement before confirming it. Failed checks keep the prior authorized version.
  Remove manager rights and investigator grants separately when offboarding. Disable a shared application to
  retire its saved credential and invalidate affected access. Revoke compromised credentials separately in Entra.

### Credential setup

| Choice | Requirements |
| --- | --- |
| Client secret | Supply the secret value in the authenticated form, up to 4,096 characters. Keep it out of source, logs and support material. |
| PFX | Use a password-protected PFX with a current RSA signing certificate of at least 2,048 bits. The private key is transferred to the Studio server. The upload limit is 256 KiB before encoding. Import is ephemeral. Remembering or sharing saves protected key material without the original password. |
| Installed certificate | Development and HTTPS loopback only. Enable `Studio:EnableInstalledCertificates` and configure an approved alias for a certificate with a private key in the server process user’s CurrentUser/My store. The hosted browser cannot select installed keys. |
| Azure Key Vault signer | Configure a versioned key and matching public certificate. A separate identity requests the signature. The signing key stays in the customer vault. |

Configure each signer under `Studio:ApplicationSigners:<alias>`. Aliases use 1–64 ASCII letters, digits, underscores
or hyphens. Use a different alias per version. Only the alias goes into the form. Set the following server keys
through protected deployment configuration and restart after changes.

| Scope | Keys |
| --- | --- |
| Every signer | `Kind` is `installed` or `vault`. Set `TenantId`, `ClientId`, `Origin` and an explicit Boolean `Shared`. For private use also bind `OwnerTenantId` and `OwnerObjectId` to the Studio owner. |
| Installed | `Thumbprint` identifies a dedicated local signing certificate. Never select a Studio publisher or vault identity certificate. |
| Vault | `KeyId` is `https://<vault>.vault.azure.net/keys/<key>/<version>`. Set `PublicCertificate` to the Base64 public DER certificate, `VaultTenantId` and a dedicated `SignerClientId`. By default this selects a user-assigned managed identity. A separate `SignerCertificateThumbprint` enables client certificate authentication to the vault. Grant only required key metadata and signing rights. |

### Storage, pilot and rollback

Application state uses a single-host SQLite database at `Studio:Applications:Directory`. The default is
`%LOCALAPPDATA%\DataverseStudio\applications`, or the `applications` subfolder of a configured
`Studio:CardDirectory`. Restrict filesystem access to the service identity. Protect and back up this database,
the cards and the Data Protection key ring together. Never reset a deployment’s policy database to bypass
a failed read. Restore the latest trusted state and reconcile revocations before allowing access.

For a **new hosted deployment only**, provision the policy database before enabling application sign-in,
including when credentials will be session-only. Leave a working database in place when upgrading.

1. With the host stopped, create an empty directory on persistent storage. Restrict it to the service identity.
   Set `Studio:Applications:Directory` to its absolute path in the deployment configuration. The corresponding
   environment variable is `Studio__Applications__Directory`.
2. From the published directory, run the following command once as the service identity using that configuration.

   ```powershell
   dotnet Studio.Web.dll --initialize-application-store
   ```

3. Check for a successful exit and `applications.db` in the expected directory. The command refuses nonempty
   directories and exits without starting the web server. Never include it in a restart or recovery script.
4. Start Studio normally with the same configuration. Keep access limited to the pilot while applying and
   verifying environment policies. New environments allow direct access by default.

Only local Development on HTTPS loopback without a storage vault creates a store on first use. Hosted application
access stays unavailable if the file or required tables are missing. Check the configured path, storage mount,
permissions and backups before resuming service. Keep the directory and key ring available during rollback.
With application sign-in disabled, **Forget** still removes the owner's personal credentials for the environment,
including when Microsoft was used most recently. A cleanup error keeps the card so you can restore access and
retry. Vault removals are queued in the database until the cleanup worker runs again with the original vault.

Local Development on HTTPS loopback uses ASP.NET Core Data Protection. Hosted storage requires
`Studio:Applications:VaultUri` pointing to a dedicated Azure Key Vault and a managed identity with secret
get, set and delete access. Supply `Studio:Applications:ManagedIdentityClientId` for a user-assigned identity.
Stored secret names start with `dvs-`. This storage vault is independent of customer key signing.
Without protected storage, use temporary direct access. A hosted save rejects protected payloads above 18,750
bytes. Use a smaller certificate or approved signer. Expired staging leases and retired secrets are retried by
the cleanup service. Vault retention settings govern final deletion.

The following controls are relative to `Studio:Applications`. Deploy changes with a restart to end every
in-memory session and pending receipt. Reverify Microsoft access and review affected grants before restoring
any disabled method. Keep assigned-only policies intact during rollback.

| Setting | Purpose |
| --- | --- |
| `Enabled` | Set false for global rollback. Keep public deployment disabled pending qualification. |
| `PilotOnly` and `Pilot:<owner-tenant-guid>:<owner-object-guid>` | Set both true to limit a restricted build to a named owner. Add a separate entry per approved owner. |
| `Methods:direct` or `Methods:assigned` | Set false to stop that connection path. |
| `Credentials:secret`, `Credentials:pfx`, `Credentials:installed`, `Credentials:vault` | Set false to stop that credential type. Enabling a type cannot grant signer rights. |
| `Environments:<resource-tenant-guid>:<organization-guid>` | Set false to pause application access in one organization. |

Keep the global request limit at 64 KiB. Allow up to 384 KiB only for `POST /api/v1/applications/verify`.
Disable proxy body capture, request buffering to disk, session replay and sensitive diagnostics before accepting
credentials. Audit rows contain identity references, actions, decisions and revisions. Define restricted access,
retention and removal procedures before staging. No public launch or scale-out is qualified by the local tests.

## Optional environment and tenant capabilities

The default policy allows trace metadata under the authenticated user's Dataverse permissions. Trace capture status
initially reads **Unknown**. Exception classification and sensitive diagnostic text are off. After customer
authorization, a local administrator can enable masked details for one environment. Copy **Environment tenant** and
**Organization ID** from Settings in the verified workspace. Use the resource directory even if the Studio owner
belongs to a different tenant.

```powershell
$customer = '<resource tenant GUID>'
$org = '<Dataverse organization GUID>'
dotnet user-secrets set "Studio:EnvironmentAccess:${customer}:$org" Detail --project src/Studio.Web
```

Refresh Studio and verify **Trace access** in Settings. Restart the local server if configuration changes have
not been reloaded. In Trace Explorer, choose an execution and select **Trace messages** or **Exception**.
**Classify exceptions** in Filters can identify rows with recorded exceptions ahead of inspection.

An explicit tenant-wide access policy applies to every organization in the directory and caps any environment
override. Without a tenant-wide setting, each environment defaults to metadata unless explicitly enabled.
The following separate example permits classification and the capture setting probe across a whole directory.

```powershell
$customer = '<resource tenant GUID>'
dotnet user-secrets set "Studio:Capture:$customer" true --project src/Studio.Web
dotnet user-secrets set "Studio:TenantAccess:$customer" Classify --project src/Studio.Web
```

`Capture` permits a read of the organization tracing setting. `Classify` permits an explicit check for recorded
exceptions on up to 200 rows, which requires reading exception text on the server. `Detail` in place of `Classify` also
permits requesting one masked trace message or exception for a row in the current investigation. Masking is best effort.
Diagnostic text may still contain confidential information. Enable it only for authorized test data. Remove either
setting with `dotnet user-secrets remove "<key>" --project src/Studio.Web` to return to defaults. Options grant no
Dataverse permissions.

## Data handling and limits

- The browser receives a secure HttpOnly session cookie. Microsoft tokens stay in server memory. There is one tab
  identifier in session storage. The client uses local storage for appearance. Treat displayed records as sensitive.
- The server keeps owner-specific encrypted environment cards in `%LOCALAPPDATA%\DataverseStudio\cards` using ASP.NET
  Core Data Protection. A card remembers the last verified account, target and Dataverse user. No trace body, access
  token, refresh token or password belongs in this store. Back up or retire the Data Protection key ring and these files
  together.
- Signed-in sessions expire after one hour or on server restart. Sign-in flows and investigation handles expire after ten minutes.
  Searches and expansions stop at 1,000 rows or an earlier response limit. An unavailable field or incomplete
  correlation is not evidence of success.
- Anonymous sessions last up to ten minutes, with limits of 16 per transport peer and 256 per server. Studio
  reserves a separate 1,024 signed-in slots. Each browser session supports 32 tabs. Studio reclaims idle tabs
  under pressure. Behind a shared reverse proxy, apply rate limits at ingress and configure forwarding at the
  host to trust only known proxies. Studio uses the connection's peer address and ignores raw `X-Forwarded-For`
  headers. Without trusted forwarding, clients behind a proxy share its peer limit.
- Only commercial Entra and supported Dataverse host pairs are accepted. The adapter requires direct public HTTPS
  connectivity, with no proxy or cross-host redirects. A blocked endpoint, moved URL or changed identity requires
  verification. Never paste credentials, authentication URLs or trace text into support tickets.
- This is single-process development software. Do not expose this localhost build as a public service. Public
  distribution still needs publisher verification, production credential custody, shared session and revocation
  controls, administrative policy management, privacy review and the two-tenant qualification below.

## Verify a build

```powershell
dotnet test DataverseStudio.slnx -c Release
npm --prefix src/Studio.Client test
dotnet publish src/Studio.Web -c Release -o "$env:TEMP/DataverseStudio-release"
```

Publishing builds the web client and copies only its distribution assets into `wwwroot`. Tests use local signed
identities and scripted HTTP replies. The release contains no fixture reader. The development machine's credentials are
never bundled.

### Live qualification still required

Use two approved test directories A and B with known non-sensitive traces. Record pass or fail, build, time and test
role. Keep raw callback URLs, tenant data, credentials and trace text out of the record.

| Check                                                                 | Expected result                                                                                                                             |
|-----------------------------------------------------------------------|---------------------------------------------------------------------------------------------------------------------------------------------|
| Sign in to Studio in A, then open A as a member                       | Only allowed environments appear. WhoAmI and metadata access succeed. Verify correlation row count, requests and depths against the source. |
| Keep A open and access B with a B2B guest in another tab              | The connector authority and account belong to B. A stays unchanged. The same correlation ID in B has no rows from A.                        |
| Decline consent, deny trace read, cancel or use the wrong identity    | No candidate replaces an active scope. No diagnostic values appear in errors.                                                               |
| Switch identities, revoke permission, disconnect, forget and sign out | Old requests and snapshots can no longer display data. One owner's saved card never appears to another.                                     |
| Enable approved classification or detail for only B                   | Unchecked values stay unknown in A. Only a selected field can be read in B. Recheck renewal, conditional access and throttling.             |

See
Microsoft's [authorization code flow](https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-auth-code-flow), [MSAL web apps](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/web-apps-apis/authorization-codes), [Dataverse OAuth guidance](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/authenticate-oauth), [Global Discovery reference](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/discovery-service)
and [Plug-in Trace Log schema](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/reference/plugintracelog?view=dataverse-latest).
