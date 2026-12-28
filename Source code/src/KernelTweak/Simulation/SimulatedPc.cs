using KernelTweak.Cleaner;
using KernelTweak.Core;
using KernelTweak.Windows;

namespace KernelTweak.Simulation;

/// <summary>
/// A pretend PC for --simulate and for the tests. Settings live in memory and files in one temp folder,
/// so every feature can be tried without touching Windows.
/// </summary>
public sealed class SimulatedPc : ISystemProbe, IPowerSchemes, IBackupSource, IBootInfo, IBitLocker, IStoreApps, IInboxApps, ICleanerScheduler, IServiceControl
{
    public Dictionary<string, SettingValue> Values { get; } = [];
    public HashSet<string> RefuseWrites { get; } = [];
    public SystemInfo Info { get; set; }
    public string Protection { get; set; } = "on";
    public string BitLockerStatus { get; set; } = "off";
    public bool FailBcdExport { get; set; }
    public bool FailRestorePoint { get; set; }
    public bool NoServices { get; set; }
    public bool IgnoreWrites { get; set; }
    public int Delay { get; set; }
    /// <summary>How long the first look at the PC takes, in milliseconds.</summary>
    public int StartDelay { get; set; }
    public bool ManagementAnswers { get; set; } = true;
    public List<string> Log { get; } = [];
    private readonly List<StorePackage> _apps;
    private readonly HashSet<string> _staged = new(StringComparer.OrdinalIgnoreCase);
    private bool _oneDrive = true;
    private ScheduleOptions? _schedule;
    private long _sequence = 40;

    public SimulatedPc()
    {
        Info = new SystemInfo
        {
            WindowsName = "Windows 11", DisplayVersion = "25H2", Build = 26200, Revision = 7100, Edition = "Professional", CpuName = "Example CPU 8-Core", CpuVendor = "AMD",
            Gpus = ["Example Graphics 9000"], RamGb = 32, SystemDriveSsd = true, SecureBoot = true, MemoryIntegrityRunning = true, HagsSupported = true, RecallAvailable = true,
            BootTime = DateTimeOffset.Now.AddHours(-3),
            Devices =
            [
                new(@"PCI\VEN_10DE&DEV_0000&SUBSYS_00000000&REV_A1\4&1", "Example Graphics 9000", "gpu", 3),
                new(@"PCI\VEN_8086&DEV_0000&SUBSYS_00000000&REV_03\3&1", "Example Ethernet", "nic", 6)
            ]
        };
        _apps = new (string Name, string Title)[]
        {
            ("Clipchamp.Clipchamp", "Microsoft Clipchamp"), ("Microsoft.BingNews", "News"), ("Microsoft.BingWeather", "MSN Weather"), ("Microsoft.MicrosoftSolitaireCollection", "Solitaire & Casual Games"),
            ("Microsoft.WindowsFeedbackHub", "Feedback Hub"), ("Microsoft.Copilot", "Copilot"), ("MicrosoftWindows.Client.WebExperience", "Windows Web Experience Pack"), ("MSTeams", "Microsoft Teams"),
            ("Microsoft.OutlookForWindows", "Outlook for Windows"), ("Microsoft.GamingApp", "Xbox"), ("Microsoft.XboxGamingOverlay", "Game Bar"), ("Microsoft.XboxIdentityProvider", "Xbox Identity Provider"),
            ("Microsoft.WindowsStore", "Microsoft Store"), ("Microsoft.DesktopAppInstaller", "App Installer"), ("Microsoft.SecHealthUI", "Windows Security"), ("Microsoft.VCLibs.140.00", "Microsoft Visual C++ Runtime"),
            ("Microsoft.WindowsCalculator", "Windows Calculator"), ("Microsoft.ScreenSketch", "Snipping Tool"), ("Contoso.NotesApp", "Contoso Notes")
        }.Select(a => new StorePackage(a.Name, a.Name + "_8wekyb3d8bbwe", $"{a.Name}_1.0.0.0_x64__8wekyb3d8bbwe", a.Title, "1.0.0.0", false)).ToList();
    }

    /// <summary>Fills in the Windows defaults for everything the catalog knows.</summary>
    public void Seed(Catalog catalog)
    {
        foreach (var a in catalog.Tweaks.SelectMany(t => t.Actions))
        {
            var address = a.Type switch
            {
                "registry" => new SettingAddress(SettingKind.Registry, a.Key!, a.Name!),
                "service" => new(SettingKind.Service, a.Name!),
                "task" => new(SettingKind.Task, a.Key!),
                "power" => new(SettingKind.Power, $@"{ActiveScheme:D}\{a.Subgroup}\{a.Setting}", a.Source!),
                "memoryAgent" => new(SettingKind.MemoryAgent, "mmagent", a.Name!),
                _ => null
            };
            if (address is null) continue;
            var type = a.Type switch { "registry" => a.Kind ?? "string", "service" => "start", "task" => "state", "power" => "dword", _ => "bool" };
            Values[address.Key] = a.Default switch
            {
                "absent" => SettingValue.Absent(),
                { } d => SettingValue.Of(type, d),
                null when a.Type == "power" => SettingValue.Of(type, "1"),
                null => SettingValue.Absent()
            };
        }
        Values.Remove(new SettingAddress(SettingKind.Task, @"\Microsoft\Windows\Application Experience\ProgramDataUpdater").Key);
    }

    public SettingStores Stores() => new(Enum.GetValues<SettingKind>().Select(k => new Store(this, k)));

    private sealed class Store(SimulatedPc pc, SettingKind kind) : ISettingStore
    {
        public SettingKind Kind => kind;
        public SettingValue Read(SettingAddress a) => kind == SettingKind.Bcd && pc.LoaderId.Length == 0 ? SettingValue.Unavailable : pc.Values.GetValueOrDefault(a.Key) ?? (kind is SettingKind.Registry or SettingKind.Bcd ? SettingValue.Absent() : SettingValue.Unavailable);

        public void Write(SettingAddress a, SettingValue v)
        {
            pc.Wait(1);
            if (pc.RefuseWrites.Contains(a.Key)) throw new UnauthorizedAccessException();
            if (pc.IgnoreWrites) return;
            pc.Values[a.Key] = v.Exists ? v : SettingValue.Absent();
        }
    }

    private void Wait(int times) { if (Delay > 0) Thread.Sleep(Delay * times); }

    public SystemInfo Get(bool refresh = false)
    {
        var delay = StartDelay;
        StartDelay = 0;
        if (delay > 0) Thread.Sleep(delay);
        return Info with { BitLocker = BitLockerStatus };
    }

    public Guid ActiveScheme => new("381b4222-f694-41f0-9685-ff5bb260df2e");
    /// <summary>Started by another boot loader, so the running boot entry is unknown.</summary>
    public bool ForeignBoot { get; set; }
    public string LoaderId => ForeignBoot ? throw new UserException("This PC was started with a boot entry that is not in Windows' own list.", "boot-entry") : "{11111111-2222-3333-4444-555555555555}";
    public int ControlSet => 1;
    public string Status => BitLockerStatus;
    public void SuspendForOneRestart() => Log.Add("bitlocker suspended");

    public string SystemProtection => Protection;
    public void EnableSystemProtection() { Wait(4); Protection = "on"; }
    public void PrepareRestorePoint() { if (!ManagementAnswers) throw new UserException("Windows Management (WMI) is not answering.", "wmi-silent"); }
    public long CreateRestorePoint(string description)
    {
        Wait(8);
        if (FailRestorePoint) throw new UserException("Windows could not create a restore point (code 1).", "restore-point");
        Log.Add("restore point");
        return ++_sequence;
    }
    public void ExportBcd(string file)
    {
        Wait(1);
        if (FailBcdExport) throw new InvalidOperationException("bcdedit reported an error");
        File.WriteAllBytes(file, [.. "regf"u8, .. new byte[60]]);
    }
    public void ExportPowerPlan(string file) { Wait(1); File.WriteAllBytes(file, [.. "regf"u8, .. new byte[60]]); }
    public IReadOnlyList<ServiceRecord> Services() => NoServices ? [] : [new("DiagTrack", "auto"), new("SysMain", "auto"), new("WSearch", "delayed")];
    public IReadOnlyList<TaskRecord> Tasks() => [new(@"\Example\Task", true)];
    public IReadOnlyList<AppRecord> Apps() => _apps.Select(a => new AppRecord(a.DisplayName, a.Version, "Store", a.FamilyName)).ToList();

    IReadOnlyList<StorePackage> IStoreApps.List() => _apps.ToList();
    public void Remove(StorePackage app, bool block)
    {
        Wait(4);
        if (_apps.RemoveAll(a => a.FamilyName == app.FamilyName) == 0) throw new InvalidOperationException("Not installed");
        if (!block) _staged.Add(app.FamilyName);
        Log.Add($"removed {app.Name}{(block ? " and blocked" : "")}");
    }
    public bool TryReinstall(string familyName)
    {
        Wait(3);
        if (!_staged.Remove(familyName)) return false;
        var name = familyName.Split('_')[0];
        _apps.Add(new(name, familyName, $"{name}_1.0.0.0_x64__8wekyb3d8bbwe", name, "1.0.0.0", false));
        return true;
    }

    public EdgeStatus EdgeState { get; set; } = new(true, false, "Microsoft only supports uninstalling Edge on PCs set up in the European Economic Area. Forcing it elsewhere breaks updates and parts of Windows, so KernelTweak does not do it.", true);
    public OneDriveStatus OneDriveState { get; set; } = new(true, 2, [@"Budget\2026.xlsx", "notes.txt"], false, true, true);
    public EdgeStatus Edge() => EdgeState;
    public OneDriveStatus OneDrive() => OneDriveState with { Installed = _oneDrive };
    public void UninstallOneDrive(IProgressSink progress) { progress.Step("Running Microsoft's OneDrive uninstaller", 60); Wait(8); _oneDrive = false; }
    public void ReinstallOneDrive() => _oneDrive = true;

    ScheduleState ICleanerScheduler.State => new(_schedule is not null, _schedule);
    public void Enable(ScheduleOptions options) { Wait(2); _schedule = options; }
    public void Disable() => _schedule = null;
    public string TryStop(string name) { Wait(1); Log.Add($"stop {name}"); return name == "RetailDemo" ? "not running" : "stopped"; }

    /// <summary>Creates old and new example files so the cleaner has something to find.</summary>
    public static CleanerFolders CreateFiles(string root)
    {
        var folders = new CleanerFolders(Path.Combine(root, "Local"), Path.Combine(root, "ProgramData"), Path.Combine(root, "Windows"));
        var random = new Random(7);
        void Make(string folder, int count, string pattern, int days)
        {
            Directory.CreateDirectory(folder);
            for (var i = 0; i < count; i++)
            {
                var file = Path.Combine(folder, string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, i));
                var data = new byte[random.Next(20_000, 900_000)];
                File.WriteAllBytes(file, data);
                var when = DateTime.UtcNow.AddDays(-days);
                File.SetCreationTimeUtc(file, when);
                File.SetLastWriteTimeUtc(file, when);
            }
        }
        Make(Path.Combine(folders.LocalAppData, "Temp"), 60, "setup-{0}.tmp", 9);
        Make(Path.Combine(folders.LocalAppData, "Temp", "installer"), 20, "part{0}.bin", 30);
        Make(Path.Combine(folders.LocalAppData, "Temp"), 4, "in-use-today-{0}.tmp", 0);
        Make(Path.Combine(folders.Windows, "Temp"), 15, "log{0}.etl", 12);
        Make(Path.Combine(folders.ProgramData, @"Microsoft\Windows\WER\ReportArchive\AppCrash_example"), 6, "Report{0}.wer", 40);
        Make(Path.Combine(folders.LocalAppData, "CrashDumps"), 3, "example.exe.{0}.dmp", 20);
        Make(Path.Combine(folders.LocalAppData, @"Microsoft\Windows\Explorer"), 5, "thumbcache_{0}.db", 3);
        Make(Path.Combine(folders.LocalAppData, "D3DSCache", "a1b2"), 12, "{0}.val", 5);
        return folders;
    }
}
