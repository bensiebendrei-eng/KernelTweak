# Changelog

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
