#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][guid] $TenantId)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../src/Studio.Web'
$tenant = az account show --query tenantId --output tsv --only-show-errors
if ($LASTEXITCODE -or $tenant -ne $TenantId.ToString())
{
    throw 'Select the requested Azure CLI tenant first.'
}

$resource = '00000007-0000-0000-c000-000000000000'
$scope = '78ce3f0f-a1ce-49c2-8cde-64b5c0896db4'
foreach ($role in 'Owner', 'Connector')
{
    $name = "Dataverse Studio - Development - $role"
    $route = if ($role -eq 'Owner')
    {
        'studio'
    }
    else
    {
        'connector'
    }
    $redirects = @("https://localhost:7243/signin-$route", "https://localhost:7243/consent/$route")
    $permissions = @()
    if ($role -eq 'Connector')
    {
        $permissions = @(@{ resourceAppId = $resource; resourceAccess = @(@{ id = $scope; type = 'Scope' }) })
    }
    $existing = az ad app list --filter "displayName eq '$name'" --output json --only-show-errors
    if ($LASTEXITCODE)
    {
        throw 'Application lookup failed.'
    }
    $apps = @($existing | ConvertFrom-Json)
    if ($apps.Count -gt 1)
    {
        throw "Ambiguous $role registrations."
    }
    if ($apps.Count -eq 0)
    {
        $cert = New-SelfSignedCertificate -Subject "CN=$name" -CertStoreLocation 'Cert:\CurrentUser\My' -KeyAlgorithm RSA -KeyLength 3072 -KeyExportPolicy NonExportable -KeySpec Signature -KeyUsage DigitalSignature -HashAlgorithm SHA256 -NotAfter (Get-Date).AddMonths(6)
        $body = @{
            displayName = $name
            signInAudience = 'AzureADMultipleOrgs'
            isFallbackPublicClient = $false
            web = @{ redirectUris = $redirects; implicitGrantSettings = @{ enableAccessTokenIssuance = $false; enableIdTokenIssuance = $false } }
            requiredResourceAccess = $permissions
            keyCredentials = @(@{
                type = 'AsymmetricX509Cert'
                usage = 'Verify'
                key = [Convert]::ToBase64String($cert.RawData)
                displayName = $name
                startDateTime = $cert.NotBefore.ToUniversalTime().ToString('o')
                endDateTime = $cert.NotAfter.ToUniversalTime().ToString('o')
            })
        }
        $tmp = New-TemporaryFile
        try
        {
            $body | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $tmp.FullName -Encoding utf8NoBOM
            $result = az rest --method post --url https://graph.microsoft.com/v1.0/applications --body "@$( $tmp.FullName )" --headers 'Content-Type=application/json' --output json --only-show-errors
            if ($LASTEXITCODE)
            {
                throw "Could not register $role."
            }
            $app = $result | ConvertFrom-Json
        }
        finally
        {
            Remove-Item -LiteralPath $tmp.FullName
        }
    }
    else
    {
        $app = $apps[0]
    }
    $grants = $app.requiredResourceAccess
    if ($app.signInAudience -ne 'AzureADMultipleOrgs' -or
            $app.web.redirectUris.Count -ne 2 -or (Compare-Object $app.web.redirectUris $redirects) -or
            $app.web.implicitGrantSettings.enableAccessTokenIssuance -or $app.web.implicitGrantSettings.enableIdTokenIssuance -or
            $app.passwordCredentials.Count -or $app.isFallbackPublicClient -or $app.keyCredentials.Count -ne 1 -or
            $grants.Count -ne $permissions.Count -or
            ($role -eq 'Connector' -and ($grants[0].resourceAppId -ne $resource -or $grants[0].resourceAccess.Count -ne 1 -or
                    $grants[0].resourceAccess[0].id -ne $scope -or $grants[0].resourceAccess[0].type -ne 'Scope')))
    {
        throw "$role has unexpected settings. No existing registration will be overwritten."
    }
    $thumb = $app.keyCredentials[0].customKeyIdentifier
    if ($thumb -notmatch '^[a-fA-F0-9]{40}$') {
        $thumb = [Convert]::ToHexString([Convert]::FromBase64String($thumb))
    }
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$thumb"
    if (!$cert.HasPrivateKey -or $cert.NotAfter -le (Get-Date))
    {
        throw "Missing or expired $role client certificate."
    }
    foreach ($setting in @{ ClientId = $app.appId; Thumbprint = $thumb }.GetEnumerator())
    {
        dotnet user-secrets set "Studio:$( $role ):$( $setting.Key )" $setting.Value --project $project | Out-Null
        if ($LASTEXITCODE)
        {
            throw "Could not configure local $role settings."
        }
    }
    Write-Output "$role configured. Certificate expires $($cert.NotAfter.ToString('yyyy-MM-dd') )."
}
