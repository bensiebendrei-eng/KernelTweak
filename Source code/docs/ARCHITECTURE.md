# How KernelTweak is built

One program, `KernelTweak.exe`, contains everything: a window, a local server, the page, the tweak definitions and the engine that applies them.

```
Window (WinForms + WebView2)
   | adds a secret token to each request
   v
Local server on 127.0.0.1  ->  Api  ->  Planner -> ApplyEngine -> setting stores -> Windows
                                            |            |
                                       tweaks*.json   BackupStore, RecoveryWriter
```

## Folders

All paths start in the `Source code` folder. `KernelTweak.exe` next to it is the finished program. `Start.bat` opens it, or builds it first if it is missing.

| Folder | Content |
| --- | --- |
| `src/KernelTweak/Core` | Rules that do not depend on Windows calls: catalog, planning, backups, applying, presets, log redaction |
| `src/KernelTweak/Windows` | Everything that touches Windows: registry, services, tasks, boot configuration, power, apps, safe deletion |
| `src/KernelTweak/Cleaner` | Cleaner engine and its schedule |
| `src/KernelTweak/Server` | Port choice, request checks and the API |
| `src/KernelTweak/App` | Window, single instance, WebView2 setup |
| `src/KernelTweak/Simulation` | The pretend PC behind `--simulate` and the tests |
| `src/KernelTweak/Data` | Tweaks, apps and cleaner items as JSON |
| `src/KernelTweak/wwwroot` | The page: plain HTML, CSS and JavaScript modules |
| `tests/KernelTweak.Tests` | Automated tests, started with `dotnet run --project tests/KernelTweak.Tests`. They use the pretend PC and temp folders, and only read from the real Windows |
| `tests/KernelTweak.DevHost` | Shows the simulated app in a browser for design work. Not shipped |

## How it starts

`Startup` reads the PC once while the window opens: hardware, current settings, backups. The page shows the current part and the time left, which comes from the last start on this PC (`start-times.json`). Hardware questions run at the same time and share one limit of 8 seconds. Windows Management (WMI) can hang without an error, so one small question with a 3 second limit decides whether anything else asks it. BitLocker is then "unknown", which the app treats as carefully as "on".

## How a change happens

1. The page sends tweak IDs. The planner reads the present values and works out the exact changes.
2. The review shows them. Applying refers to that review by its ID, so the page cannot send other values.
3. The engine checks that nothing changed since the review, then makes a backup and reads it back.
4. Original values are written to `ledger.json` before the first setting is touched.
5. Each value is written, read back and compared. If one part of a tweak fails, that tweak is rolled back.

A setting is stored together with its type and with whether it existed. Undoing a value that did not exist removes it again, including keys that were created for it.

## Protection of the elevated program

- The server listens only on 127.0.0.1. It starts with port 47821 and moves on when a port is taken.
- Every request needs the token of this launch, the exact Host header and, for changes, the right Origin. The token is added outside the page, so scripts never see it.
- The API accepts known IDs and simple options. There is no way to send a command, path or registry key.
- The page runs under a strict content policy without inline scripts. The browser part cannot reach any address except 127.0.0.1.
- `%ProgramData%\KernelTweak` belongs to administrators only. If another account created it earlier, it is moved aside and not trusted.
- WebView2 always runs with the normal rights of the signed-in person, so its profile is in their `%LOCALAPPDATA%\KernelTweak`. It holds no settings or backups. Other programs of the same person could interfere with the page, but all they would reach is the list of known tweaks.
- Nothing is unpacked to the user's temp folder. Environment variables that could load other code are ignored where the program can control that.
- The cleaner deletes through an open handle after checking where it really points, so a link cannot redirect it.
- Per-user settings go to the person who is signed in, even when another administrator approved the prompt.

## Languages

KernelTweak does not read translated text from Windows tools. It uses registry data, exit codes, account IDs and programming interfaces that are the same in every language.

## Adding a tweak

Add it to one of the `Data/tweaks-*.json` files. At startup the catalog checks every entry. It refuses anything that touches Defender, the firewall or Windows Update, and an unproven tweak cannot join a preset.
