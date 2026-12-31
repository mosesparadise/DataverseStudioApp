# Dataverse Studio for Windows

[Authentication choices](../specs/010-authentication-choices/spec.md) · [Saved environments](../specs/009-saved-environments/spec.md) · [Workflow](../.github/workflows/desktop.yml) · [Web developer guide](../docs/Developer-Guide.md)

WPF, Avalonia and Electron open the same read-only trace explorer. Each app starts disconnected and reads configuration for the current Windows user. No example environment, sample records or login is included. The apps run independently of the Studio web server.

| Windows x64 package | Start after extracting the whole ZIP | Requirements |
| --- | --- | --- |
| WPF | `app/Studio.Wpf.exe` | Microsoft Edge WebView2 Runtime |
| Avalonia | `app/Studio.Avalonia.exe` | Microsoft Edge WebView2 Runtime |
| Electron | `app/Studio.Electron.exe` | Includes Chromium and the .NET host in `resources/sidecar` |

These are unsigned development builds. Download the host artifact from a successful **Desktop CI** run for the expected commit. Extract the outer Actions archive. Compare `(Get-FileHash .\DataverseStudio.Wpf-win-x64.zip -Algorithm SHA256).Hash` with the digest in the matching `.sha256` file, substituting the chosen file name. Extract the inner ZIP to a fresh directory. Keep all files together. The .NET runtime is included. WPF and Avalonia also support [optional per-user installation and URL handlers](packaging/README.md). Electron is portable.

## Connect to your environment

Choose **Add environment** → **Microsoft account** for Windows sign-in or **Microsoft in browser** for browser sign-in. Sign in with a work or school account, then search by name, host or organization ID. Studio lists supported commercial environments for the signed-in tenant. For guest access, choose **Another tenant…** and enter the hosting tenant's GUID. Microsoft's [Global Discovery Service](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/discovery-service#limitations) can omit environments, including those available only through delegated administration.

Studio ships without a desktop registration. For discovery it uses the approved multitenant public client GUID in `%LOCALAPPDATA%\DataverseStudio.Desktop\shared\public-client-id.txt`. This optional file should contain only the hyphenated GUID. If the file is absent, Studio uses a saved desktop client ID only when exactly one distinct ID exists. If no ID is available or the file is invalid, Studio asks for the approved desktop client ID before sign-in. Keep the file outside the checkout and packages.

For direct sign-in, expand **Environment missing? Enter its URL** and choose the Windows or browser option. Service principals use **Client secret**, **Installed certificate** or **PFX file** with a specific URL and application ID. **Paste a connection string** is available for existing configurations. [Connect.md](Connect.md) ships in each ZIP with steps for every method.

Choose the trace access level and whether to save the environment. Remembering sign-in is a separate opt-in for quick reconnect. All three apps share verified saved environments for the current Windows user. Select the environment in the header to [switch](Connect.md#switch-between-environments). Microsoft may still require verification.

The list is protected by Windows DPAPI at `%LOCALAPPDATA%\DataverseStudio.Desktop\shared\environments.bin`. Use the UI to remove an entry or clear its credential. A fresh release starts disconnected. The first upgrade imports valid previous release slots from each host's `interactive` directory. Close older builds before upgrading. Matching organizations and client IDs are coalesced, preferring the host that starts the upgrade. The catalog is written before retiring migrated files. Subsequent launches ignore leftover slots. Trial settings stay separate and managed launches bypass this list.

For development registration only, [Register-Desktop.ps1](Register-Desktop.ps1) checks the signed-in Azure CLI directory against `-TenantId`. Only an authorized administrator should run it with `-Create`, which can create a multitenant development registration and its home service principal. It assigns no roles, credentials or admin consent. Normal setup needs no directory changes. See [Windows broker configuration](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/desktop-mobile/wam).

## Investigate an execution

- **Metadata only** skips message and exception text. **Exception status** allows classification without displaying the text. **Masked details** enables the text viewer when Dataverse permits access and has retained the text. For saved Microsoft entries or applications with remembered credentials, click the access badge or use the saved entry's gear → **Change trace access**. Confirm the new level in Windows with **Save and reconnect**. This opens a fresh investigation without changing Dataverse permissions or logging. Other running apps pick up the change when they reconnect. See [Trace access](Connect.md#trace-access).
- The first metadata search covers 24 hours. Choose **Last 3 days**, **Last 7 days**, **Last 30 days** or **Custom dates**, then **Search**. Custom dates include both local calendar days. Ranges cannot exceed 366 elapsed days. Exact trace, correlation or request ID searches ignore dates.
- Use **Filters → Classify exceptions** and search again to distinguish a recorded exception from an unknown outcome. Searches stop at 1,000 rows or ten pages. Narrow a limited search to avoid missing older events. Retention, capture settings and permissions affect what is available.
- Pick a correlation, then a specific execution. Use depth and timing to assess ordering. Confirm parentage with additional evidence. Open **Trace messages** or **Exception**, then **Expand**. Search the text, toggle wrapping, inspect frames or switch to plain text. Escape closes the expanded view. An empty result may mean an empty or restricted field.
- **Exception classification off** describes the current search. The access badge controls whether you can open text for one execution. Formatted and plain text use the same visibility. **Unmasked details** requires confirmation in Windows for each connection. **Mask now** clears the investigation without a new sign-in. A saved environment remembers at most **Masked details**.
- The native client checks the active caller again before reads. Refresh the investigation when its ten-minute selection expires. If authorization changes or your token expires, sign in again. A shared link includes a target fingerprint and trace ID. Treat it as sensitive. Recipients must connect to the matching target and confirm a fresh read.
- Masking is best effort. Review remaining text before copying. Business values and uncommon identifiers can remain visible. Leave access at Metadata when this is unsuitable.

## Application identity and configuration overrides

For an explicitly managed launch set `STUDIO_DESKTOP_MANAGED=1` in the process environment, plus `STUDIO_DATAVERSE_ORIGIN`, `STUDIO_DATAVERSE_TENANT_ID` and `STUDIO_DATAVERSE_ORGANIZATION_ID` and at least one of `STUDIO_DESKTOP_CLIENT_ID` or `STUDIO_DATAVERSE_APPLICATION_ID`. The two client IDs must differ. Set `STUDIO_DATAVERSE_LEVEL` to `Classify` or `Detail` to opt in to more than metadata. This locks self-service setup in that process. An incomplete target cannot fall back to a user's saved profile. Dataverse roles still govern authorization.

For a configured application user, enter the secret or select an installed certificate or password-protected PFX in the Windows prompt. Never put a secret into the setup script, environment variables or renderer. **Remember** opts into local Windows user protection for application credentials. **Reconnect** verifies the environment and application user again. **Sign out** releases the session. Use **Forget** to remove a remembered credential. Central assignments and managed link redemption are outside this desktop build.

## Private local test settings

An existing test environment stays in `%LOCALAPPDATA%\DataverseStudio.Trial\<host>\interactive`, outside the checkout. To configure that directory, developers can use the source-only [Set-WpfMicrosoft.ps1](Set-WpfMicrosoft.ps1) helper with `-HostName`, `-Origin`, `-TenantId`, `-OrganizationId` and `-PublicClientId`. After building the UI, opt in for a single shell session.

```powershell
$env:STUDIO_DESKTOP_LOCAL_TEST = '1'
try {
    dotnet run -c Debug --project desktop/Studio.Wpf
} finally {
    Remove-Item Env:STUDIO_DESKTOP_LOCAL_TEST
}
```

Use `desktop/Studio.Avalonia` for Avalonia. For Electron, build with `./desktop/electron/Build-Electron.ps1 -LocalTest -OutputRoot <new-directory>` and launch from a shell with the same local test flag. Keep these debug builds private. Release ignores the flag. Public packages exclude the helper, local files, debug data folder and test credentials.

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

The packaging check compares UI inventories, inspects native resource manifests, rejects unexpected payloads and exercises file-only installation for WPF and Avalonia. The `--smoke` mode ignores local connections. It checks disconnected startup, disabled live access, setup guidance, theme and zoom. With `-Smoke`, a missing interactive desktop or WebView2 runtime stops packaging. Desktop CI requires all three startup checks to pass before publishing.

The workflow audits locked dependencies and runs CodeQL for C#, JavaScript/TypeScript and GitHub Actions. Build and scan jobs must pass before publishing three ZIPs and checksums as Actions artifacts for 14 days. Scheduled scans do not publish. No tenant credentials, customer configuration, signing service or live endpoint is needed in CI.
