# Connect Dataverse Studio for Windows

Extract the entire ZIP. Open the executable in `app`. WPF and Avalonia need Microsoft Edge WebView2. Electron includes its browser. You can start with any supported commercial Dataverse Online environment you have permission to read. A new installation has no preset organization.

## Add your first environment

Select **Add environment** on the start screen. Pick the sign-in method that matches your access. A connection string is optional.

| Choice | What to use |
| --- | --- |
| **Microsoft account** | Your work or school account through the Windows account picker. |
| **Microsoft in browser** | Your work or school account in your default browser. Return to Studio after sign-in. |
| **Client secret** | An application ID and a secret. Enter the secret in the Windows prompt after review. |
| **Installed certificate** | An application ID and a certificate with a private key in your Windows Personal store. |
| **PFX file** | An application ID and a password-protected PFX or P12 file up to 256 KB. Choose the file and enter its password after review. |
| **Paste a connection string** | A supported [one-line connection string](#optional-connection-strings). |

For the first five methods, complete the fields in the Windows dialog.

1. Enter the **Environment URL** from Power Platform admin center. Use the base HTTPS address, including the actual region, without an app path or query.
2. For either Microsoft option, check the **Desktop client ID** or enter the ID of an approved desktop registration. Studio can suggest a locally configured public client ID or a single distinct saved desktop client ID. For a service principal, enter the **Application (client) ID** of an Entra application with a Dataverse application user in this environment.
3. Leave **Resource tenant ID** empty for automatic discovery. If needed, enter the GUID of the tenant hosting the environment, including when signing in as a guest. Give the environment a recognizable name such as *Development*.
4. Under **Trace access**, choose **Metadata only** for timings and correlations, **Metadata and exception status** to allow classification, or **Masked trace messages and exception details** to inspect text. Masking can miss sensitive business data. Check before sharing.
5. Leave **Remember this environment on this PC** checked to save it in WPF, Avalonia and Electron. Clear it for a temporary session. Select **Review** and check the URL, application and access. For quick switching, also check **Remember sign-in for this environment**. Select **Connect**. Complete any Microsoft sign-in and MFA or supply the application credential when prompted.
6. Check the environment and access badge. Search covers 24 hours initially. If empty, choose **Last 3 days**, **Last 7 days**, **Last 30 days** or **Custom dates** and select **Search**. Open a correlation and an execution to inspect it.

## Optional connection strings

Choose **Add environment** → **Paste a connection string**. Replace the placeholders in one example, paste that line into the masked box and leave the separate client ID blank. Keep the automatic method or add `;RedirectUri=http://localhost` to the OAuth example for browser sign-in. Choose access and saving preferences, review the target and connect.

```text
AuthType=OAuth;Url=https://<org>.crm.dynamics.com;ClientId=<desktop-client-guid>
AuthType=ClientSecret;Url=https://<org>.crm.dynamics.com;ClientId=<application-guid>
AuthType=Certificate;Url=https://<org>.crm.dynamics.com;ClientId=<application-guid>
AuthType=Pfx;Url=https://<org>.crm.dynamics.com;ClientId=<application-guid>
```

- Append `;TenantId=<resource-tenant-guid>` or `;OrganizationId=<dataverse-organization-guid>` to pin an expected target. The Dataverse organization ID and Power Platform environment ID are different. A mismatch stops the connection.
- **Client secret** supports an optional `ClientSecret` field. Quote a value containing a semicolon. Prefer the prompt to keep credentials out of clipboard history and files.
- **Installed certificate** accepts an optional `;StoreName=My;Thumbprint=<hex-thumbprint>`.

Studio accepts a subset of Dataverse connection strings. `AppId` and `ApplicationId` are aliases for `ClientId`. Use one line and specify each field once. Usernames, passwords, bearer tokens, arbitrary redirect URLs, unknown fields, sovereign clouds and on-premises servers are unsupported. Never paste a secret into a label, support ticket or chat.

## Switch between environments

1. Save *Development* with both **Remember this environment on this PC** and **Remember sign-in for this environment** selected. Complete the first sign-in.
2. Select the environment in the header, then **Add environment**. Use the second organization's URL, name it *Test* and repeat both saving choices. Complete its first sign-in.
3. From *Test*, open the header menu and choose **Switch** beside *Development*. Check the host, client ID, sign-in type and access. Switch back to *Test*. Studio verifies the target and caller before opening a fresh investigation. A canceled or failed switch leaves the previous workspace open.
4. Open another desktop app under the same Windows account. Under **Saved environments**, choose **Reconnect**, then switch to the other entry. Use **Refresh saved environments** if the app was already running. With four or more entries, search by name, host or client ID.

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
