#Requires -Version 7.2
# Shared by Build-Trial and CI-Package. Both source Studio.Package.ps1 first.
function Assert-StudioSmokeSupport([string] $Name, [bool] $Interactive, [bool] $WebView2) {
    if (!$Interactive) { throw "$Name startup requires an interactive desktop." }
    if ($Name -ne 'Electron' -and !$WebView2) { throw "$Name startup requires the WebView2 runtime." }
}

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

function Assert-StudioRuntime([string] $Name, [string] $Folder) {
    $electron = $Name -eq 'Electron'
    $assembly = if ($electron) { 'Studio.Electron.Host' } else { "Studio.$Name" }
    $runtime = if ($electron) { Join-Path $Folder 'resources/sidecar' } else { $Folder }
    $required = @("$assembly.exe", "$assembly.dll", "$assembly.runtimeconfig.json", "$assembly.deps.json",
        'coreclr.dll', 'Studio.Desktop.dll', 'Studio.Identity.dll', 'Studio.Dataverse.dll', 'Studio.Correlation.dll', 'Studio.Audit.dll',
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
    $guide = Get-StudioPath (Join-Path $PSScriptRoot '../Connect.md')
    $files.Add('Connect.md', (Get-Item -LiteralPath $guide).FullName)
    if (!$sidecar) {
        foreach ($script in 'README.md','Studio.Package.ps1','Install-Studio.ps1','Uninstall-Studio.ps1','Test-StudioPackage.ps1') {
            $files.Add("packaging/$script", (Get-Item -LiteralPath "$PSScriptRoot/$script").FullName)
        }
    }
    return ,$files
}
