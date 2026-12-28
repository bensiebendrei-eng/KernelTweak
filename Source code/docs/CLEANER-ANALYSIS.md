# Analysis of the earlier cleaner

KernelTweak was meant to include an existing cleaner, a set of PowerShell scripts with a small window. Every file of it was read before this decision.

## What it did

- It stopped background services: diagnostics (DiagTrack), offline maps (MapsBroker), retail demo (RetailDemo), link tracking (TrkWks) and error reporting (WerSvc). It did this once or 20 seconds after every sign-in, through a scheduled task with system rights.
- Optionally it changed how Windows groups services (`SvcHostSplitThresholdInKB`), with its own backup in the registry.
- An older version managed startup programs and turned off DiagTrack at sign-in.

**It deleted no files at all.** No personal paths were found in it.

## Why it is not bundled

The scripts name no author and no license. Without a license nobody may redistribute them, so none of that code is in KernelTweak. The cleaner here was written from scratch.

## Where its functions are now

| Earlier function | In KernelTweak |
| --- | --- |
| Stop five background services | Cleaner item "Optional background services" |
| Run at sign-in | "Clean automatically" on the Cleaner page |
| Service grouping | Tweak "Group Windows services" |
| Turn off DiagTrack | Tweak on the Debloat page |
| End a running program, manage startup programs | Left out. Task Manager does both |

## What the new cleaner deletes

Only files older than a set age, only in these places, and only after a preview:

| Item | Folders |
| --- | --- |
| Temporary files | `%LOCALAPPDATA%\Temp`, `%WINDIR%\Temp` |
| Windows error reports | `Microsoft\Windows\WER` in ProgramData and LocalAppData |
| App crash dumps | `%LOCALAPPDATA%\CrashDumps`, `*.dmp` only |
| Thumbnail cache | `thumbcache_*.db` |
| Graphics shader cache | DirectX, NVIDIA, AMD and Intel shader caches |
| Browser caches | Edge, Chrome, Brave and Firefox, cache folders only, and only while the browser is closed |

## Deliberately left out

- Recycle Bin, Downloads and all personal folders, because they hold personal files
- Cookies, history, saved passwords and form data
- Windows Update files, Delivery Optimization, Prefetch, Windows logs and the component store, because Windows manages them itself
- A Temp folder that was moved to another place, because other files could be there
