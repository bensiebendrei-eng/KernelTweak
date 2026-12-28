# Uninstall KernelTweak

KernelTweak has no installer. Removing it does **not** undo your tweaks, so start with step 1 if you want your old settings back.

## 1. Undo the changes

1. Open KernelTweak, go to **Backups** and choose **Revert everything**.
2. Go to **Debloat** and choose **Reinstall** for apps you want back.
3. Restart the PC.

## 2. Turn off automatic cleaning

Go to **Cleaner** and turn off **Clean automatically**. This removes the scheduled task and the copy of the program it uses.

If KernelTweak no longer starts, open PowerShell as administrator and run:

```powershell
schtasks /Delete /TN "KernelTweak Cleaner" /F
```

"The system cannot find the file specified" means that there was no such task.

## 3. Copy backups you want to keep

On the **Backups** page, **Export** copies a backup to another folder or drive. After step 4 there is no other way back.

## 4. Delete the files

Close KernelTweak. Then open PowerShell as administrator and run:

```powershell
Remove-Item "$env:ProgramData\KernelTweak" -Recurse -Force
```

This deletes the backups, settings, logs and recovery script for good.

The window also keeps a small browser cache for each person who used KernelTweak. Type `%LOCALAPPDATA%` into the address bar of Explorer and delete the `KernelTweak` folder there.

Then delete the KernelTweak folder that you unpacked.

## What stays

- Windows restore points named "KernelTweak ...". Windows deletes them when it needs the space.
- The WebView2 Runtime. It is part of Windows 11, and other programs use it too.
