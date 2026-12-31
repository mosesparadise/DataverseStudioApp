#Requires -Version 7.2
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-StudioPath([string] $Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw 'Provide a local folder.' }
    $local = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    $full = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($local))
    if ($full -notmatch '^[a-z]:\\[^:]+$' -or $full -match '[ .](\\|$)' -or $full.Contains('"')) {
        throw 'Studio requires a local drive path below the drive root.'
    }
    for ($entry = [IO.DirectoryInfo]::new($full); $entry; $entry = $entry.Parent) {
        if ((Test-Path -LiteralPath $entry.FullName) -and
            ((Get-Item -LiteralPath $entry.FullName -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Symbolic links, junctions and reparse points are unsupported.'
        }
    }
    return $full
}

function Get-StudioLayout([string] $HostName, [string] $Sandbox) {
    if (-not $IsWindows) { throw 'Run these scripts on Windows.' }
    $name = switch ($HostName) {
        'Wpf' { 'Wpf' }
        'Avalonia' { 'Avalonia' }
        default { throw 'Unknown Studio host.' }
    }
    $isTest = $Sandbox.Length -gt 0
    if ($isTest) {
        $testRoot = Get-StudioPath $Sandbox
        $base = Get-StudioPath (Join-Path $testRoot 'SimulatedPrograms')
    } else {
        $base = Get-StudioPath (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs')
    }
    $folder = Get-StudioPath (Join-Path $base "DataverseStudio.$name")
    $exe = Join-Path $folder "Studio.$name.exe"
    $scheme = 'dsv-' + $name.ToLowerInvariant()
    $label = "Dataverse Studio ($name)"
    $link = "$label.lnk"
    if (!$isTest) { $link = Get-StudioPath (Join-Path ([Environment]::GetFolderPath('Programs')) $link) }
    return [pscustomobject]@{
        Sandbox = $isTest
        Base = $base
        Folder = $folder
        Executable = $exe
        Name = $name
        Label = $label
        Shortcut = $link
        Scheme = $scheme
        Key = "Software\Classes\$scheme"
        Command = '"{0}" "%1"' -f $exe
    }
}

# Enumerate one level at a time. Never traverse a link, even when the source is supplied by the user.
function Get-StudioEntries([string] $Root) {
    foreach ($item in Get-ChildItem -LiteralPath $Root -Force) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $item.Name -match '[ .]$') {
            throw "Unsafe package entry: $($item.Name)"
        }
        $item
        if ($item.PSIsContainer) { Get-StudioEntries $item.FullName }
    }
}

function Get-StudioPublishedHost([string] $Source) {
    if (!(Test-Path -LiteralPath $Source -PathType Container)) { throw 'Published folder not found.' }
    $hosts = @('Wpf', 'Avalonia') | Where-Object { Test-Path -LiteralPath (Join-Path $Source "Studio.$_.exe") -PathType Leaf }
    if (@($hosts).Count -ne 1) { throw 'Select one published host, Wpf or Avalonia.' }
    $name = [string] $hosts
    foreach ($required in @("Studio.$name.exe", "Studio.$name.dll", "Studio.$name.runtimeconfig.json",
                             'Studio.Desktop.dll', 'Studio.Identity.dll', 'wwwroot\index.html')) {
        $file = Get-Item -LiteralPath (Join-Path $Source $required) -Force
        if ($file.PSIsContainer -or !$file.Length) { throw "Missing or empty package file $required" }
    }
    return $name
}

# The inventory is a guard against removing user files. It does not establish publisher trust.
function Get-StudioInventory([string] $Folder, [switch] $PassThru) {
    $lines = [Collections.Generic.List[string]]::new()
    $entries = [Collections.Generic.List[object]]::new()
    foreach ($entry in Get-StudioEntries $Folder) {
        $relative = [IO.Path]::GetRelativePath($Folder, $entry.FullName)
        if ($relative -eq '.studio-owned') { continue }
        $hash = if ($entry.PSIsContainer) { 'directory' } else {
            (Get-FileHash -LiteralPath $entry.FullName -Algorithm SHA256).Hash
        }
        $lines.Add("$hash $relative")
        if ($PassThru) { $entries.Add([pscustomobject]@{ Path = $entry.FullName; Hash = $hash }) }
    }
    $lines.Sort([StringComparer]::Ordinal)
    $bytes = [Text.Encoding]::UTF8.GetBytes([string]::Join([Environment]::NewLine, $lines))
    $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    if ($PassThru) { return [pscustomobject]@{ Hash = $digest; Entries = $entries } }
    return $digest
}

function Assert-StudioOwned($Layout, [string] $Folder, [switch] $PassThru) {
    $location = Get-StudioPath $Folder
    if ([IO.Path]::GetDirectoryName($location) -ne $Layout.Base -or
        [IO.Path]::GetFileName($location) -notmatch ('^DataverseStudio\.' + $Layout.Name + '(\.(stage|old)-[a-f0-9]{32})?$')) {
        throw 'Refusing a path outside the Studio installation.'
    }
    $marker = Get-Item -LiteralPath (Join-Path $location '.studio-owned') -Force
    if ($marker.PSIsContainer -or $marker.Length -gt 200 -or ($marker.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unrecognized installation marker.'
    }
    $inventory = Get-StudioInventory $location -PassThru
    $expected = "$($Layout.Scheme)|$($Layout.Sandbox)|$($inventory.Hash)"
    if ([IO.File]::ReadAllText($marker.FullName) -cne $expected) {
        throw 'Installation contents have changed. Preserve or move the folder before continuing.'
    }
    if ($PassThru) { return [pscustomobject]@{ Entries = $inventory.Entries; Marker = $expected } }
}

function Remove-StudioPayload($Layout, [string] $Folder) {
    $verified = Assert-StudioOwned $Layout $Folder -PassThru
    # Never enumerate a second time to decide which files to remove.
    $verified.Entries.Reverse()
    foreach ($entry in $verified.Entries) {
        $path = Get-StudioPath $entry.Path
        if ($entry.Hash -ceq 'directory') { [IO.Directory]::Delete($path, $false) }
        elseif ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ceq $entry.Hash) { [IO.File]::Delete($path) }
        else { throw 'A file changed during removal. The changed file was preserved.' }
    }
    $marker = Get-StudioPath (Join-Path $Folder '.studio-owned')
    if ([IO.File]::ReadAllText($marker) -cne $verified.Marker) { throw 'Installation marker changed during removal.' }
    [IO.File]::Delete($marker)
    [IO.Directory]::Delete($Folder, $false)
}

function Assert-StudioIntegration($Layout, [bool] $Installed) {
    if ($Layout.Sandbox) { return }
    if ($Installed) {
        foreach ($process in Get-Process -Name "Studio.$($Layout.Name)" -ErrorAction SilentlyContinue) {
            if (!$process.Path -or $process.Path -eq $Layout.Executable) {
                throw "Close $($Layout.Label) before upgrading or uninstalling."
            }
        }
    }
    $shortcutExists = Test-Path -LiteralPath $Layout.Shortcut
    $path = $Layout.Key
    if (!$Installed) {
        if ($shortcutExists -or (Test-Path -LiteralPath "Registry::HKEY_CLASSES_ROOT\$($Layout.Scheme)") -or
            (Test-Path -LiteralPath "Registry::HKEY_CURRENT_USER\$path")) {
            throw 'The shortcut or protocol already belongs to an existing installation.'
        }
        return
    }
    if (!$shortcutExists) { throw 'Installed shortcut is missing.' }
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($Layout.Shortcut)
    if ($shortcut.TargetPath -ne $Layout.Executable -or $shortcut.Arguments -or $shortcut.Description -ne $Layout.Label) {
        throw 'Start menu shortcut has changed.'
    }
    Assert-StudioProtocol $Layout
}

# Only known Studio values may be touched during rollback. An interruption can
# leave any prefix of the expected protocol tree in place.
function Assert-StudioProtocol($Layout, [switch] $AllowPartial) {
    $reg = [Microsoft.Win32.Registry]::CurrentUser
    $expected = [ordered]@{
        '' = @{ Child = 'shell'; Values = @{ '' = "URL:$($Layout.Label)"; 'URL Protocol' = '' } }
        '\shell' = @{ Child = 'open'; Values = @{} }
        '\shell\open' = @{ Child = 'command'; Values = @{} }
        '\shell\open\command' = @{ Child = ''; Values = @{ '' = $Layout.Command } }
    }
    foreach ($suffix in $expected.Keys) {
        $key = $reg.OpenSubKey($Layout.Key + $suffix)
        if (!$key) {
            if ($AllowPartial) { continue }
            throw 'The installed protocol is missing.'
        }
        try {
            $schema = $expected[$suffix]
            if (!$AllowPartial -and ($key.SubKeyCount -ne [int][bool]$schema.Child -or
                $key.ValueCount -ne $schema.Values.Count)) { throw 'The registered protocol is incomplete.' }
            foreach ($child in $key.GetSubKeyNames()) {
                if ($child -cne $schema.Child) { throw 'Unexpected protocol subkey.' }
            }
            foreach ($name in $key.GetValueNames()) {
                if (!$schema.Values.ContainsKey($name) -or $key.GetValueKind($name) -ne 'String' -or
                    $key.GetValue($name) -cne $schema.Values[$name]) { throw 'The registered protocol has changed.' }
            }
        } finally { $key.Dispose() }
    }
}

function Remove-StudioProtocol($Layout, [switch] $AllowPartial) {
    Assert-StudioProtocol $Layout -AllowPartial:$AllowPartial
    $reg = [Microsoft.Win32.Registry]::CurrentUser
    foreach ($suffix in @('\shell\open\command', '\shell\open', '\shell', '')) {
        $reg.DeleteSubKey($Layout.Key + $suffix, $false)
    }
}

function New-StudioProtocol($Layout, [switch] $Repair) {
    if ($Repair) { Assert-StudioProtocol $Layout -AllowPartial }
    else { Assert-StudioIntegration $Layout $false }
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($Layout.Key)
    if (!$Repair -and ($key.SubKeyCount -ne 0 -or $key.ValueCount -ne 0)) {
        $key.Dispose()
        throw 'The registered protocol has changed.'
    }
    try {
        try {
            $key.SetValue('', "URL:$($Layout.Label)")
            $key.SetValue('URL Protocol', '')
            $command = $key.CreateSubKey('shell\open\command')
            try { $command.SetValue('', $Layout.Command) } finally { $command.Dispose() }
        } finally { $key.Dispose() }
    } catch {
        if (!$Repair) { Remove-StudioProtocol $Layout -AllowPartial }
        throw
    }
}

function New-StudioShortcutFile($Layout, [string] $Path) {
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($Path)
    $shortcut.TargetPath = $Layout.Executable
    $shortcut.WorkingDirectory = $Layout.Folder
    $shortcut.Description = $Layout.Label
    $shortcut.Save()
}

function Register-StudioIntegration($Layout) {
    if ($Layout.Sandbox) { return }
    $draft = Get-StudioPath ($Layout.Shortcut + '.' + [guid]::NewGuid().ToString('N') + '.lnk')
    $published = $false
    New-StudioProtocol $Layout
    try {
        New-StudioShortcutFile $Layout $draft
        $hash = (Get-FileHash -LiteralPath $draft).Hash
        if (Test-Path -LiteralPath $Layout.Shortcut) { throw 'Start menu shortcut conflict.' }
        [IO.File]::Move($draft, $Layout.Shortcut, $false)
        $published = $true
        Assert-StudioIntegration $Layout $true
    } catch {
        try {
            if ($published -and (Get-FileHash -LiteralPath (Get-StudioPath $Layout.Shortcut)).Hash -ceq $hash) {
                [IO.File]::Delete($Layout.Shortcut)
            }
        } finally { Remove-StudioProtocol $Layout }
        throw
    } finally {
        if (!$published -and [IO.File]::Exists($draft)) { [IO.File]::Delete($draft) }
    }
}

function Unregister-StudioIntegration($Layout, [string] $ShortcutHash) {
    if ($Layout.Sandbox) { return }
    try {
        Remove-StudioProtocol $Layout
        if ((Get-FileHash -LiteralPath (Get-StudioPath $Layout.Shortcut)).Hash -cne $ShortcutHash) {
            throw 'Start menu shortcut changed during removal.'
        }
        [IO.File]::Delete($Layout.Shortcut)
    } catch {
        New-StudioProtocol $Layout -Repair
        throw
    }
}

function Install-StudioStage($Layout, [string] $Stage, [string] $Previous, [bool] $Upgrading) {
    $target = $Layout.Folder
    if ($Upgrading) {
        Assert-StudioOwned $Layout $target
        [IO.Directory]::Move($target, $Previous)
    }
    try { [IO.Directory]::Move($Stage, $target) }
    catch {
        if ($Upgrading) { [IO.Directory]::Move($Previous, $target) }
        throw
    }
    if ($Upgrading) { Remove-StudioPayload $Layout $Previous }
    else {
        try { Register-StudioIntegration $Layout }
        catch {
            Remove-StudioPayload $Layout $target
            throw
        }
    }
}

function Uninstall-StudioPayload($Layout, [string] $Previous) {
    Assert-StudioOwned $Layout $Layout.Folder
    $shortcutHash = if (!$Layout.Sandbox) { (Get-FileHash -LiteralPath (Get-StudioPath $Layout.Shortcut)).Hash }
    Assert-StudioIntegration $Layout $true
    # Move the entire verified installation first so failures before teardown are reversible.
    [IO.Directory]::Move($Layout.Folder, $Previous)
    try {
        Assert-StudioOwned $Layout $Previous
        Unregister-StudioIntegration $Layout $shortcutHash
    } catch {
        [IO.Directory]::Move($Previous, $Layout.Folder)
        throw
    }
    Remove-StudioPayload $Layout $Previous
}
