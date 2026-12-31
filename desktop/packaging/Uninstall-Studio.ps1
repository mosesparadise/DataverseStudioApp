#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Wpf', 'Avalonia')][string] $HostName,
    [ValidateNotNullOrEmpty()][string] $Sandbox
)

. "$PSScriptRoot\Studio.Package.ps1"

$layout = Get-StudioLayout $HostName $Sandbox
if (!(Test-Path -LiteralPath $layout.Folder)) { throw 'This Studio host is not installed.' }
$previous = Get-StudioPath ($layout.Folder + '.old-' + [guid]::NewGuid().ToString('N'))
Uninstall-StudioPayload $layout $previous
Write-Output "$($layout.Label) uninstalled. User data was retained."
