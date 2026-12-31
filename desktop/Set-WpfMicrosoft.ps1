#Requires -Version 7.2
# Per-Windows-user configuration for each desktop host. No credentials or permissions.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Origin,
    [Parameter(Mandatory)][guid]$TenantId,
    [Parameter(Mandatory)][guid]$OrganizationId,
    [Parameter(Mandatory)][guid]$PublicClientId,
    [ValidateSet("WPF","Avalonia","Electron")][string]$HostName = "WPF",
    [ValidateLength(1,80)][ValidatePattern('^[^\p{Cc}\p{Cf}]+\z')][string]$DisplayName,
    [ValidateSet("Metadata","Classify","Detail")][string]$AccessLevel = "Metadata"
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Desktop setup requires Windows.' }
if ($Origin -cnotmatch '\Ahttps://[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.crm(?:[2-8]|1[1245679]|2[012])?\.dynamics\.com/?\z' -or
    [guid]::Empty -in @($TenantId, $OrganizationId, $PublicClientId)) {
    throw 'Supply a commercial HTTPS Dataverse origin and valid tenant, organization and public client IDs.'
}
$directory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) "DataverseStudio.Trial/$HostName/interactive"
$settings = Join-Path $directory 'microsoft.json'
$data = [ordered]@{
    Origin = $Origin.TrimEnd('/')
    TenantId = $TenantId.ToString('D')
    OrganizationId = $OrganizationId.ToString('D')
    PublicClientId = $PublicClientId.ToString('D')
}
function Save-DesktopSettings([string]$Path, [string]$Json, [bool]$Replace) {
    $temporary = Join-Path $directory ([guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::WriteAllText($temporary, $Json)
        [IO.File]::Move($temporary, $Path, $Replace)
    } finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
}
function Test-ExistingPins([string]$Path) {
    if (!(Test-Path -LiteralPath $Path)) { return $false }
    $previous = [IO.File]::ReadAllText($Path) | ConvertFrom-Json -AsHashtable
    foreach ($key in $data.Keys) {
        if ($previous[$key] -cne $data[$key]) {
            throw 'Different settings already exist. Review the local interactive settings before replacing them.'
        }
    }
    if ($Path -eq $settings -and $previous.Count -ne 4) { throw 'Review unexpected local Microsoft settings.' }
    return $true
}
$display = Join-Path $directory 'display.json'
$existing = Test-ExistingPins $settings
$hasDisplay = Test-ExistingPins $display
[void][IO.Directory]::CreateDirectory($directory)
if (!$existing) { Save-DesktopSettings $settings ($data | ConvertTo-Json) $false }
if ($PSBoundParameters.ContainsKey('DisplayName') -or $PSBoundParameters.ContainsKey('AccessLevel')) {
    $data.DisplayName = if ($DisplayName) { $DisplayName } else { ([uri]$Origin).Host }
    $data.AccessLevel = switch ($AccessLevel) { 'Detail' { 'Detail' } 'Classify' { 'Classify' } default { 'Metadata' } }
    Save-DesktopSettings $display ($data | ConvertTo-Json) $hasDisplay
}
Write-Output "$HostName configured for Microsoft sign-in. Restart the app to load the settings."
