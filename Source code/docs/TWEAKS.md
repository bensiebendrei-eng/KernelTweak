# All tweaks

This list is made from the tweak definitions in `src/KernelTweak/Data`.

## Desktop

### Show file extensions

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Shows the ending of every file name, such as .pdf or .exe.

- Benefit: Makes it easier to spot a program that pretends to be a document.
- What can break: Nothing. Take care not to change the ending when you rename a file.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\HideFileExt` = `0`

### Open menus faster

Safe, long-known setting. Presets: safe, gaming, extreme

Shortens the wait before a submenu opens from 0.4 to 0.1 seconds.

- Benefit: Classic menus feel quicker. Programs do not run faster.
- What can break: Nothing. Submenus open sooner when the mouse passes over them.
- Changes: `HKCU\Control Panel\Desktop\MenuShowDelay` = `100`

### End task from the taskbar

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Adds "End task" to the right-click menu of apps on the taskbar.

- Benefit: Closes a frozen app without opening Task Manager.
- What can break: Nothing. Ending an app that way loses unsaved work.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings\TaskbarEndTask` = `1`

### Full right-click menu

Safe, long-known setting

Opens the complete right-click menu in Windows 11 at once, without "Show more options".

- Benefit: Saves a click when you use entries from other programs.
- What can break: The newer short menu is no longer shown. A large Windows update can reset this.
- Changes: `HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32\` = ``

### Turn off transparency

Safe, documented by Microsoft

Uses solid colors for the taskbar, Start and window frames.

- Benefit: A little less work for slow graphics chips, and easier to read.
- What can break: Nothing. It only looks different.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\EnableTransparency` = `0`

### Allow long file paths

Safe, documented by Microsoft

Lifts the old limit of 260 characters for programs that support it.

- Benefit: Avoids "path too long" errors with deep folders, for example in software projects.
- What can break: Nothing known. Older programs keep the old limit.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\LongPathsEnabled` = `1`

### Do not share updates with other PCs

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Windows downloads updates only from Microsoft and does not upload them to other PCs.

- Benefit: Saves upload bandwidth. Windows Update keeps working.
- What can break: With several PCs at home, each one downloads updates itself. Settings shows that the option is managed.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization\DODownloadMode` = `0`

### Stop Store apps in the background

Advanced, documented by Microsoft

Store apps only run while you use them.

- Benefit: Less background activity and memory use.
- What can break: Mail, alarms, messengers and other Store apps no longer notify you while they are closed.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy\LetAppsRunInBackground` = `2`

### Turn off Fast Startup

Advanced, documented by Microsoft

Shutting down really shuts down, instead of saving the kernel to disk.

- Benefit: Fixes drivers and dual-boot systems that misbehave after a shutdown.
- What can break: Starting the PC takes longer, mostly on hard disks.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power\HiberbootEnabled` = `0`

## Graphics and games

### Game Mode on

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Lets Windows hold back updates and background work while a game runs. This is the Windows default.

- Benefit: Steadier frame rates on PCs that are busy in the background.
- What can break: Nothing. Streaming software can get less processor time during a game.
- Changes: `HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled` = `1`

### No recording in the background

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Stops Game Bar from constantly recording the last moments of a game. This is the Windows default.

- Benefit: Frees the video encoder and some disk activity while you play.
- What can break: "Record what happened" is off. You can still start a recording yourself.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR\HistoricalCaptureEnabled` = `0`

### Faster display of windowed games

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Turns on "Optimizations for windowed games", which shows older DirectX games through the newer display path.

- Benefit: Lower display delay for DirectX 10 and 11 games in a window or borderless.
- What can break: Rarely, an older game flickers. Turn this off again if that happens.
- Changes: `HKCU\Software\Microsoft\DirectX\UserGpuPreferences\DirectXUserGlobalSettings` with `SwapEffectUpgradeEnable=1`

### No mouse acceleration

Safe, documented by Microsoft. Presets: gaming, extreme

Turns off "Enhance pointer precision". The pointer moves the same distance however fast you move the mouse.

- Benefit: More predictable aiming. This is a matter of taste, not of speed.
- What can break: The pointer feels different at first. Laptop touchpads can feel slower.
- Changes: `HKCU\Control Panel\Mouse\MouseSpeed` = `0`; `HKCU\Control Panel\Mouse\MouseThreshold1` = `0`; `HKCU\Control Panel\Mouse\MouseThreshold2` = `0`

### Turn off game capture

Advanced, documented by Microsoft. Presets: gaming, extreme

Turns off Game Bar's recording feature completely.

- Benefit: Removes the capture hook from games. Mostly noticeable on slow PCs.
- What can break: Game Bar can no longer record or take game screenshots.
- Changes: `HKCU\System\GameConfigStore\GameDVR_Enabled` = `0`; `HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR\AppCaptureEnabled` = `0`

### Hardware-accelerated GPU scheduling

Advanced, documented by Microsoft. Presets: gaming, extreme

Lets the graphics card manage its own memory queue. NVIDIA and AMD frame generation need it.

- Benefit: Slightly less work for the processor. Results differ from game to game.
- What can break: Some capture and VR programs become less stable, and it uses a little more graphics memory.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode` = `2`

## Scheduler and timers

### Reserve less time for background work

Advanced, documented by Microsoft. Presets: gaming, extreme

Windows keeps 20% of processor time free for background work while media threads run. This lowers it to 10%.

- Benefit: More room for games and audio programs that use the Windows multimedia scheduler.
- What can break: Background tasks can slow down while a game or audio program is busy.
- Changes: `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\SystemResponsiveness` = `10`

### No network limit during playback

Advanced, documented by Microsoft

Windows limits network packets while audio or video plays. This removes the limit.

- Benefit: Full network speed during playback on very fast connections. On normal connections there is no difference.
- What can break: Audio can crackle on slow PCs during large downloads.
- Changes: `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\NetworkThrottlingIndex` = `4294967295`

### Higher class for the Games profile

Advanced, **unproven**

Raises the multimedia scheduler's "Games" profile from Medium to High, with priority 6.

- Benefit: Only affects games that sign up for this profile. Few do, so most people notice nothing.
- What can break: Audio programs can get less time while such a game runs.
- Changes: `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games\Scheduling Category` = `High`; `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games\Priority` = `6`

### Short, fixed time slices

Advanced, **unproven**

Sets Win32PrioritySeparation to 0x2A: short time slices of equal length, with the highest boost for the active window.

- Benefit: Some people report steadier input. There is no solid measurement that shows it.
- What can break: Background programs such as streaming software can behave differently.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl\Win32PrioritySeparation` = `42`

### System-wide timer resolution

Advanced, documented by Microsoft

In Windows 11, a program's request for a finer timer only counts for itself. This brings back the older behavior where it counts for everything.

- Benefit: Helps older games and tools that rely on another program raising the timer. Others gain nothing.
- What can break: Uses more power whenever any program asks for a fine timer.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel\GlobalTimerResolutionRequests` = `1`

### Constant timer tick

Advanced, **unproven**

Changes the boot option disabledynamictick, so the kernel timer keeps ticking while the PC is idle.

- Benefit: Can help with rare audio crackling. No reliable gain in games.
- What can break: The PC uses more power when idle. This changes the boot configuration.
- Changes: boot option `disabledynamictick` = `true`

## Processor and power

### Keep all cores awake

Advanced, documented by Microsoft

Stops Windows from parking processor cores in the current power plan while plugged in.

- Benefit: Sudden load is spread faster. Small effect on modern processors.
- What can break: More power use and heat when idle. Can lower the top boost speed of single cores.
- Changes: power setting `0cc5b647-c1df-4637-891a-dec35c318583` (plugged in) = `100`

### Aggressive processor boost

Advanced, documented by Microsoft

Sets the processor boost mode of the current power plan to Aggressive while plugged in.

- Benefit: The processor raises its clock sooner. Many PCs already use this value.
- What can break: More heat and fan noise.
- Changes: power setting `be337238-0d82-4146-a960-4f3749d470c7` (plugged in) = `2`

### No power throttling

Advanced, documented by Microsoft

Stops Windows from running background programs in a power-saving mode.

- Benefit: Background work such as rendering or compiling finishes sooner.
- What can break: More power use. On Intel processors with efficiency cores, background work can take time from the fast cores.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling\PowerThrottlingOff` = `1`

### No PCI Express power saving

Advanced, documented by Microsoft. Presets: gaming, extreme

Keeps the connection to graphics cards and SSDs fully awake while plugged in.

- Benefit: Fixes devices that stutter or drop out when they wake up.
- What can break: Slightly more power use when idle.
- Changes: power setting `ee12f906-d277-404b-b6da-e5fa1a576df5` (plugged in) = `0`

### No USB selective suspend

Advanced, documented by Microsoft. Presets: gaming, extreme

Windows no longer puts idle USB devices to sleep while plugged in.

- Benefit: Fixes headsets, mice and audio interfaces that disconnect or lag after a pause.
- What can break: Slightly more power use when idle.
- Changes: power setting `48e6b7a6-50f5-4782-a5d4-53bb8f07e226` (plugged in) = `0`

## Memory and services

### Turn off memory compression

Advanced, **unproven**

Windows compresses memory that is rarely used. This turns that off.

- Benefit: Saves a little processor time. With enough memory, Windows hardly compresses anything anyway.
- What can break: Programs use more memory, and Windows writes to disk sooner when it runs out.
- Changes: memory manager `MemoryCompression` = `false`

### Keep the kernel in memory

Advanced, **unproven**

Sets DisablePagingExecutive, so drivers and kernel code are never moved to disk.

- Benefit: Meant for driver developers. With enough memory it makes no difference you would notice.
- What can break: Less memory is available to programs.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\DisablePagingExecutive` = `1`

### Group Windows services

Advanced, documented by Microsoft

Runs several Windows services in one process again, as on PCs with little memory.

- Benefit: Fewer processes and a bit less memory use. It does not make programs faster.
- What can break: When one service crashes, others in its group stop too. Some Xbox services can be affected.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\SvcHostSplitThresholdInKB` = `67108864`

### Turn off SysMain

Advanced, **unproven**

Disables the service that loads often used programs into memory ahead of time.

- Benefit: Less background disk activity. On an SSD the difference is small either way.
- What can break: Programs you use often can start a little slower.
- Changes: service `SysMain`: disabled

### Turn off search indexing

Advanced, documented by Microsoft

Disables the service that keeps a list of your files for quick searches.

- Benefit: No more background indexing. Useful on slow disks.
- What can break: Search in Start, Explorer and Outlook becomes slow or incomplete.
- Changes: service `WSearch`: disabled

### Turn off printing

Advanced, documented by Microsoft

Disables the print service.

- Benefit: One less service with a history of security problems, if you never print.
- What can break: You cannot print, not even to a PDF file.
- Changes: service `Spooler`: disabled

### Turn off offline maps and demo mode

Advanced, documented by Microsoft. Presets: gaming, extreme

Disables the services for offline maps and for store display PCs.

- Benefit: Two services fewer that most people never use.
- What can break: Offline maps are no longer updated.
- Changes: service `MapsBroker`: disabled; service `RetailDemo`: disabled

## Device interrupts

### Spread graphics card interrupts

Advanced, **unproven**

Asks Windows to spread the graphics card's interrupts over all cores (policy 5).

- Benefit: Can relieve the first core. The effect depends on the driver and is often zero.
- What can break: Rarely, more stutter. Turn it off again if that happens.
- Changes: each graphics card: `Device Parameters\Interrupt Management\Affinity Policy\DevicePolicy` = `5`

### Spread network card interrupts

Advanced, **unproven**

Asks Windows to spread the network card's interrupts over all cores (policy 5).

- Benefit: Can relieve the first core during fast downloads. Most drivers already do this themselves.
- What can break: Rarely, lower network speed. Turn it off again if that happens.
- Changes: each network card: `Device Parameters\Interrupt Management\Affinity Policy\DevicePolicy` = `5`

### Message-signaled interrupts for graphics

Extreme, documented by Microsoft

Switches the graphics card from shared interrupt lines to MSI mode. Only offered when the hardware reports support.

- Benefit: Avoids delays from sharing a line with other devices. Current drivers usually turn this on themselves.
- What can break: If the driver cannot handle it, the screen can stay black after a restart. You would then need the recovery script.
- Changes: each graphics card: `Device Parameters\Interrupt Management\MessageSignaledInterruptProperties\MSISupported` = `1`

### Message-signaled interrupts for network

Extreme, documented by Microsoft

Switches network cards from shared interrupt lines to MSI mode. Only offered when the hardware reports support.

- Benefit: Avoids delays from sharing a line with other devices. Current drivers usually turn this on themselves.
- What can break: If the driver cannot handle it, the network stops working until you undo this.
- Changes: each network card: `Device Parameters\Interrupt Management\MessageSignaledInterruptProperties\MSISupported` = `1`

## Security trade-offs

### Turn off Memory Integrity

Extreme, documented by Microsoft. Presets: extreme

Turns off HVCI, which checks every driver inside a protected area before it may run.

- Benefit: A few percent more speed in some games, mostly on processors from before 2020.
- What can break: Malicious or faulty drivers can take over Windows more easily. Some anti-cheats refuse to start.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity\Enabled` = `0`

### Turn off virtualization-based security

Extreme, documented by Microsoft. Presets: extreme

Turns off the protected area that Memory Integrity and Credential Guard run in.

- Benefit: Removes the remaining overhead of these protections.
- What can break: Stored sign-in secrets are less protected. Some anti-cheats require VBS, Secure Boot or TPM. Hyper-V and WSL keep working.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\EnableVirtualizationBasedSecurity` = `0`

### Turn off processor mitigations

Extreme, documented by Microsoft. Presets: extreme

Turns off Windows' protection against Spectre and Meltdown.

- Benefit: Noticeable on older processors with heavy disk or network load. Close to nothing on recent ones.
- What can break: Malicious websites or programs can read data such as passwords from memory. Do not use this on a PC you bank or work on.
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\FeatureSettingsOverride` = `3`; `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\FeatureSettingsOverrideMask` = `3`

### Turn off processor idle states

Extreme, documented by Microsoft

Keeps every core running at all times in the current power plan while plugged in.

- Benefit: Removes the tiny delay of waking a core. Only of interest for latency measurements.
- What can break: Constant high power use and heat. Often lowers the top boost speed. Task Manager shows 100% load.
- Changes: power setting `5d76a2ca-e8c0-402f-a133-2158492d58ad` (plugged in) = `1`

### Disable many optional services

Extreme, **unproven**

Disables error reporting, compatibility help, diagnostics, location, phone, scanner, wallet, moved-shortcut tracking and Insider services.

- Benefit: Fewer processes in the background. Do not expect higher frame rates.
- What can break: Scanners, location, Night light by sunset, automatic time zone, troubleshooters and Insider builds stop working.
- Changes: service `WerSvc`: disabled; service `PcaSvc`: disabled; service `DPS`: disabled; service `WdiServiceHost`: disabled; service `WdiSystemHost`: disabled; service `lfsvc`: disabled; service `PhoneSvc`: disabled; service `stisvc`: disabled; service `SEMgrSvc`: disabled; service `WalletService`: disabled; service `TrkWks`: disabled; service `wisvc`: disabled

## Ads and suggestions

### No app suggestions in Start

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Stops Windows from showing and silently installing suggested apps.

- Benefit: A cleaner Start menu, and fewer apps that appear by themselves.
- What can break: Nothing.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SystemPaneSuggestionsEnabled` = `0`; `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SubscribedContent-338388Enabled` = `0`; `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SilentInstalledAppsEnabled` = `0`

### No tips in Start recommendations

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Removes tips, shortcuts and new app suggestions from the Recommended area.

- Benefit: Recommended only shows your own files and apps.
- What can break: Nothing.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\Start_IrisRecommendations` = `0`

### No Windows tips

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Turns off tips, the welcome screen after updates and suggestions in notifications.

- Benefit: Fewer interruptions.
- What can break: Nothing.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SoftLandingEnabled` = `0`; `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SubscribedContent-338389Enabled` = `0`; `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SubscribedContent-310093Enabled` = `0`

### No suggestions in Settings

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Removes suggested content from the Settings app.

- Benefit: Settings shows settings only.
- What can break: Nothing.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SubscribedContent-338393Enabled` = `0`; `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SubscribedContent-353694Enabled` = `0`; `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SubscribedContent-353696Enabled` = `0`

### No tips on the lock screen

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Removes "fun facts, tips and tricks" from the lock screen.

- Benefit: Only your picture and the time.
- What can break: Nothing. Windows Spotlight pictures keep working.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\RotatingLockScreenOverlayEnabled` = `0`; `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SubscribedContent-338387Enabled` = `0`

### No ads in File Explorer

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Turns off "sync provider notifications", which Microsoft uses for OneDrive and Office offers.

- Benefit: No banners above your files.
- What can break: OneDrive status messages inside Explorer are hidden too.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\ShowSyncProviderNotifications` = `0`

### No "finish setting up your PC"

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Stops the full-screen reminder that promotes Microsoft services after signing in.

- Benefit: You get to the desktop directly.
- What can break: Nothing.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement\ScoobeSystemSettingEnabled` = `0`

### Block sponsored apps for new accounts

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Stops Windows from adding sponsored apps to new accounts.

- Benefit: New accounts start clean.
- What can break: Nothing.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent\DisableWindowsConsumerFeatures` = `1`

## Privacy and telemetry

### No advertising ID

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Apps can no longer use a common ID to show you personal ads.

- Benefit: Less tracking between apps.
- What can break: Nothing. You still see ads, but less personal ones.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo\Enabled` = `0`

### No tailored experiences

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Microsoft no longer uses your diagnostic data for personal tips and offers.

- Benefit: Less personal advertising.
- What can break: Nothing.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy\TailoredExperiencesWithDiagnosticDataEnabled` = `0`

### No feedback requests

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Windows no longer asks for your opinion.

- Benefit: Fewer notifications.
- What can break: Nothing. Feedback Hub still works.
- Changes: `HKCU\Software\Microsoft\Siuf\Rules\NumberOfSIUFInPeriod` = `0`

### Only required diagnostic data

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Limits diagnostic data to the smallest amount that Windows Home and Pro allow.

- Benefit: Less data goes to Microsoft.
- What can break: Settings shows that this is managed. Windows Insider builds need optional data.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection\AllowTelemetry` = `1`

### No activity history

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Windows no longer stores or uploads a list of opened apps and files.

- Benefit: Less tracking on the PC and in the Microsoft account.
- What can break: Nothing on current versions. Timeline in old Windows 10 versions stays empty.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\System\PublishUserActivities` = `0`; `HKLM\SOFTWARE\Policies\Microsoft\Windows\System\UploadUserActivities` = `0`

### Turn off the telemetry service

Advanced, documented by Microsoft. Presets: gaming, extreme

Disables "Connected User Experiences and Telemetry" (DiagTrack), which sends diagnostic data.

- Benefit: No diagnostic uploads through this service, and one process less.
- What can break: Some Microsoft support tools and Insider builds do not work without it.
- Changes: service `DiagTrack`: disabled

### Turn off data collection tasks

Advanced, documented by Microsoft. Presets: gaming, extreme

Disables scheduled tasks for the customer experience program, compatibility data and disk statistics.

- Benefit: Avoids sudden disk activity from the compatibility check.
- What can break: Before a large update, Windows knows less about incompatible programs.
- Changes: task `\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser`: disabled; task `\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp`: disabled; task `\Microsoft\Windows\Application Experience\ProgramDataUpdater`: disabled; task `\Microsoft\Windows\Customer Experience Improvement Program\Consolidator`: disabled; task `\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip`: disabled; task `\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector`: disabled; task `\Microsoft\Windows\Feedback\Siuf\DmClient`: disabled; task `\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload`: disabled

## Built-in extras

### No search highlights

Safe, documented by Microsoft. Presets: safe, gaming, extreme

Removes the changing pictures and stories from the search box.

- Benefit: A calmer search window.
- What can break: Nothing.
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings\IsDynamicSearchBoxEnabled` = `0`

### No web results in Start

Advanced, documented by Microsoft. Presets: gaming, extreme

Start and Search only look for things on this PC.

- Benefit: Faster, quieter results, and what you type is not sent to Bing.
- What can break: Web answers and Store results disappear from Start.
- Changes: `HKCU\Software\Policies\Microsoft\Windows\Explorer\DisableSearchBoxSuggestions` = `1`; `HKCU\Software\Microsoft\Windows\CurrentVersion\Search\BingSearchEnabled` = `0`

### Turn off Widgets

Advanced, documented by Microsoft. Presets: gaming, extreme

Turns off the widgets board and its taskbar button.

- Benefit: Fewer background processes.
- What can break: Weather and news are gone from the taskbar and lock screen.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Dsh\AllowNewsAndInterests` = `0`

### Turn off News and interests

Advanced, documented by Microsoft. Presets: gaming, extreme

Removes the news and weather field from the Windows 10 taskbar.

- Benefit: Fewer background processes.
- What can break: Weather and news are gone from the taskbar.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Feeds\EnableFeeds` = `0`

### Turn off Recall

Advanced, documented by Microsoft

Stops Windows from saving snapshots of your screen and removes the feature's availability.

- Benefit: Nothing on your screen is recorded.
- What can break: Recall no longer works. Windows deletes the snapshots it already took, and undoing this tweak does not bring them back.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI\DisableAIDataAnalysis` = `1`; `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI\AllowRecallEnablement` = `0`

### No Edge in the background

Advanced, documented by Microsoft. Presets: gaming, extreme

Edge no longer starts with Windows or keeps running after you close it.

- Benefit: Less memory use if you use another browser.
- What can break: Edge opens a little slower. Its settings page says that it is managed.
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Edge\StartupBoostEnabled` = `0`; `HKLM\SOFTWARE\Policies\Microsoft\Edge\BackgroundModeEnabled` = `0`

## Left out on purpose

- Turning off Defender, the firewall or Windows Update
- Test signing mode and custom or third-party kernel drivers
- `useplatformclock` and other forced timer sources, because they usually make things slower
- Nagle, TCP window and "network booster" registry values, because current Windows ignores them or gains nothing measurable
- Cleaning the standby list or "RAM boosters", because they only make Windows read the same data again
- Deleting Prefetch files, because Windows then starts programs slower
