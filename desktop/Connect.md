# Connect Dataverse Studio for Windows

Extract the entire ZIP. Open the executable in `app`. WPF and Avalonia need Microsoft Edge WebView2. Electron includes its browser. You can start with any supported commercial Dataverse Online environment you have permission to read. A new installation has no preset organization.

## Add your first environment

1. Select **Add environment** → **Microsoft account** to sign in through Windows, or **Microsoft in browser** to use your default browser. You can start without an environment URL.
2. If asked for a **Desktop client ID**, enter the public application GUID for an approved multitenant desktop registration. Studio ships without a registration. It uses the local ID described below or a single distinct saved desktop ID when available.
3. Sign in with your work or school account and complete any Microsoft verification. Back in Studio, search by name, host or organization ID. Select the environment and check the address.
4. Choose [Trace access](#trace-access). Leave **Remember this environment on this PC** checked to save the entry across all three apps or clear it for a temporary session. **Remember Microsoft sign-in for this environment** is a separate choice.
5. Select **Connect** and complete any additional Microsoft prompt with the same account. Studio verifies the selected environment and your access before opening it.

If the sign-in window does not appear, restore the Studio window and look for a Microsoft prompt. Choose **Cancel connection** in **Add environment** to stop a pending attempt. Retry with **Microsoft in browser** if needed. Studio allows five minutes to complete the connection and keeps your existing investigation if you cancel.

**Missing an environment?** Studio lists supported commercial environments for the signed-in tenant. For guest access, choose **Another tenant…**, enter the hosting tenant's directory GUID and select **Find environments**. Microsoft may ask you to sign in again. Microsoft's [Global Discovery Service](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/discovery-service#limitations) omits environments accessible only through delegated administration or filtered by a security group. If you know the URL, try the direct connection below. Dataverse still checks your permissions.

To configure the desktop ID locally, place only the approved public GUID in `%LOCALAPPDATA%\DataverseStudio.Desktop\shared\public-client-id.txt`. Never put a password or secret in this file.

## Connect directly by URL

Under **Add environment**, expand **Environment missing? Enter its URL** and choose **Microsoft account with URL** or **Microsoft in browser with URL**. For a service principal, choose **Client secret**, **Installed certificate** or **PFX file** under **Service principal**.

1. Enter the **Environment URL** from Power Platform admin center. Use the base HTTPS address, including the actual region, without an app path or query.
2. Check the **Desktop client ID** for Microsoft sign-in. For a service principal, enter the **Application (client) ID** of an Entra application with a Dataverse application user in this environment.
3. Leave **Resource tenant ID** empty for automatic detection or enter the hosting tenant's GUID. Optionally name the environment. Choose **Trace access** and whether to remember the environment.
4. Select **Review**. Check the URL, application and access, then choose whether to remember sign-in. Select **Connect**. Complete Microsoft sign-in or supply the application credential when prompted. Use a secret, a certificate with a private key in your Windows Personal store, or a password-protected PFX or P12 file up to 256 KB.

## Trace access

The badge shows what Studio requests for this connection. **Metadata only** by itself does not indicate a Dataverse permission error or an empty trace.

| Badge | What Studio does |
| --- | --- |
| **Metadata only** | Shows plug-in names, timing, depth and correlations without requesting message or exception text. |
| **Exception status** | Allows **Filters → Classify exceptions** to check the exception field without displaying the text. |
| **Masked details** | Also lets you open recorded trace messages and exceptions. Review the text before sharing because masking can miss sensitive data. |
| **Unmasked details** | Shows original text for the selected execution after a separate confirmation in Windows. This applies only to the current desktop connection. |

The search summary reports whether you requested exception classification. **Exception classification off** means Studio skipped that check for this search. You can still read individual messages and exceptions with either detail setting.

To view text for a saved Microsoft connection or a service principal with remembered credentials, click the access badge or choose the gear beside the saved environment → **Change trace access**. In the Windows dialog, choose **Masked trace messages and exception details** → **Save and reconnect**. Studio may prompt for sign-in or credential confirmation.

A successful reconnect starts a fresh investigation. Canceling keeps the previous workspace. Reconnect in any other open Studio app to pick up the change. For a temporary connection or an application without saved credentials, use **Add environment** again and select the desired level during setup.

To troubleshoot a redacted value, stop screen sharing and select **Unmasked trace messages and exception details (this session only)** in the same Windows dialog. Check the environment and select **Show unmasked** only if you can safely view personal information and credentials. Saved environments retain **Masked details**. Other apps stay in their own access mode.

Choose **Mask now** to clear the investigation and return to masked viewing without signing in again. Opening an investigation link also clears unmasked access. Reconnecting, switching environments, signing out, expiry and closing the app end the opt-in. A link or connection string cannot enable it. Managed launches keep their configured limits.

### Open an investigation link

If a link launches Studio before sign-in, connect to the matching environment or choose **Dismiss link**. Studio keeps the request in memory while you connect. Check the environment, account and trace ID before you choose **Open investigation**. Each link needs its own approval. Links arriving while you switch accounts wait for the switch to finish.

This preference changes neither Dataverse permissions nor trace logging. Text must have been captured, retained and readable by the connected identity. Search covers 24 hours initially. Try **Last 3 days**, **Last 7 days**, **Last 30 days** or **Custom dates** and select **Search**. Open a correlation, select an execution, then open **Trace messages** or **Exception**.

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

1. Name the first environment *Development*. Choose to remember both the environment and your sign-in, then connect.
2. Select the environment in the header, then **Add environment**. Choose the second environment, name it *Test* and repeat both saving choices. Complete its first sign-in.
3. From *Test*, open the header menu and choose **Switch** beside *Development*. Check the host, client ID, sign-in type and access. Switch back to *Test*. Studio verifies the target and caller before opening a fresh investigation. A canceled or failed switch leaves the previous workspace open.
4. Open another desktop app under the same Windows account. Under **Saved environments**, choose **Reconnect**, then switch to the other entry. Use **Refresh saved environments** if the app was already running. With four or more entries, search by name, host or client ID.

Saving the same environment and client again updates its label and access. A different organization or client gets its own entry. Temporary sessions leave saved environments and credentials alone. Each running app keeps its own active investigation.

### How sign-in works

- **Microsoft account** uses the protected Microsoft sign-in cache when you opt in. Microsoft can still ask you to verify your account, complete MFA or renew consent. To change accounts, use the gear beside the entry and sign in explicitly.
- **Application** lets you remember a client secret, a reference to an installed certificate or a protected copy of a PFX private key. Reconnect asks for Windows confirmation before using it. Rotate expired credentials from the gear beside the entry. The application user must still have Dataverse access.
- Windows protects saved sign-ins for your Windows account on this PC. Studio never saves the original connection string. An inline secret is saved separately only with your explicit opt-in. Existing saved sign-ins stay in place until replaced or cleared.
- **Sign out** closes the current workspace and clears the matching Microsoft sign-in, even if another Studio app recently refreshed it. A saved sign-in for a different account and application credentials stay available. Closing the app preserves remembered sign-ins.
- **Forget remembered credential** keeps the environment and clears its sign-in. **Remove saved environment** deletes both. Both commands apply across the three apps and close this app's workspace if it uses that entry. Other already open sessions remain active until disconnected, expired or denied by Dataverse. No tenant permissions or cloud credentials change.

If another Studio app changes the same saved entry while you connect, refresh the environment list and try again. Studio keeps the newer changes. You can cancel a pending credential prompt and retry. Studio discards any late response.

## If sign-in fails

Confirm the account, tenant and approved client ID. If discovery is unavailable, [connect directly by URL](#connect-directly-by-url) and enter the hosting tenant ID. For a single-tenant registration, use the direct URL option and specify the hosting tenant. For Microsoft sign-in, ask the administrator to check the desktop redirect and delegated Dynamics CRM `user_impersonation` permission. Windows uses `ms-appx-web://microsoft.aad.brokerplugin/<desktop-client-guid>` and browser sign-in uses `http://localhost`. The signed-in account or application user needs permission to read Plug-in Trace Logs. Local trace preferences cannot grant Dataverse privileges. An administrator-configured build may lock the target.

[Microsoft desktop authentication guidance](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/desktop-mobile/wam) · [Dataverse connection string reference](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/xrm-tooling/use-connection-strings-xrm-tooling-connect)
