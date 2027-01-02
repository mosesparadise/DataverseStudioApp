#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string] $PublishDir)

$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath $PublishDir -Force).FullName

function Assert-PublishedFile([string] $RelativePath) {
    $file = Get-Item -LiteralPath (Join-Path $root $RelativePath) -Force
    if ($file.PSIsContainer -or !$file.Length) { throw "Missing or empty package file $RelativePath" }
}

# Match files and extensions precisely. The runtime needs SQLite and Azure Key Vault assemblies.
$blocked = @(
    '(^|/)(node_modules|tests?|fixtures?|prototype|examples|\.git)(/|$)'
    '(^|/)(\.env.*|\.npmrc|appsettings\..+\.json|secrets\.json|credentials\.json|key-[\da-f-]+\.xml)$'
    '^.+/appsettings\.json$'
    '\.(pfx|p12|pem|key|cards|db|sqlite3?)(-wal|-shm|-journal|\.tmp)?$'
    '(^|/)(.*\.Tests\.dll|.*\.test\.mjs|.*fixture.*|application-flow\.js|audit-admin-flow\.js|Dataverse-Studio.*\.html)$'
    '(^|/)([\da-f]{64}\.bin.*|.*\.partial|audit\.db.*)$'
) -join '|'
foreach ($item in Get-ChildItem -LiteralPath $root -Force -Recurse) {
    $relative = [IO.Path]::GetRelativePath($root, $item.FullName).Replace('\', '/')
    if ($item.LinkType -or $relative -match $blocked) { throw "Unexpected package entry $relative" }
}

foreach ($file in @('Studio.Web.dll', 'Studio.Web.deps.json', 'Studio.Web.runtimeconfig.json',
                    'Studio.Dataverse.dll', 'Studio.Correlation.dll', 'Studio.Audit.dll', 'appsettings.json',
                    'docs/Live-Setup.md', 'wwwroot/index.html', 'wwwroot/studio.svg')) {
    Assert-PublishedFile $file
}

$config = Get-Content -LiteralPath (Join-Path $root 'appsettings.json') -Raw
if ($config -match '"(ClientSecret|Password|Thumbprint|PrivateKey|AccessToken)"\s*:\s*"[^"]+') {
    throw 'The published configuration must leave credentials and signing identities unset.'
}

$html = Get-Content -LiteralPath (Join-Path $root 'wwwroot/index.html') -Raw
$assets = [regex]::Matches($html, '(?:src|href)=["''](/assets/[^"'']+)["'']') |
    ForEach-Object { $_.Groups[1].Value }
if (!($assets -match '\.js$') -or !($assets -match '\.css$')) {
    throw 'Expected Vite JavaScript and CSS references in the published index.'
}
foreach ($asset in $assets) {
    if ($asset -cnotmatch '^/assets/[\w.-]+-[\w-]{8,}\.(js|css)$') { throw 'Unexpected client asset reference.' }
    Assert-PublishedFile "wwwroot$asset"
}

$markers = 'test-secret-marker', 'test-csrf', 'support@customer.example'
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root 'wwwroot') -Recurse -File -Filter '*.js') {
    if (Select-String -LiteralPath $file.FullName -SimpleMatch -Pattern $markers -Quiet) {
        throw 'The published JavaScript includes a browser test fixture.'
    }
}
Write-Output 'Studio package checks passed.'
