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
function Get-StudioInventory([string] $Folder) {
    $lines = [Collections.Generic.List[string]]::new()
    foreach ($entry in Get-StudioEntries $Folder) {
        $relative = [IO.Path]::GetRelativePath($Folder, $entry.FullName)
        if ($relative -eq '.studio-owned') { continue }
        $hash = if ($entry.PSIsContainer) { 'directory' } else {
            (Get-FileHash -LiteralPath $entry.FullName -Algorithm SHA256).Hash
        }
        $lines.Add("$hash $relative")
    }
    $lines.Sort([StringComparer]::Ordinal)
    $bytes = [Text.Encoding]::UTF8.GetBytes([string]::Join([Environment]::NewLine, $lines))
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
}

function Assert-StudioOwned($Layout, [string] $Folder) {
    $location = Get-StudioPath $Folder
    if ([IO.Path]::GetDirectoryName($location) -ne $Layout.Base -or
        [IO.Path]::GetFileName($location) -notmatch ('^DataverseStudio\.' + $Layout.Name + '(\.(stage|old)-[a-f0-9]{32})?$')) {
        throw 'Refusing a path outside the Studio installation.'
    }
    $marker = Get-Item -LiteralPath (Join-Path $location '.studio-owned') -Force
    if ($marker.PSIsContainer -or $marker.Length -gt 200 -or ($marker.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unrecognized installation marker.'
    }
    $expected = "$($Layout.Scheme)|$($Layout.Sandbox)|$(Get-StudioInventory $location)"
    if ([IO.File]::ReadAllText($marker.FullName) -cne $expected) {
        throw 'Installation contents have changed. Preserve or move the folder before continuing.'
    }
}

function Remove-StudioPayload($Layout, [string] $Folder) {
    Assert-StudioOwned $Layout $Folder
    # Leave unexpected files alone. Removing directories non-recursively also catches late additions.
    $entries = @(Get-StudioEntries $Folder)
    [array]::Reverse($entries)
    foreach ($entry in $entries) {
        if ($entry.PSIsContainer) { [IO.Directory]::Delete($entry.FullName, $false) }
        else { Remove-Item -LiteralPath $entry.FullName -Force }
    }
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
    $reg = [Microsoft.Win32.Registry]::CurrentUser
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
    foreach ($suffix in @('', '\shell', '\shell\open', '\shell\open\command')) {
        $key = $reg.OpenSubKey($path + $suffix)
        if (!$key) { throw 'The installed protocol is missing.' }
        try {
            $valid = switch ($suffix) {
                '' {
                    $key.SubKeyCount -eq 1 -and $key.ValueCount -eq 2 -and
                    $key.GetValue('') -eq "URL:$($Layout.Label)" -and $key.GetValue('URL Protocol') -ceq ''
                }
                '\shell\open\command' {
                    $key.SubKeyCount -eq 0 -and $key.ValueCount -eq 1 -and $key.GetValue('') -ceq $Layout.Command
                }
                default { $key.SubKeyCount -eq 1 -and $key.ValueCount -eq 0 }
            }
            if (!$valid) { throw 'The registered protocol has changed.' }
        } finally { $key.Dispose() }
    }
}

function Register-StudioIntegration($Layout) {
    if ($Layout.Sandbox) { return }
    Assert-StudioIntegration $Layout $false
    $reg = [Microsoft.Win32.Registry]::CurrentUser
    $key = $reg.CreateSubKey($Layout.Key)
    try {
        $key.SetValue('', "URL:$($Layout.Label)")
        $key.SetValue('URL Protocol', '')
        $command = $key.CreateSubKey('shell\open\command')
        try { $command.SetValue('', $Layout.Command) } finally { $command.Dispose() }
    } finally { $key.Dispose() }
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($Layout.Shortcut)
    $shortcut.TargetPath = $Layout.Executable
    $shortcut.WorkingDirectory = $Layout.Folder
    $shortcut.Description = $Layout.Label
    $shortcut.Save()
    Assert-StudioIntegration $Layout $true
}

function Unregister-StudioIntegration($Layout) {
    if ($Layout.Sandbox) { return }
    Assert-StudioIntegration $Layout $true
    $reg = [Microsoft.Win32.Registry]::CurrentUser
    foreach ($suffix in @('\shell\open\command', '\shell\open', '\shell', '')) {
        $reg.DeleteSubKey($Layout.Key + $suffix)
    }
    Remove-Item -LiteralPath $Layout.Shortcut
}
