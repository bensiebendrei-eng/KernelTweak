# KernelTweak

KernelTweak is a Windows 10 and 11 tool for kernel-level settings, removing unwanted apps and cleaning temporary files. It shows every change before it happens and backs up the old values first.

It changes documented Windows settings: the registry, the boot configuration, power plans, services and scheduled tasks. It is **not a kernel driver** and does not install one.

![The Home page of KernelTweak, shown on a simulated PC](docs/home.png)

> Read [DISCLAIMER.md](DISCLAIMER.md) first. Some tweaks can lower security or stop Windows from starting.

## What it does

| Page | What you can do there |
| --- | --- |
| Home | See the state of the PC and choose a preset with **Optimize** |
| Tweaks | Turn single settings on or off. Each one explains its benefit, what can break and how strong the evidence is |
| Debloat | Remove Store apps, turn off ads and telemetry, handle Edge and OneDrive the supported way |
| Cleaner | Preview and delete temporary files, once or on a schedule |
| Backups | Restore a backup, undo everything, or copy a backup to another drive |

There are 63 tweaks in three risk levels:

- **Safe** can be undone completely and costs no function.
- **Advanced** can turn off some Windows features.
- **Extreme** can lower security or stability or cause boot problems. These are hidden until you unlock them in Settings, and you confirm each one by itself.

Tweaks without solid evidence are marked **Unproven** and are never part of a preset. KernelTweak does not promise more frames per second. The full list is in [docs/TWEAKS.md](docs/TWEAKS.md).

## Requirements

- Windows 11, or Windows 10 version 2004 or newer, 64-bit
- Administrator rights
- The Microsoft Edge WebView2 Runtime. Windows 11 normally has it. If it is missing, KernelTweak offers to install it from Microsoft

The finished program does not need .NET installed and works offline.

## Start

1. Download KernelTweak and unpack the whole folder.
2. Open `KernelTweak.exe` or `Start.bat` and approve the administrator prompt.

```
KernelTweak
├── KernelTweak.exe   the app, one file that contains everything
├── Start.bat         opens the app, and builds it first if it is missing
└── Source code       everything the app is made of
```

`KernelTweak.exe` works alone. You can move it anywhere and leave the rest out. Building it needs the free .NET 10 SDK and an internet connection.

To check that the program is unchanged, compare its checksum with `KernelTweak.exe.sha256` from the release:

```powershell
Get-FileHash .\KernelTweak.exe -Algorithm SHA256
```

The program is not code-signed, so Windows SmartScreen can warn that the publisher is unknown.

To look around without changing anything, start it on a simulated PC:

```powershell
.\KernelTweak.exe --simulate
```

## Backups

Before every change KernelTweak saves:

- a Windows restore point (if Windows cannot make one, you decide whether to continue without it)
- the present value of every setting it knows, including whether it existed at all
- the boot configuration, services, scheduled tasks, active power plan and a list of installed apps

It then reads the backup again and compares it. If anything is missing, nothing is changed. The newest ten backups are kept, and the very first one always stays until you delete it yourself. They are stored in `%ProgramData%\KernelTweak\Backups`, which only administrators can open.

You can turn off full backups in Settings. KernelTweak then only saves the original values, so you can still undo tweaks, and nothing stops a change. There is no restore point and no copy of the boot configuration in that case.

Two things cannot be undone: removed apps have to be installed again, and files deleted by the cleaner are gone.

### If Windows does not start

Before Extreme and boot changes, KernelTweak writes a recovery script.

1. Turn the PC off while Windows is starting, three times in a row. Windows Recovery opens.
2. Choose **Troubleshoot > Advanced options > Command Prompt**. Enter your BitLocker recovery key if asked.
3. Type `C:\ProgramData\KernelTweak\Recovery\recover.cmd` and press Enter. If the file is not found, try `D:` or `E:`.

You can also copy the script to a USB stick on the Backups page and start it from there.

## Privacy

- No telemetry, ads or accounts.
- The window talks only to a server inside the program on `127.0.0.1`. Other programs need a random secret that changes with every start.
- The program itself uses the internet for one thing: installing the WebView2 Runtime if it is missing and you agree. Some buttons open a Microsoft page in your browser.
- Logs and exported logs do not contain your user name, PC name or account ID. Backups can contain your account ID, so look through them before you share them.

## Limits you should know

- Windows can only make restore points while Windows Management (WMI) answers. If it does not, the Home page says so and you can continue without one. Restarting the PC usually helps.
- On a PC that is managed by a company or school, only some of the Safe tweaks are available and apps cannot be removed.
- KernelTweak never turns off Microsoft Defender, the firewall or Windows Update.
- It never removes the Microsoft Store, App Installer, Windows Security, shared frameworks or the WebView2 Runtime.
- Edge can only be uninstalled where Windows itself allows it, which is mainly the European Economic Area.
- PCs with an ARM processor run it through emulation. That is not tested.

## Build it yourself

You need the .NET 10 SDK. Run this in the `Source code` folder:

```powershell
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

This puts a new `KernelTweak.exe` next to `Start.bat`. The `publish` folder gets the same file with its checksum and the documents, ready to share. How the parts fit together is described in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Remove it

See [UNINSTALL.md](UNINSTALL.md). Use **Revert everything** first if you want your old settings back.

## License

KernelTweak is free software under the [MIT license](LICENSE.txt). The software inside it from other people keeps its own licenses, listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
