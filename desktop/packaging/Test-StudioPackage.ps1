#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $PublishedFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $Sandbox
)

. "$PSScriptRoot\Studio.Package.ps1"

function Assert-StudioRefuses([scriptblock] $Action) {
    try { & $Action | Out-Null }
    catch { return }
    throw 'A protected path was accepted.'
}

# Never target an existing installation or start a packaged executable.
$published = Get-StudioPath $PublishedFolder
$candidate = Get-StudioPublishedHost $published
$testRoot = Get-StudioPath (Join-Path $Sandbox ("package test " + [guid]::NewGuid().ToString('N')))
$install = Join-Path $PSScriptRoot 'Install-Studio.ps1'
$remove = Join-Path $PSScriptRoot 'Uninstall-Studio.ps1'
$plan = Get-StudioLayout $candidate $testRoot
if (!$plan.Sandbox -or (Test-Path -LiteralPath $testRoot)) { throw 'Expected a new sandbox.' }
if (($testRoot + '\').StartsWith($published + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose a sandbox outside the published folder.'
}

$first = & $install -PublishedFolder $published -Sandbox $testRoot
$integrationPath = Join-Path $first.Folder '.studio-integration.json'
$state = Get-Content -LiteralPath $integrationPath -Raw | ConvertFrom-Json
$wanted = 'dsv-' + $candidate.ToLowerInvariant()
if (!$first.Sandbox -or $first.Folder -ne $plan.Folder -or $state.Scheme -cne $wanted -or
    $state.Shortcut -ne "Dataverse Studio ($candidate).lnk" -or $state.Command -cne ('"{0}" "%1"' -f $plan.Executable) -or
    (Get-FileHash -LiteralPath $first.Executable).Hash -ne (Get-FileHash -LiteralPath (Join-Path $published "Studio.$candidate.exe")).Hash) {
    throw 'Unexpected host, binary, protocol registration or shortcut.'
}
Assert-StudioRefuses { & $install -PublishedFolder $first.Folder -Sandbox $testRoot }

$foreign = Join-Path $first.Folder 'user-created.txt'
[IO.File]::WriteAllText($foreign, 'preserve me')
Assert-StudioRefuses { & $install -PublishedFolder $published -Sandbox $testRoot }
Assert-StudioRefuses { & $remove -HostName $candidate -Sandbox $testRoot }
if ([IO.File]::ReadAllText($foreign) -cne 'preserve me') { throw 'The foreign file was disturbed.' }
Remove-Item -LiteralPath $foreign

$second = & $install -PublishedFolder $published -Sandbox $testRoot
if ($second.Folder -ne $first.Folder -or $second.Command -cne $first.Command) { throw 'Upgrade target changed.' }
& $remove -HostName $candidate -Sandbox $testRoot | Out-Null
if (Test-Path -LiteralPath $plan.Folder) { throw 'The package was not removed.' }

# An unrelated folder occupying the final path is never an upgrade candidate.
[void][IO.Directory]::CreateDirectory($plan.Folder)
Assert-StudioRefuses { & $install -PublishedFolder $published -Sandbox $testRoot }
Assert-StudioRefuses { & $remove -HostName $candidate -Sandbox $testRoot }
foreach ($empty in @($plan.Folder, $plan.Base, $testRoot)) { [IO.Directory]::Delete($empty, $false) }
Write-Output "$candidate passed file-only install, upgrade, ownership and removal checks."
