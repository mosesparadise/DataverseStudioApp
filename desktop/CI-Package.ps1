#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $OutputRoot,
    [switch] $Smoke
)

. "$PSScriptRoot/packaging/Studio.Package.ps1"
. "$PSScriptRoot/packaging/Build.Policy.ps1"
$root = Get-StudioPath $OutputRoot
$packages = Get-StudioPath (Join-Path $root 'packages')
if (Test-Path -LiteralPath $packages) { throw 'Use a fresh output root. Packages already exist.' }
$uiHash = Get-StudioInventory (Join-Path $PSScriptRoot 'ui/dist')

function Assert-StudioPayload([string] $Name, [string] $Folder) {
    Assert-StudioRuntime $Name $Folder
    $electron = $Name -eq 'Electron'
    $runtime = if ($electron) { Join-Path $Folder 'resources/sidecar' } else { $Folder }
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
    $interactive = [Environment]::UserInteractive -and (Get-Process -Name explorer -ErrorAction SilentlyContinue)
    $webView2 = $Name -ne 'Electron' -and (Get-ChildItem -LiteralPath $runtime -Filter msedgewebview2.exe -File -Recurse -ErrorAction SilentlyContinue)
    Assert-StudioSmokeSupport $Name $interactive $webView2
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
