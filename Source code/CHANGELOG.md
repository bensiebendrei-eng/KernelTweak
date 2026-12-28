# Changelog

## 1.0.2

- New: full backups before a change can be turned off in Settings. The original values are still saved, so tweaks can be undone, and a problem with a backup no longer stops a change
- Changed: when Windows Management (WMI) does not answer, you can continue without a restore point. The rest of the backup is still made
- Fixed: Extreme tweaks failed on PCs that another boot loader starts. Boot settings are now left alone there, with the reason shown, and everything else works
- Fixed: a damaged backup folder is now reported as a failed backup

## 1.0.1

- Fixed: KernelTweak did not start as administrator and showed "Microsoft Edge can't read and write to its data directory"
- Fixed: the window stayed empty for up to half a minute on PCs where Windows Management (WMI) does not answer. The checks that waited for it now have a short time limit
- New: a start screen that shows what is happening and about how long it still takes
- New: a note on the Home page when Windows Management does not answer. Windows cannot make restore points then, so KernelTweak stops before it changes anything

## 1.0.0

First release.

- 63 tweaks in three risk levels, with the presets Safe, Gaming and Extreme, and custom presets as files
- Verified backup before every change, with undo for single tweaks, whole backups or everything
- Recovery script for the Windows Recovery command prompt
- Removal of Store apps with protection for essential ones, and supported handling of Edge and OneDrive
- Cleaner with preview, live progress and an optional schedule
- Free to use, change and share under the MIT license
- Simulated PC for trying everything safely (`--simulate`)
