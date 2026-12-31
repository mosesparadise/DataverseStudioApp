#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Wpf', 'Avalonia')][string] $HostName,
    [ValidateNotNullOrEmpty()][string] $Sandbox
)

. "$PSScriptRoot\Studio.Package.ps1"

$layout = Get-StudioLayout $HostName $Sandbox
if (!(Test-Path -LiteralPath $layout.Folder)) { throw 'This Studio host is not installed.' }
Assert-StudioOwned $layout $layout.Folder
Unregister-StudioIntegration $layout
Remove-StudioPayload $layout $layout.Folder
Write-Output "$($layout.Label) uninstalled. User data was retained."
