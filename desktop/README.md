# Dataverse Studio for Windows

[Specification](../specs/007-live-desktop/spec.md) · [Workflow](../.github/workflows/desktop.yml) · [Web developer guide](../docs/Developer-Guide.md)

WPF, Avalonia and Electron open the same read-only trace explorer. Each app starts disconnected and reads configuration for the current Windows user. No example environment, sample records or login is included. The apps run independently of the Studio web server.

| Windows x64 package | Start after extracting the whole ZIP | Requirements |
| --- | --- | --- |
| WPF | `app/Studio.Wpf.exe` | Microsoft Edge WebView2 Runtime |
| Avalonia | `app/Studio.Avalonia.exe` | Microsoft Edge WebView2 Runtime |
| Electron | `app/Studio.Electron.exe` | Includes Chromium and the .NET host in `resources/sidecar` |

These are unsigned development builds. Download the host artifact from a successful **Desktop CI** run for the expected commit. Extract the outer Actions archive. Compare `(Get-FileHash .\DataverseStudio.Wpf-win-x64.zip -Algorithm SHA256).Hash` with the digest in the matching `.sha256` file, substituting the chosen file name. Extract the inner ZIP to a fresh directory. Keep all files together. The .NET runtime is included. WPF and Avalonia also support [optional per-user installation and URL handlers](packaging/README.md). Electron is portable.

## Connect with a Microsoft account

1. Ask your administrator for the commercial Dataverse HTTPS origin, resource tenant ID, Dataverse organization ID and desktop public client ID. The organization GUID differs from the Power Platform environment ID. Use the resource tenant even if your account belongs to another directory.
2. Use a desktop public client registered for the resource tenant or a multitenant client allowed there. Configure the Windows broker redirect `ms-appx-web://microsoft.aad.brokerplugin/{client-id}` and browser redirect `http://localhost`. Request Dynamics CRM delegated `user_impersonation`. Studio performs read operations. The delegated permission can cover more than reads, so review the application and consent policy. Dataverse still controls access to Plug-in Trace Logs.
3. Close the selected host. In PowerShell 7.2+ at the extracted package root, replace the four placeholders, choose a local label and run the following. From a checkout, use `./desktop/Set-WpfMicrosoft.ps1` instead of the packaged path.

```powershell
$settings = @{
    HostName       = 'WPF'  # WPF, Avalonia or Electron
    Origin         = 'https://<organization>.crm.dynamics.com'
    TenantId       = '<resource tenant GUID>'
    OrganizationId = '<Dataverse organization GUID>'
    PublicClientId = '<desktop public client GUID>'
    DisplayName    = 'Development'
    AccessLevel    = 'Metadata'
}
./setup/Set-WpfMicrosoft.ps1 @settings
```

4. Start the app. Choose **Sign in** and the intended account. If broker sign-in is unavailable, use **Microsoft in browser** from the connection dialog. Complete MFA in Microsoft’s prompt. Confirm the environment, connected identity and access label before investigating.
5. To see messages, update `$settings.AccessLevel = 'Detail'`, rerun the setup command and restart that host. Use `Metadata` to turn off detailed reading again. Each host has independent settings. A local preference cannot grant Dataverse privileges or enforce a centralized access policy.

| Local setting | Visibility |
| --- | --- |
| Metadata (default) | Correlations, timing, depth and other permitted execution metadata |
| Classify | Also opt in to checking exception presence for up to 200 executions per read. The native client discards classification text. |
| Detail | Also request masked messages and exceptions for an execution in the current investigation. |

Settings live in `%LOCALAPPDATA%\DataverseStudio.Trial\<host>\interactive`. The existing folder name preserves upgraded installations. `microsoft.json` holds four public connection settings. `display.json` holds the same four settings, a local name and the access level. Missing or mismatched display preferences fall back to Metadata. To change environments, close the app, move those two files to a private backup location and rerun setup. One verified environment per host is supported at a time. Never commit this directory.

For development registration only, [Register-Desktop.ps1](Register-Desktop.ps1) checks the signed-in Azure CLI directory against `-TenantId`. Only an authorized administrator should run it with `-Create`, which can create a multitenant development registration and its home service principal. It assigns no roles, credentials or admin consent. Normal setup needs no directory changes. See [Windows broker configuration](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/desktop-mobile/wam).

## Investigate an execution

- The first metadata search covers 24 hours. Choose **Last 3 days**, **Last 7 days**, **Last 30 days** or **Custom dates**, then **Search**. Custom dates include both local calendar days. Ranges cannot exceed 366 elapsed days. Exact trace, correlation or request ID searches ignore dates.
- Use **Filters → Classify exceptions** and search again to distinguish a recorded exception from an unknown outcome. Searches stop at 1,000 rows or ten pages. Narrow a limited search to avoid missing older events. Retention, capture settings and permissions affect what is available.
- Pick a correlation, then a specific execution. Use depth and timing to assess ordering. Confirm parentage with additional evidence. Open **Trace messages** or **Exception**, then **Expand**. Search the text, toggle wrapping, inspect frames or switch to plain text. Escape closes the expanded view. Both modes show masked content. An empty result may mean an empty or restricted field.
- The native client checks the active caller again before reads. Refresh the investigation when its ten-minute selection expires. If authorization changes or your token expires, sign in again. A shared link includes a target fingerprint and trace ID. Treat it as sensitive. Recipients must connect to the matching target and confirm a fresh read.
- Masking is best effort. Review remaining text before copying. Business values and uncommon identifiers can remain visible. Leave access at Metadata when this is unsuitable.

## Application identity and configuration overrides

An administrator can supply process environment variables instead of the files. Set `STUDIO_DATAVERSE_ORIGIN`, `STUDIO_DATAVERSE_TENANT_ID` and `STUDIO_DATAVERSE_ORGANIZATION_ID` plus at least one of `STUDIO_DESKTOP_CLIENT_ID` or `STUDIO_DATAVERSE_APPLICATION_ID`. The two IDs must differ. Use `STUDIO_DATAVERSE_LEVEL` to opt into Classify or Detail for the configured methods. Any connection variable takes precedence over file settings. Partial or malformed targets can disable sign-in.

For a configured application user, enter the secret or select an installed certificate or password-protected PFX in the Windows prompt. Never put a secret into the setup script, environment variables or renderer. **Remember** opts into local Windows user protection for application credentials. **Reconnect** verifies the environment and application user again. **Sign out** releases the session. Use **Forget** to remove a remembered credential. Central assignments and managed link redemption are outside this desktop build.

## Build and test from a checkout

Use Windows x64, .NET 10 SDK, Node.js 24 x64 with npm, PowerShell 7.2+ and WebView2. Run from the repository root. The desktop projects build separately from the web solution.

```powershell
npm.cmd --prefix src/Studio.Client ci
node desktop/ui/build.mjs
npm.cmd --prefix src/Studio.Client test
./desktop/CI-BuildDotNet.ps1 -RunTests
npm.cmd --prefix desktop/electron ci --ignore-scripts
npm.cmd --prefix desktop/electron test
Push-Location desktop/tests
try {
    npm.cmd ci --ignore-scripts
    npx.cmd playwright install --only-shell chromium
    npm.cmd test
} finally { Pop-Location }
dotnet test DataverseStudio.slnx -c Release --artifacts-path "$PWD/artifacts/web-tests"
```

The renderer regression intercepts browser requests in a separate test process. Its records are never packaged. To publish all hosts locally, use a new output directory each time.

```powershell
$out = Join-Path $PWD ("artifacts/windows-" + [guid]::NewGuid().ToString("N"))
foreach ($hostName in 'Wpf','Avalonia') {
    dotnet publish "desktop/Studio.$hostName/Studio.$hostName.csproj" -c Release -r win-x64 --self-contained true -p:DebugSymbols=false -p:DebugType=None -o "$out/$hostName"
    if ($LASTEXITCODE) { throw "Publish failed for $hostName" }
}
./desktop/electron/Build-Electron.ps1 -OutputRoot $out
./desktop/CI-Package.ps1 -OutputRoot $out -Smoke
Get-ChildItem "$out/packages" -Recurse -File
```

The packaging check compares UI inventories, inspects native resource manifests, rejects unexpected payloads and exercises file-only installation for WPF and Avalonia. The `--smoke` mode ignores local connections. It checks disconnected startup, disabled sign-in, setup guidance, theme and zoom. It can be skipped on headless runners or for a missing WebView2 runtime. Verify all three on an interactive machine before distribution.

The workflow audits locked dependencies and runs CodeQL for C#, JavaScript/TypeScript and GitHub Actions. Build and scan jobs must pass before publishing three ZIPs and checksums as Actions artifacts for 14 days. Scheduled scans do not publish. No tenant credentials, customer configuration, signing service or live endpoint is needed in CI.
