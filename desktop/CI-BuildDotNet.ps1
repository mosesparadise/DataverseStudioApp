#Requires -Version 7.2
[CmdletBinding()]
param([switch] $RunTests)

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Desktop validation needs a Windows runner.' }
# These projects live outside the web solution. Build each entry point and its
# project references from a clean checkout after CodeQL initialization.
foreach ($project in 'Studio.Wpf','Studio.Avalonia','Studio.Electron','Studio.Identity.Tests','Studio.Desktop.Tests','Studio.Audit.Tests') {
    $root = if ($project -eq 'Studio.Audit.Tests') { Join-Path $PSScriptRoot '../tests' } else { $PSScriptRoot }
    $path = Join-Path $root "$project/$project.csproj"
    dotnet restore $path -p:NuGetAudit=true -p:NuGetAuditMode=all '-warnaserror:NU1900,NU1903,NU1904,NU1905'
    if ($LASTEXITCODE) { throw "Restore or vulnerability check failed for $project." }
    dotnet build $path -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
    if ($LASTEXITCODE) { throw "Build failed for $project." }
    if ($RunTests -and $project.EndsWith('.Tests')) {
        dotnet test $path -c Release --no-build
        if ($LASTEXITCODE) { throw "Tests failed for $project." }
    }
}
