#Requires -Version 7.2
# Regression tests use disposable files and integration doubles, never an installed host.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Sandbox)

. "$PSScriptRoot/Studio.Package.ps1"
. "$PSScriptRoot/Build.Policy.ps1"

function Assert-StudioFailure([scriptblock] $Action, [string] $Expected) {
    try { & $Action | Out-Null }
    catch {
        if (!$_.Exception.Message.Contains($Expected)) { throw }
        return
    }
    throw "Missing expected failure '$Expected'."
}

$root = Get-StudioPath (Join-Path $Sandbox ("regression-" + [guid]::NewGuid().ToString('N')))
if (Test-Path -LiteralPath $root) { throw 'Expected a new sandbox.' }
foreach ($name in 'Wpf','Avalonia','Electron') {
    Assert-StudioFailure { Assert-StudioSmokeSupport $name $false $true } 'interactive desktop'
    if ($name -ne 'Electron') {
        Assert-StudioFailure { Assert-StudioSmokeSupport $name $true $false } 'WebView2'
    }
    Assert-StudioSmokeSupport $name $true ($name -ne 'Electron')
}

$publish = Join-Path $root 'Wpf'
[void][IO.Directory]::CreateDirectory($publish)
foreach ($name in 'microsoft.json','display.json','environments.bin','OAuth-test.txt','environment-url.txt',
                   'public-client-id.txt','secret.pfx','trace.log','unexpected.txt','evidence.xlsx','case.bin','report.pdf.partial') {
    $file = Join-Path $publish $name
    [IO.File]::WriteAllText($file, 'synthetic')
    Assert-StudioFailure { Get-StudioArchiveFiles 'Wpf' $publish } $name
    Assert-StudioFailure { & "$PSScriptRoot/../Build-Trial.ps1" -OutputRoot $root -PackageOnly } $name
    [IO.File]::Delete($file)
}

function New-TestPayload($Layout, $Folder, $Content) {
    [void][IO.Directory]::CreateDirectory($Folder)
    [IO.File]::WriteAllText((Join-Path $Folder 'synthetic.txt'), $Content)
    [IO.File]::WriteAllText((Join-Path $Folder '.studio-owned'),
        "$($Layout.Scheme)|$($Layout.Sandbox)|$(Get-StudioInventory $Folder)")
}

$layout = Get-StudioLayout Wpf $root
$stage = $layout.Folder + '.stage-' + [guid]::NewGuid().ToString('N')
$old = $layout.Folder + '.old-' + [guid]::NewGuid().ToString('N')

# Exercise the transaction with file-backed doubles for registry and shortcut I/O.
& {
    $protocol = Join-Path $root 'mock-protocol'
    $layout = $layout.PSObject.Copy()
    $layout.Sandbox = $false
    $layout.Shortcut = Join-Path $root 'mock.lnk'
    function Assert-StudioIntegration($Layout, $Installed) {
        if ($Installed -and $failure -eq 'verification') { throw 'verification failed' }
    }
    function New-StudioProtocol($Layout) { [IO.File]::WriteAllText($protocol, $Layout.Command) }
    function Remove-StudioProtocol($Layout) {
        [IO.File]::Delete($protocol)
        if ($failure -eq 'unregister') { throw 'unregister failed' }
    }
    function New-StudioShortcutFile($Layout, $Path) {
        [IO.File]::WriteAllText($Path, 'shortcut')
        if ($failure -eq 'shortcut') { throw 'shortcut failed' }
        if ($failure -eq 'collision') { [IO.File]::WriteAllText($Layout.Shortcut, 'foreign') }
    }
    foreach ($failure in 'shortcut','verification','collision') {
        New-TestPayload $layout $stage 'new'
        $errorText = if ($failure -eq 'collision') { 'shortcut conflict' } else { "$failure failed" }
        Assert-StudioFailure { Install-StudioStage $layout $stage $old $false } $errorText
        if ((Test-Path -LiteralPath $layout.Folder) -or (Test-Path -LiteralPath $protocol)) {
            throw 'Registration rollback left a partial installation.'
        }
        if ($failure -eq 'collision') {
            if ([IO.File]::ReadAllText($layout.Shortcut) -cne 'foreign') { throw 'Foreign shortcut changed.' }
            [IO.File]::Delete($layout.Shortcut)
        }
        if (Test-Path -LiteralPath $layout.Shortcut) { throw 'Unexpected shortcut.' }
    }
    $failure = ''
    New-TestPayload $layout $stage 'working'
    Install-StudioStage $layout $stage $old $false
    $failure = 'unregister'
    Assert-StudioFailure { Uninstall-StudioPayload $layout $old } 'unregister failed'
    if (!(Test-Path -LiteralPath $layout.Folder) -or !(Test-Path -LiteralPath $protocol) -or
        !(Test-Path -LiteralPath $layout.Shortcut)) { throw 'Uninstall rollback failed.' }
    $failure = ''
    Uninstall-StudioPayload $layout $old
}

New-TestPayload $layout $layout.Folder 'original'
$failedMove = $false
try { Install-StudioStage $layout $stage $old $true } catch { $failedMove = $true }
if (!$failedMove -or [IO.File]::ReadAllText((Join-Path $layout.Folder 'synthetic.txt')) -cne 'original') {
    throw 'Upgrade rollback failed.'
}

# The inventory still names this file, but its bytes changed after verification.
& {
    $checkOwner = (Get-Command Assert-StudioOwned).ScriptBlock
    $modified = Join-Path $layout.Folder 'synthetic.txt'
    function Assert-StudioOwned($Layout, $Folder, [switch] $PassThru) {
        & $checkOwner $Layout $Folder -PassThru:$PassThru
        [IO.File]::WriteAllText($modified, 'modified')
    }
    Assert-StudioFailure { Remove-StudioPayload $layout $layout.Folder } 'changed during removal'
    if ([IO.File]::ReadAllText($modified) -cne 'modified') { throw 'Changed file removed.' }
    [IO.File]::WriteAllText($modified, 'original')
}

# Add a file immediately after checking the marker. A second enumeration must never pick it up for deletion.
& {
    $checkOwner = (Get-Command Assert-StudioOwned).ScriptBlock
    $extra = Join-Path $layout.Folder 'added-late.txt'
    function Assert-StudioOwned($Layout, $Folder, [switch] $PassThru) {
        & $checkOwner $Layout $Folder -PassThru:$PassThru
        [IO.File]::WriteAllText($extra, 'preserve')
    }
    $blocked = $false
    try { Remove-StudioPayload $layout $layout.Folder } catch { $blocked = $true }
    if (!$blocked -or [IO.File]::ReadAllText($extra) -cne 'preserve') { throw 'Late file removed.' }
    [IO.File]::Delete($extra)
}
foreach ($empty in @($layout.Folder, $layout.Base, $publish, $root)) { [IO.Directory]::Delete($empty, $false) }
Write-Output 'Startup prerequisites, shared package allowlist, rollback and late-file checks passed.'
