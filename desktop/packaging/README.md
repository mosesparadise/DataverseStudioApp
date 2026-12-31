# Windows trial installation

Use PowerShell 7.2 or newer in a normal Windows user session. Extract the trusted build first. Select the folder that directly contains `Studio.Wpf.exe` or `Studio.Avalonia.exe` and `wwwroot`. A complete application folder is the only package input. Run the commands below from this directory.

## Check the package without installing

```powershell
./Test-StudioPackage.ps1 -PublishedFolder 'C:\Builds\Wpf' -Sandbox 'C:\Builds\Scratch'
```

This checks installation, upgrade, conflict handling and removal in a new folder under the sandbox. It never runs Studio or touches shortcuts or the registry. Both installation scripts also accept `-Sandbox <path>` for manual file-only testing. Inspect `SimulatedPrograms\DataverseStudio.Wpf\.studio-integration.json` for the simulated launch command. Always pass the same sandbox path when removing a sandbox installation.

## Install or upgrade for the current user

Close the chosen host before installing, upgrading or removing it. Rerun the same command on a newer published folder to upgrade.

```powershell
./Install-Studio.ps1 -PublishedFolder 'C:\Builds\Wpf'
./Install-Studio.ps1 -PublishedFolder 'C:\Builds\Avalonia'
```

The hosts can coexist. Each gets a directory under `%LOCALAPPDATA%\Programs`, a Start menu shortcut and a current-user URL protocol under `HKCU\Software\Classes`. WPF handles `dsv-wpf://` and Avalonia handles `dsv-avalonia://`. Windows passes the quoted URI directly to the corresponding executable. No command shell is involved. Launch the desired host from Start.

The installer refuses unrecognized or modified installations. Keep user files outside the program directory. If a check fails, preserve unexpected files and resolve the conflict before retrying. The inventory checks accidental changes. It cannot verify the publisher or replace signature checks. No certificate, trust policy or system runtime is installed.

If registration fails, the installer tries to undo its own changes and restore the previous version. If a file, shortcut or protocol changed during the operation, recovery can stop to protect that change. Keep any staging or backup folders until you have inspected the conflict. Do not discard your previous version until you have verified the installation.

## Remove one host

```powershell
./Uninstall-Studio.ps1 -HostName Wpf
./Uninstall-Studio.ps1 -HostName Avalonia
```

Run only the command for the host you want to remove. This removes the managed application files, shortcut and protocol. Studio data and remembered credentials stay in the Windows profile. To discard a remembered credential, use **Forget remembered credential** in Studio before uninstalling.
