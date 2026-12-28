# KernelTweak

Kernel-level settings, debloat and cleanup for Windows 10 and 11. Every change is shown first, backed up and can be undone.

![The Home page of KernelTweak, shown on a simulated PC](../Source%20code/docs/home.png)

## Download

**[Get KernelTweak.exe from the latest release](../../../releases/latest)**. It is one file that contains everything. Open it and approve the administrator prompt.

To look around without changing anything, start it on a simulated PC:

```powershell
.\KernelTweak.exe --simulate
```

> [!WARNING]
> KernelTweak is new. It was tested with automated tests and on a simulated PC, but its changes have not been tested as administrator on real Windows yet. Try it in a virtual machine first, and keep your own backup of important files. Read the [risk disclaimer](../Source%20code/DISCLAIMER.md).

## What it does

- **Tweaks:** 63 documented settings in three risk levels. Each one says what it does, what can break and how strong the evidence is.
- **Debloat:** removes Store apps you do not need, and turns off ads and telemetry. Essential apps are protected.
- **Cleaner:** shows temporary files first, then deletes them. It can also run on a schedule.
- **Backups:** made and checked before every change, unless you turn that off. Undo one tweak, restore a backup or revert everything.

It is not a kernel driver, works offline and has no telemetry, ads or accounts. It never turns off Microsoft Defender, the firewall or Windows Update.

You need Windows 11, or Windows 10 version 2004 or newer (64-bit). The program is not code-signed, so Windows can warn about an unknown publisher.

## What is in this repository

| | |
| --- | --- |
| `Start.bat` | Opens KernelTweak. If the program is missing, it builds it first with the free .NET 10 SDK |
| `Source code` | Everything the app is made of |

- [Full guide](../Source%20code/README.md)
- [All tweaks](../Source%20code/docs/TWEAKS.md)
- [How it is built](../Source%20code/docs/ARCHITECTURE.md)
- [How to uninstall it](../Source%20code/UNINSTALL.md)
- [Changelog](../Source%20code/CHANGELOG.md)

## License

[MIT](../Source%20code/LICENSE.txt). Software from other people inside it keeps [its own licenses](../Source%20code/THIRD-PARTY-NOTICES.md).
