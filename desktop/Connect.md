# Connect Dataverse Studio for Windows

Extract the entire ZIP. Open the executable in `app`. WPF and Avalonia need Microsoft Edge WebView2. Electron includes its browser. You can start with any supported commercial Dataverse Online environment you have permission to read. A new installation has no preset organization.

## Connect with your Microsoft account

1. Get the environment URL from Power Platform and the **application (client) ID** of an approved desktop registration. Use the base HTTPS URL, including its actual region, without an app path or query.
2. Choose **Connect with a connection string**. Paste the URL and enter the client ID in the second box. Alternatively, replace the placeholders in the following line, paste it in the first box and leave the second box empty.

```text
AuthType=OAuth;Url=https://<org>.crm.dynamics.com;ClientId=<desktop-client-guid>
```

3. Leave the sign-in method on **Automatic** for Windows sign-in. For a browser, choose **Microsoft in browser** or add `;RedirectUri=http://localhost`. Optionally name the environment.
4. Under **Trace access**, choose **Metadata only** for timings and correlations, **Metadata and exception status** to allow classification, or **Masked trace messages and exception details** to inspect text. Masking can miss sensitive business data. Check before sharing.
5. Leave **Remember this environment on this PC** checked to save it in WPF, Avalonia and Electron. Clear it for a temporary session. Select **Review** and check the URL, application and access. For quick switching, also check **Remember sign-in for this environment**. Select **Connect**, choose your Microsoft account and complete any required MFA.
6. Check the environment and access badge. Search covers 24 hours initially. If empty, choose **Last 3 days**, **Last 7 days**, **Last 30 days** or **Custom dates** and select **Search**. Open a correlation and an execution to inspect it.

Studio discovers the resource tenant and verifies the Dataverse organization and caller. To specify either explicitly, append `;TenantId=<resource-tenant-guid>` or `;OrganizationId=<dataverse-organization-guid>`. For a guest account use the tenant that hosts the environment. The Dataverse organization ID and the Power Platform environment ID are different. A mismatched target stops the connection.

## Connect with a service principal

Use the application ID of an Entra application with a Dataverse application user in the target environment. Supply a secret or select a certificate in the native Windows prompt after review. Choose **one** example and replace the placeholders.

```text
AuthType=ClientSecret;Url=https://<org>.crm.dynamics.com;ClientId=<application-guid>
AuthType=Certificate;Url=https://<org>.crm.dynamics.com;ClientId=<application-guid>
AuthType=Pfx;Url=https://<org>.crm.dynamics.com;ClientId=<application-guid>
```

- **Client secret** supports an optional `ClientSecret` field. Quote a value containing a semicolon. Prefer the prompt to keep credentials out of clipboard history and files.
- **Certificate** looks in the current Windows user's Personal store. Optionally add `;StoreName=My;Thumbprint=<hex-thumbprint>`. The certificate needs its private key.
- **PFX** opens a file picker for a password-protected PFX or P12 up to 256 KB. Enter the password in the Windows prompt.

Studio accepts a subset of Dataverse connection strings. `AppId` and `ApplicationId` are aliases for `ClientId`. Use one line and specify each field once. Usernames, passwords, bearer tokens, arbitrary redirect URLs, unknown fields, sovereign clouds and on-premises servers are unsupported. Never paste a secret into a label, support ticket or chat.

## Switch between environments

1. Add each target once using **Connect with a connection string**. Choose distinct names such as *Development* and *Test*. On the review page, **Remember sign-in for this environment** is a separate opt-in. Select it to avoid entering credentials on every switch.
2. Open **Saved environments** on startup, select the active environment in the header, or go to **Environments**. Use **Refresh saved environments** to see changes made in another desktop app. With four or more entries, search by name, host or client ID.
3. Check the environment host, client ID, sign-in type and access level, especially when names match. Choose **Switch** or **Reconnect**. Studio verifies the target and caller again. It opens a fresh investigation after verification. If you cancel or the new connection fails, your existing workspace stays open.

Saving the same environment and client again updates its label and access. A different organization or client gets its own entry. Temporary sessions leave saved environments and credentials alone. Each running app keeps its own active investigation.

### How sign-in works

- **Microsoft account** uses the protected Microsoft sign-in cache when you opt in. Microsoft can still ask you to verify your account, complete MFA or renew consent. To change accounts, use the gear beside the entry and sign in explicitly.
- **Application** lets you remember a client secret, a reference to an installed certificate or a protected copy of a PFX private key. Reconnect asks for Windows confirmation before using it. Rotate expired credentials from the gear beside the entry. The application user must still have Dataverse access.
- Windows protects saved sign-ins for your Windows account on this PC. Studio never saves the original connection string. An inline secret is saved separately only with your explicit opt-in. Existing saved sign-ins stay in place until replaced or cleared.
- **Sign out** closes the current workspace and clears its saved Microsoft sign-in. Application credentials stay available for reconnecting. Closing the app preserves remembered sign-ins.
- **Forget remembered credential** keeps the environment and clears its sign-in. **Remove saved environment** deletes both. Both commands apply across the three apps and close this app's workspace if it uses that entry. Other already open sessions remain active until disconnected, expired or denied by Dataverse. No tenant permissions or cloud credentials change.

## If sign-in fails

Confirm the URL and approved client ID. If tenant discovery is unavailable, supply the resource tenant explicitly. For Microsoft sign-in, ask the administrator to check the desktop redirect and delegated Dynamics CRM `user_impersonation` permission. Windows uses `ms-appx-web://microsoft.aad.brokerplugin/<desktop-client-guid>` and browser sign-in uses `http://localhost`. The signed-in account or application user needs permission to read Plug-in Trace Logs. Local trace preferences cannot grant Dataverse privileges. An administrator-configured build may lock the target.

[Microsoft desktop authentication guidance](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/desktop-mobile/wam) · [Dataverse connection string reference](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/xrm-tooling/use-connection-strings-xrm-tooling-connect)
