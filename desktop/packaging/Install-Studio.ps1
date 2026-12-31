#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $PublishedFolder,
    [ValidateNotNullOrEmpty()][string] $Sandbox
)

. "$PSScriptRoot\Studio.Package.ps1"

$source = Get-StudioPath $PublishedFolder
$name = Get-StudioPublishedHost $source
$layout = Get-StudioLayout $name $Sandbox
$target = $layout.Folder
if (($target + '\').StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase) -or
    ($source + '\').StartsWith($target + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Published folder and install folder must be separate.'
}
$upgrading = Test-Path -LiteralPath $target
if ($upgrading) { Assert-StudioOwned $layout $target }
Assert-StudioIntegration $layout $upgrading

$entries = @(Get-StudioEntries $source)
foreach ($entry in $entries) {
    if ($entry.Name -match '^(\.studio-owned|\.studio-integration\.json|\.git|node_modules|\.env.*|secrets\.json|microsoft\.json|display\.json|environments?\.json|environments?\.bin.*|connections?\.json)$|\.(pfx|p12|pem|key|db|sqlite|lnk)$') {
        throw "Unexpected publish content: $($entry.Name)"
    }
}

$stage = Get-StudioPath ($target + '.stage-' + [guid]::NewGuid().ToString('N'))
$previous = Get-StudioPath ($target + '.old-' + [guid]::NewGuid().ToString('N'))
if ((Test-Path -LiteralPath $stage) -or (Test-Path -LiteralPath $previous)) { throw 'Staging path unavailable.' }
[void][IO.Directory]::CreateDirectory($stage)
foreach ($entry in $entries) {
    $relative = [IO.Path]::GetRelativePath($source, $entry.FullName)
    $destination = Join-Path $stage $relative
    if ($entry.PSIsContainer) { [void][IO.Directory]::CreateDirectory($destination) }
    else { [IO.File]::Copy($entry.FullName, $destination, $false) }
}
if ($layout.Sandbox) {
    $integration = $layout | Select-Object Scheme, Command, Shortcut, Executable | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $stage '.studio-integration.json'), $integration)
}
$marker = "$($layout.Scheme)|$($layout.Sandbox)|$(Get-StudioInventory $stage)"
[IO.File]::WriteAllText((Join-Path $stage '.studio-owned'), $marker)
Assert-StudioOwned $layout $stage

# Keep the shortcut and protocol stable across upgrades. Never overwrite an existing folder.
if ($upgrading) {
    Assert-StudioOwned $layout $target
    [IO.Directory]::Move($target, $previous)
}
try {
    [IO.Directory]::Move($stage, $target)
} catch {
    if ($upgrading -and !(Test-Path -LiteralPath $target)) { [IO.Directory]::Move($previous, $target) }
    throw
}
if ($upgrading) { Remove-StudioPayload $layout $previous }
else { Register-StudioIntegration $layout }
$layout
