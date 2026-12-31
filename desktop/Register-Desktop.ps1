#Requires -Version 7.2
# Creates a separate development registration. No credentials, role grants or consent.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid] $TenantId,
    [switch] $Create
)
$ErrorActionPreference = 'Stop'
$directory = az account show --query tenantId --output tsv --only-show-errors
if ($LASTEXITCODE -or !$directory -or $directory -ne $TenantId.ToString('D')) {
    throw 'The signed-in Azure directory must match TenantId.'
}

$name = 'Dataverse Studio - Development - Desktop'
$resource = '00000007-0000-0000-c000-000000000000'
$permission = '78ce3f0f-a1ce-49c2-8cde-64b5c0896db4'
$graph = 'https://graph.microsoft.com/v1.0'

function Invoke-StudioDirectoryChange([string]$Verb, [string]$Path, [hashtable]$Data) {
    $file = New-TemporaryFile
    try {
        $Data | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $file.FullName -Encoding utf8NoBOM
        $response = az rest --method $Verb --url "$graph/$Path" --headers 'Content-Type=application/json' --body "@$($file.FullName)" --output json --only-show-errors
        if ($LASTEXITCODE) { throw "Entra rejected the $Verb request. Recheck the app before retrying." }
        if ($response) { $response | ConvertFrom-Json }
    } finally { Remove-Item -LiteralPath $file.FullName }
}

$apps = az ad app list --filter "displayName eq '$name'" --only-show-errors -o json
if ($LASTEXITCODE) { throw 'Registration lookup failed.' }
$found = @($apps | ConvertFrom-Json)
if ($found.Count -gt 1) { throw 'More than one registration has the development display name.' }
if (!$found.Count) {
    if (!$Create) { throw 'No desktop registration found. Use -Create only in the intended development directory.' }
    $app = Invoke-StudioDirectoryChange post applications @{
        displayName = $name
        signInAudience = 'AzureADMultipleOrgs'
        isFallbackPublicClient = $false
        publicClient = @{ redirectUris = @('http://localhost') }
        requiredResourceAccess = @(@{resourceAppId = $resource; resourceAccess = @(@{id = $permission; type = 'Scope'})})
    }
    $client = [guid]::Parse($app.appId)
    $objectId = [guid]::Parse($app.id)
    $wam = "ms-appx-web://microsoft.aad.brokerplugin/$client"
    # The broker callback depends on the client ID returned by the preceding create.
    Invoke-StudioDirectoryChange patch "applications/$objectId" @{
        publicClient = @{ redirectUris = @('http://localhost', $wam) }
    } | Out-Null
    $app = az ad app show --id $objectId --only-show-errors -o json | ConvertFrom-Json
    if ($LASTEXITCODE) { throw 'Cannot verify the desktop registration.' }
} else { $app = $found[0] }

$client = [guid]::Parse($app.appId)
$redirects = @('http://localhost', "ms-appx-web://microsoft.aad.brokerplugin/$client")
$grant = $app.requiredResourceAccess
if ($app.displayName -ne $name -or $app.signInAudience -ne 'AzureADMultipleOrgs' -or
    $app.isFallbackPublicClient -or $app.passwordCredentials.Count -or $app.keyCredentials.Count -or
    $app.web.redirectUris.Count -or $app.spa.redirectUris.Count -or
    $app.web.implicitGrantSettings.enableAccessTokenIssuance -or $app.web.implicitGrantSettings.enableIdTokenIssuance -or
    $app.publicClient.redirectUris.Count -ne 2 -or (Compare-Object $app.publicClient.redirectUris $redirects) -or
    $grant.Count -ne 1 -or $grant[0].resourceAppId -ne $resource -or $grant[0].resourceAccess.Count -ne 1 -or
    $grant[0].resourceAccess[0].id -ne $permission -or $grant[0].resourceAccess[0].type -ne 'Scope') {
    throw 'Unexpected desktop registration settings. Review the registration manually. Existing apps are never overwritten.'
}

# A Graph-created registration needs its home-directory enterprise application.
$principals = az ad sp list --filter "appId eq '$client'" --only-show-errors -o json
if ($LASTEXITCODE) { throw 'Cannot check the enterprise application.' }
$local = @($principals | ConvertFrom-Json)
if (!$local.Count -and $Create) {
    $local = @(Invoke-StudioDirectoryChange post servicePrincipals @{appId = $client.ToString('D')})
}
if ($local.Count -ne 1 -or $local[0].appId -ne $client.ToString('D') -or !$local[0].accountEnabled) {
    throw 'The development enterprise application is unavailable.'
}
[pscustomobject]@{
    PublicClientId = $client
    Audience = $app.signInAudience
    Redirects = $app.publicClient.redirectUris.Count
    DelegatedPermission = 'Dynamics CRM user_impersonation'
    Credentials = $app.passwordCredentials.Count + $app.keyCredentials.Count
}
