#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $OutputRoot,
    [switch] $Smoke
)

. "$PSScriptRoot/packaging/Studio.Package.ps1"
$root = Get-StudioPath $OutputRoot
$packages = Get-StudioPath (Join-Path $root 'packages')
if (Test-Path -LiteralPath $packages) { throw 'Use a fresh output root. Packages already exist.' }
$uiHash = Get-StudioInventory (Join-Path $PSScriptRoot 'ui/dist')

function Assert-StudioLiveAssembly([string] $Path) {
    # Inspect the manifest without loading or executing the candidate.
    $stream = [IO.File]::OpenRead($Path)
    try {
        $reader = [Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($reader)
            foreach ($handle in $metadata.ManifestResources) {
                $name = $metadata.GetString($metadata.GetManifestResource($handle).Name)
                if ($name -match '(traces|tenants|example|sample|fixture|exception\.txt)') {
                    throw "Forbidden embedded sample in Studio.Desktop.dll: $name"
                }
            }
        } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}

function Assert-StudioPayload([string] $Name, [string] $Folder) {
    $electron = $Name -eq 'Electron'
    $assembly = if ($electron) { 'Studio.Electron.Host' } else { "Studio.$Name" }
    $runtime = if ($electron) { Join-Path $Folder 'resources/sidecar' } else { $Folder }
    $required = @("$assembly.exe", "$assembly.dll", "$assembly.runtimeconfig.json", "$assembly.deps.json",
        'coreclr.dll', 'Studio.Desktop.dll', 'Studio.Identity.dll', 'Studio.Dataverse.dll', 'Studio.Correlation.dll',
        'Microsoft.Identity.Client.Broker.dll', 'msalruntime.dll', 'wwwroot/index.html')
    foreach ($file in $required) {
        $entry = Get-Item -LiteralPath (Join-Path $runtime $file)
        if ($entry.PSIsContainer -or !$entry.Length) { throw "Missing runtime file $Name/$file." }
    }
    $deps = Get-Content -LiteralPath (Join-Path $runtime "$assembly.deps.json") -Raw | ConvertFrom-Json
    if ($deps.runtimeTarget.name -notlike '*/win-x64') { throw "$Name is not a Windows x64 publish." }
    $desktopAssembly = Join-Path $runtime 'Studio.Desktop.dll'
    Assert-StudioLiveAssembly $desktopAssembly
    # Debug-only configuration branches must not be reachable from the published host.
    $bytes = [IO.File]::ReadAllBytes($desktopAssembly)
    foreach ($alignment in 0,1) {
        if ([Text.Encoding]::Unicode.GetString($bytes,$alignment,$bytes.Length-$alignment).Contains('DataverseStudio.Trial')) {
            throw "Local test build cannot be packaged for distribution."
        }
    }
    if ((Get-StudioInventory (Join-Path $runtime 'wwwroot')) -cne $uiHash) {
        throw "$Name does not have the exact UI built from this checkout."
    }
    if ($electron) {
        foreach ($file in 'Studio.Electron.exe','resources/app/package.json','resources/app/main.cjs',
                         'resources/app/preload.cjs','resources/app/policy.cjs') {
            if (!(Test-Path -LiteralPath (Join-Path $Folder $file) -PathType Leaf)) { throw "Missing Electron file $file." }
        }
    } else {
        & "$PSScriptRoot/packaging/Test-StudioPackage.ps1" -PublishedFolder $Folder -Sandbox (Join-Path $root 'sandbox')
    }
}

function Invoke-StudioStartupCheck([string] $Name, [string] $Folder) {
    $runtime = Join-Path ${env:ProgramFiles(x86)} 'Microsoft/EdgeWebView/Application'
    if (![Environment]::UserInteractive -or !(Get-Process -Name explorer -ErrorAction SilentlyContinue)) {
        Write-Warning "$Name startup skipped. This runner has no interactive desktop."
        return
    }
    if ($Name -ne 'Electron' -and !(Get-ChildItem -LiteralPath $runtime -Filter msedgewebview2.exe -File -Recurse -ErrorAction SilentlyContinue)) {
        Write-Warning "$Name startup skipped. System WebView2 runtime unavailable."
        return
    }
    $report = Join-Path $env:LOCALAPPDATA "DataverseStudio.Desktop/$Name/smoke/result.json"
    $before = [IO.File]::GetLastWriteTimeUtc($report)
    $process = Start-Process -FilePath (Join-Path $Folder "Studio.$Name.exe") -WorkingDirectory $Folder -ArgumentList '--smoke' -WindowStyle Hidden -PassThru
    try {
        if (!$process.WaitForExit(90000)) { throw "$Name disconnected startup timed out." }
        if ($process.ExitCode -ne 0 -or [IO.File]::GetLastWriteTimeUtc($report) -le $before) {
            throw "$Name did not return a fresh startup report."
        }
    } finally { $process.Dispose() }
    $run = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json -AsHashtable
    if ($run.candidate -ne $Name -or $run.mode -ne 'smoke' -or $run.result.Contains('error')) {
        throw "$Name reported a startup failure."
    }
    foreach ($check in 'emptySession','noCredentials','setupGuidance','signInDisabled','themeToggle','zoomControls') {
        if ($run.result.checks -cnotcontains $check) { throw "$Name did not pass $check." }
    }
    Write-Host "$Name passed the disconnected startup checks."
}

function Get-StudioArchiveFiles([string] $Name, [string] $Folder) {
    $files = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    $sidecar = $Name -eq 'Electron'
    $assembly = if ($sidecar) { 'Studio.Electron.Host' } else { "Studio.$Name" }
    foreach ($entry in Get-StudioEntries $Folder) {
        $relative = [IO.Path]::GetRelativePath($Folder, $entry.FullName).Replace('\','/')
        if ($relative -match '(^|/)(\.|node_modules|__tests__|tests?(/|$)|examples?(/|$)|samples?(/|$)|fixtures?(/|$)|prototype(/|$))' -or
            $entry.Name -match '(\.tests?\.|\.spec\.|\.sample\.|\.fixture\.|^appsettings|^(microsoft|display|environments?|connections?)\.json$|^(public-client-id|environment-url|OAuth-test)\.txt$|^environments?\.bin|^secrets\.|^credentials\.)') {
            throw "Forbidden package entry $Name/$relative."
        }
        if ($entry.PSIsContainer) { continue }
        $payload = $relative
        if ($sidecar) {
            if ($relative.StartsWith('resources/sidecar/')) {
                $payload = $relative.Substring('resources/sidecar/'.Length)
            } elseif ($relative -notmatch '^(Studio\.Electron\.exe|resources/app/(main\.cjs|preload\.cjs|policy\.cjs|package\.json)|locales/[\w-]+\.pak|[\w.-]+\.(pak|dll)|icudtl\.dat|LICENSE|LICENSES\.chromium\.html|version|snapshot_blob\.bin|v8_context_snapshot\.bin|vk_swiftshader_icd\.json)$') {
                throw "Unexpected Electron payload $relative."
            } else { $payload = $null }
        }
        # The only .NET JSON files are host runtime and dependency manifests.
        if ($payload -and $payload -notin @("$assembly.exe","$assembly.runtimeconfig.json","$assembly.deps.json",'createdump.exe') -and
            $payload -notmatch '^(([\w.-]+/)*[\w.-]+\.dll|Microsoft\.Web\.WebView2\.[\w.]+\.xml|wwwroot/index\.html|wwwroot/assets/[\w.-]+\.(js|css))$') {
            throw "Unexpected .NET payload $relative."
        }
        $files.Add("app/$relative", $entry.FullName)
    }
    $guide = Get-StudioPath (Join-Path $PSScriptRoot 'Connect.md')
    $files.Add('Connect.md', (Get-Item -LiteralPath $guide).FullName)
    if (!$sidecar) {
        foreach ($script in 'README.md','Studio.Package.ps1','Install-Studio.ps1','Uninstall-Studio.ps1','Test-StudioPackage.ps1') {
            $files.Add("packaging/$script", (Get-Item -LiteralPath "$PSScriptRoot/packaging/$script").FullName)
        }
    }
    return ,$files
}

function Write-StudioArchive([string] $Name, $Files) {
    $folder = Join-Path $packages $Name
    [void][IO.Directory]::CreateDirectory($folder)
    $leaf = "DataverseStudio.$Name-win-x64.zip"
    $path = Join-Path $folder $leaf
    $zip = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $Files.GetEnumerator()) {
            $entry = $zip.CreateEntry($file.Key)
            $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
            $destination = $entry.Open()
            try {
                $source = [IO.File]::OpenRead($file.Value)
                try { $source.CopyTo($destination) } finally { $source.Dispose() }
            } finally { $destination.Dispose() }
        }
    } finally { $zip.Dispose() }
    $digest = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$path.sha256", "$digest  $leaf`n", [Text.Encoding]::ASCII)
    Write-Host "$leaf  $digest"
}

# No uploads occur unless every host validates successfully.
$archives = @{}
foreach ($name in 'Wpf','Avalonia','Electron') {
    $folder = Get-StudioPath (Join-Path $root $name)
    $archives[$name] = Get-StudioArchiveFiles $name $folder
    Assert-StudioPayload $name $folder
    if ($Smoke) { Invoke-StudioStartupCheck $name $folder }
}
foreach ($name in 'Wpf','Avalonia','Electron') { Write-StudioArchive $name $archives[$name] }
