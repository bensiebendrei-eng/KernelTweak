using KernelTweak.Cleaner;
using KernelTweak.Core;
using KernelTweak.Server;
using KernelTweak.Simulation;
using KernelTweak.Windows;

namespace KernelTweak.App;

/// <summary>Builds the app either on real Windows or on the simulated PC. Nothing else decides between them.</summary>
public static class Composition
{
    private static CleanTargets CleanerData => Catalog.ReadEmbedded<CleanTargets>(typeof(Composition).Assembly, "data/cleaner.json");
    private static AppRules AppData => Catalog.ReadEmbedded<AppRules>(typeof(Composition).Assembly, "data/apps.json");

    public static AppServices ForWindows(UserContext user, Func<Form?> window)
    {
        var paths = AppPaths.ForMachine(user.LocalAppData);
        paths.Create();
        var log = OpenLog(paths, user);
        var power = new PowerStore();
        var services = new ServiceStore();
        var bcd = new BcdStore();
        var bitLocker = new BitLocker();
        var shell = new DesktopShell(window);
        var stores = new SettingStores([new RegistryStore(user.Sid), services, new TaskStore(), bcd, power, new MemoryAgentStore()]);
        return Build(false, paths, log, new SystemProbe(bitLocker, log), power, stores, new BackupSource(power, user), bcd, bitLocker,
            new CleanerFolders(user.LocalAppData, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.Windows)),
            services, new CleanerScheduler(paths, user, log), new StoreApps(user), new InboxApps(user, shell, log), shell);
    }

    public static AppServices ForSimulation(SimulatedPc pc, AppPaths paths, CleanerFolders cleaner, IDesktopShell shell)
    {
        paths.Create();
        var log = new AppLog(paths.Logs, new Redactor([Environment.UserName], [Environment.MachineName]));
        pc.Seed(Catalog.LoadEmbedded());
        return Build(true, paths, log, pc, pc, pc.Stores(), pc, pc, pc, cleaner, pc, pc, pc, pc, shell);
    }

    public static AppLog OpenLog(AppPaths paths, UserContext user) =>
        new(paths.Logs, new Redactor([user.UserName, Environment.UserName, Path.GetFileName(user.ProfilePath)], [Environment.MachineName, Environment.UserDomainName == Environment.MachineName ? null : Environment.UserDomainName]));

    /// <summary>Only what the scheduled run needs.</summary>
    public static (CleanerEngine Engine, JsonState<AppSettings> Settings, AppLog Log) ForScheduledCleaner(UserContext user)
    {
        var paths = AppPaths.ForMachine(user.LocalAppData);
        paths.Create();
        var log = OpenLog(paths, user);
        var folders = new CleanerFolders(user.LocalAppData, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        return (new CleanerEngine(CleanerData, folders, new ServiceStore(), log), new(paths.SettingsFile, () => new AppSettings()), log);
    }

    private static AppServices Build(bool simulated, AppPaths paths, AppLog log, ISystemProbe probe, IPowerSchemes power, SettingStores stores, IBackupSource source, IBootInfo boot,
        IBitLocker bitLocker, CleanerFolders cleaner, IServiceControl services, ICleanerScheduler scheduler, IStoreApps apps, IInboxApps inbox, IDesktopShell shell)
    {
        log.Prune();
        var catalog = Catalog.LoadEmbedded();
        var ledger = new JsonState<LedgerData>(paths.LedgerFile, () => new LedgerData());
        var settings = new JsonState<AppSettings>(paths.SettingsFile, () => new AppSettings());
        var planner = new Planner(catalog, new TweakResolver(probe, power), stores, probe, ledger, settings);
        var backups = new BackupStore(paths, source, planner.Snapshot, ledger, () => settings.Value.FullBackups, log);
        var recovery = new RecoveryWriter(paths, boot, log);
        var removed = new JsonState<RemovedApps>(Path.Combine(paths.Root, "removed-apps.json"), () => new RemovedApps());
        return new AppServices
        {
            Simulated = simulated, Paths = paths, Log = log, Catalog = catalog, Probe = probe, Planner = planner, Backups = backups, BackupSource = source, Recovery = recovery,
            Ledger = ledger, Settings = settings, Shell = shell, Inbox = inbox, Scheduler = scheduler,
            Engine = new ApplyEngine(catalog, planner, stores, backups, recovery, bitLocker, ledger, log),
            Cleaner = new CleanerEngine(CleanerData, cleaner, services, log, simulated ? _ => false : null),
            Debloat = new Debloat(AppData, apps, backups, removed, probe, log),
            Jobs = new JobRunner(log),
            Startup = new Startup(
            [
                new("pc", "Looking at your PC", 1500, () => probe.Get()),
                new("settings", "Reading your current settings", 1500, () => { foreach (var t in catalog.Tweaks) planner.StateOf(t); }),
                new("backups", "Checking your backups", 100, () => backups.List())
            ], new(Path.Combine(paths.Root, "start-times.json"), () => new StartTimes()), log)
        };
    }
}

/// <summary>File dialogs work as usual in simulation, but nothing is opened or started.</summary>
public sealed class SimulatedShell(IDesktopShell dialogs) : IDesktopShell
{
    public void Open(string uri) { }
    public void RunAsUser(string exe, string arguments) { }
    public string? PickFolder(string title) => dialogs.PickFolder(title);
    public string? PickSaveFile(string title, string suggestedName, string filter) => dialogs.PickSaveFile(title, suggestedName, filter);
    public string? PickOpenFile(string title, string filter) => dialogs.PickOpenFile(title, filter);
}
