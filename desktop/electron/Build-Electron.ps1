#Requires -Version 7.2
<#
.SYNOPSIS
Package the existing desktop/ui/dist viewer with Chromium and the .NET host.
The build needs Node.js 24 x64 and .NET 10. The extracted folder runs without either SDK.
.EXAMPLE
./desktop/electron/Build-Electron.ps1 -OutputRoot ./artifacts/comparison/Windows
#>
[CmdletBinding()]
param([ValidateNotNullOrEmpty()][string] $OutputRoot = (Join-Path $PSScriptRoot '../../artifacts/comparison/Windows'),
      [switch] $LocalTest)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Build the Windows x64 Electron host on Windows.' }
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)
$folder = Join-Path $root 'Electron'
if (Test-Path -LiteralPath $folder) { throw "Choose a fresh output root. $folder already exists." }
$ui = Join-Path $PSScriptRoot '../ui/dist'
if (!(Test-Path -LiteralPath (Join-Path $ui 'index.html') -PathType Leaf)) {
    throw 'Build the shared desktop viewer first with node desktop/ui/build.mjs.'
}
if ((node -p 'process.arch') -ne 'x64') { throw 'Use an x64 Node.js installation.' }

# Run only the pinned vendor installer. It verifies the Electron archive against
# checksums shipped in the npm package. No npm dependencies go in resources/app.
npm.cmd --prefix $PSScriptRoot ci --include=dev --ignore-scripts --no-fund --no-audit
if ($LASTEXITCODE) { throw 'Electron dependency restore failed.' }
node (Join-Path $PSScriptRoot 'node_modules/electron/install.js')
if ($LASTEXITCODE) { throw 'Electron runtime restore failed.' }

$project = Join-Path $PSScriptRoot '../Studio.Electron/Studio.Electron.csproj'
$sidecar = Join-Path $folder 'resources/sidecar'
$intermediate = Join-Path $root 'obj/electron'
$configuration = if ($LocalTest) { 'Debug' } else { 'Release' }
dotnet publish $project -c $configuration -r win-x64 --self-contained true --artifacts-path $intermediate `
    -p:DebugType=None -p:DebugSymbols=false -o $sidecar
if ($LASTEXITCODE) { throw 'Electron sidecar publish failed.' }
node (Join-Path $PSScriptRoot 'package.mjs') $folder
if ($LASTEXITCODE) { throw 'Electron packaging failed.' }
foreach ($file in 'Studio.Electron.exe', 'resources/app/main.cjs', 'resources/sidecar/Studio.Electron.Host.exe',
    'resources/sidecar/coreclr.dll', 'resources/sidecar/wwwroot/index.html') {
    if (!(Test-Path -LiteralPath (Join-Path $folder $file) -PathType Leaf)) { throw "Missing packaged file $file." }
}
if ($LocalTest) {
    # Separate instance lock and Chromium data for this source-only test build.
    $main = Join-Path $folder 'resources/app/main.cjs'
    [IO.File]::WriteAllText($main, [IO.File]::ReadAllText($main).Replace("'desktop-v1'", "'desktop-dev'"))
    [IO.File]::WriteAllText((Join-Path $folder '.local-test'), 'Do not distribute')
}
Write-Output (Join-Path $folder 'Studio.Electron.exe')
