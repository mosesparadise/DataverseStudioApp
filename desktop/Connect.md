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
5. Clear **Remember this environment on this PC** for a temporary session. Select **Review**, check the URL, application and access, then select **Connect**. Choose your Microsoft account and complete any required MFA.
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

## Switch, remember or remove

- Use **Connect with a connection string** again to change the target, application or trace access. The current workspace changes only after successful verification.
- Each desktop app can save one environment per Windows user. Studio saves the verified URL, tenant and organization IDs, client ID, label and access choice. It never saves the pasted string or its inline secret. A temporary connection leaves the saved environment intact. Signing out of a temporary session returns to the previous saved choice.
- To save a separate application credential, first save the environment. Then use **Connect an identity** or **Connect with an application**, choose the authentication method, select **Remember credentials on this device** and enter the credential in Windows. Windows protects it for your account. **Reconnect** verifies the target again. **Sign out** ends access and **Forget** removes the credential.
- **Remove saved environment** closes the workspace and removes its local settings and associated saved credential. Replacing the saved target or application also retires that credential. No Dataverse or Entra configuration changes.

## If sign-in fails

Confirm the URL and approved client ID. If tenant discovery is unavailable, supply the resource tenant explicitly. For Microsoft sign-in, ask the administrator to check the desktop redirect and delegated Dynamics CRM `user_impersonation` permission. Windows uses `ms-appx-web://microsoft.aad.brokerplugin/<desktop-client-guid>` and browser sign-in uses `http://localhost`. The signed-in account or application user needs permission to read Plug-in Trace Logs. Local trace preferences cannot grant Dataverse privileges. An administrator-configured build may lock the target.

[Microsoft desktop authentication guidance](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/desktop-mobile/wam) · [Dataverse connection string reference](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/xrm-tooling/use-connection-strings-xrm-tooling-connect)
