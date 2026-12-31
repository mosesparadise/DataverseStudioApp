#Requires -Version 7.2
<#
.SYNOPSIS
Build both Windows trial hosts from one viewer and create two unsigned ZIPs.
.EXAMPLE
./desktop/Build-Trial.ps1
.EXAMPLE
./desktop/Build-Trial.ps1 -OutputRoot 'C:\Builds\Trial' -PackageOnly
Package existing Wpf and Avalonia publish directories without invoking npm, Node or .NET.
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()][string] $OutputRoot = (Join-Path $PSScriptRoot '../artifacts/comparison/Windows'),
    [switch] $PackageOnly
)

. "$PSScriptRoot/packaging/Studio.Package.ps1"
if (!$IsWindows) { throw 'Build the Windows trial on Windows.' }

# Keep order and timestamps stable across repackaging of the same publish outputs.
function Write-StudioTrialArchive([string] $Destination, [Collections.Generic.SortedDictionary[string,string]] $Files) {
    $temp = "$Destination.$([guid]::NewGuid().ToString('N')).partial"
    $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        try {
            foreach ($item in $Files.GetEnumerator()) {
                $entry = $zip.CreateEntry($item.Key, [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
                $inputFile = [IO.File]::OpenRead($item.Value)
                try {
                    $stream = $entry.Open()
                    try { $inputFile.CopyTo($stream) } finally { $stream.Dispose() }
                } finally { $inputFile.Dispose() }
            }
        } finally { $zip.Dispose() }
        [IO.File]::Move($temp, $Destination, $false)
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
}

$root = Get-StudioPath $OutputRoot
$targets = foreach ($name in 'Wpf', 'Avalonia') {
    $folder = Get-StudioPath (Join-Path $root $name)
    $archive = Join-Path $root "DataverseStudio.$name-win-x64.zip"
    if (Test-Path -LiteralPath $archive) { throw "Archive already exists. Choose a fresh output root. $archive" }
    if (!$PackageOnly -and (Test-Path -LiteralPath $folder)) {
        throw "Publish folder already exists. Choose a fresh output root or use -PackageOnly. $folder"
    }
    [pscustomobject]@{
        Name = $name
        Folder = $folder
        Archive = $archive
        Files = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    }
}

if (!$PackageOnly) {
    [void][IO.Directory]::CreateDirectory($root)
    npm.cmd --prefix (Join-Path $PSScriptRoot '../src/Studio.Client') ci --no-audit
    if ($LASTEXITCODE) { throw 'Failed to install the locked client dependencies.' }
    node (Join-Path $PSScriptRoot 'ui/build.mjs')
    if ($LASTEXITCODE) { throw 'Failed to build the trial viewer.' }
    foreach ($target in $targets) {
        $project = Join-Path $PSScriptRoot "Studio.$($target.Name)/Studio.$($target.Name).csproj"
        dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $target.Folder
        if ($LASTEXITCODE) { throw "Publish failed for $($target.Name)." }
    }
}

# Validate both inputs before creating either archive. The shared installer helpers
# reject reparse points and hash the full relative directory and file inventory.
$viewerHash = if (!$PackageOnly) { Get-StudioInventory (Join-Path $PSScriptRoot 'ui/dist') }
foreach ($target in $targets) {
    $folder = $target.Folder
    foreach ($file in Get-StudioEntries $folder) {
        if ($file.Name -match '^(\.studio-owned|\.studio-integration\.json|\.git|node_modules|\.env.*|secrets\.json)$|\.(pfx|p12|pem|key|db|sqlite|lnk)$') {
            throw "Unexpected publish content: $($file.Name)"
        }
        if (!$file.PSIsContainer) {
            $relative = [IO.Path]::GetRelativePath($folder, $file.FullName).Replace('\', '/')
            $target.Files.Add("app/$relative", $file.FullName)
        }
    }
    if ((Get-StudioPublishedHost $folder) -cne $target.Name) { throw "Wrong Studio host in $folder." }
    $deps = Get-Content -LiteralPath (Join-Path $folder "Studio.$($target.Name).deps.json") -Raw | ConvertFrom-Json
    if ($deps.runtimeTarget.name -notlike '*/win-x64' -or !$target.Files.ContainsKey('app/coreclr.dll')) {
        throw "Expected a self-contained Windows x64 publish in $folder."
    }
    $hash = Get-StudioInventory (Join-Path $folder 'wwwroot')
    if (!$viewerHash) { $viewerHash = $hash }
    if ($hash -cne $viewerHash) { throw 'The published viewer files differ. Rebuild both hosts together.' }
    foreach ($script in 'README.md', 'Studio.Package.ps1', 'Install-Studio.ps1', 'Uninstall-Studio.ps1', 'Test-StudioPackage.ps1') {
        $path = Get-StudioPath (Join-Path $PSScriptRoot "packaging/$script")
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing packaging file $script." }
        $target.Files.Add("packaging/$script", $path)
    }
}

foreach ($target in $targets) {
    Write-StudioTrialArchive -Destination $target.Archive -Files $target.Files
    [pscustomobject]@{
        HostName = $target.Name
        PublishedFolder = $target.Folder
        Archive = $target.Archive
        ArchiveBytes = (Get-Item -LiteralPath $target.Archive).Length
        SHA256 = (Get-FileHash -LiteralPath $target.Archive -Algorithm SHA256).Hash
        ViewerInventorySHA256 = $viewerHash
    }
}
