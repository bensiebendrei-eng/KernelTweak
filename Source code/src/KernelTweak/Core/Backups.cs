using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace KernelTweak.Core;

public sealed record ServiceRecord(string Name, string Start);
public sealed record TaskRecord(string Path, bool Enabled);
public sealed record AppRecord(string Name, string? Version, string Source, string? Id);
public sealed record RestorePointInfo(string Status, long Sequence = 0, string? Reason = null);

/// <summary>Parts of the backup that come from Windows itself.</summary>
public interface IBackupSource
{
    /// <summary>"on", "off" or "blocked" (by policy).</summary>
    string SystemProtection { get; }
    void EnableSystemProtection();
    /// <summary>False while Windows Management is silent. Windows cannot make restore points without it.</summary>
    bool ManagementAnswers { get; }
    /// <summary>Stops early, before anything is written, when a restore point cannot be made.</summary>
    void PrepareRestorePoint();
    long CreateRestorePoint(string description);
    void ExportBcd(string file);
    void ExportPowerPlan(string file);
    IReadOnlyList<ServiceRecord> Services();
    IReadOnlyList<TaskRecord> Tasks();
    IReadOnlyList<AppRecord> Apps();
}

public sealed record BackupFile(string Name, long Size, string Sha256);
public sealed record BackupChange(string Tweak, string Setting, string From, string To);

public sealed class BackupManifest
{
    public int Version { get; init; } = 1;
    public required string Id { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required string AppVersion { get; init; }
    /// <summary>"apply", "apps" or "restore".</summary>
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public required List<string> Items { get; init; }
    public required List<BackupChange> Changes { get; init; }
    public required List<Baseline> Settings { get; init; }
    public required List<BackupFile> Files { get; init; }
    public required RestorePointInfo RestorePoint { get; init; }
}

public sealed record BackupSummary(string Id, DateTimeOffset CreatedAt, string Kind, string Title, List<string> Items, RestorePointInfo? RestorePoint, long Size, bool First, bool Readable, string Outcome);

public sealed class BackupRequest
{
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public required List<string> Items { get; init; }
    public List<BackupChange> Changes { get; init; } = [];
    /// <summary>Address keys of the settings that will change right after this backup.</summary>
    public HashSet<string> ChangingKeys { get; init; } = [];
    /// <summary>"create" or "skip". Skipping only counts when Windows cannot make a restore point.</summary>
    public string RestorePoint { get; init; } = "create";
    /// <summary>Restores and undos save settings only; everything else saves the full set.</summary>
    public bool Full { get; init; } = true;
}

public sealed class BackupStore(AppPaths paths, IBackupSource source, Func<List<Baseline>> snapshot, JsonState<LedgerData> ledger, Func<bool> fullBackups, AppLog log)
{
    public const int Keep = 10;
    private const string ManifestName = "manifest.json";
    private const string OutcomeName = "outcome.txt";

    /// <summary>"on", "off", "blocked" (by policy), "silent" (Windows Management does not answer) or "not-wanted" (full backups are turned off).</summary>
    public string RestorePoints => !fullBackups() ? "not-wanted" : source.SystemProtection is var p && p == "on" && !source.ManagementAnswers ? "silent" : p;

    public BackupManifest Create(BackupRequest request, IProgressSink progress)
    {
        // Without full backups only the original values are saved. That needs nothing from Windows, and it never stops a change.
        var light = !fullBackups();
        var full = request.Full && !light;
        var protection = full ? source.SystemProtection : "";
        if (protection == "off" && request.RestorePoint != "skip")
            throw new UserException("System Protection is off, so Windows cannot make a restore point. Turn it on or choose to continue without one.", "protection-off");
        var without = protection switch
        {
            "" => "",
            "blocked" => "System Protection is blocked by policy",
            "off" => "System Protection is off",
            _ => request.RestorePoint == "skip" && !source.ManagementAnswers ? "Windows Management does not answer" : null
        };
        if (without is null) source.PrepareRestorePoint();

        var id = NewId();
        var dir = Path.Combine(paths.Backups, id);
        try
        {
            Directory.CreateDirectory(dir);
            progress.Step("Saving current settings", 4);
            var settings = snapshot();
            WriteText(dir, "settings.reg", RegFile.Build(settings.Where(s => s.Address.Kind == SettingKind.Registry), s => request.ChangingKeys.Contains(s.Address.Key)));
            var restorePoint = new RestorePointInfo(light && request.Full ? "not-wanted" : "not-needed");

            if (!light)
            {
                progress.Step("Saving the boot configuration", 8);
                source.ExportBcd(Path.Combine(dir, "bcd.bak"));
            }

            if (full)
            {
                progress.Step("Saving services", 12);
                var services = source.Services();
                if (services.Count == 0) throw new UserException("The list of services came back empty.");
                WriteJson(dir, "services.json", services);
                progress.Step("Saving scheduled tasks", 15);
                var tasks = source.Tasks();
                if (tasks.Count == 0) throw new UserException("The list of scheduled tasks came back empty.");
                WriteJson(dir, "tasks.json", tasks);
                progress.Step("Saving the power plan", 19);
                source.ExportPowerPlan(Path.Combine(dir, "power-plan.pow"));
                progress.Step("Saving the list of installed apps", 22);
                WriteJson(dir, "apps.json", source.Apps());

                if (without is null)
                {
                    progress.Step("Creating a Windows restore point (this can take a minute)", 26);
                    restorePoint = new("created", source.CreateRestorePoint($"KernelTweak {id}"));
                }
                else
                {
                    restorePoint = new("skipped", 0, without);
                    progress.Note("No Windows restore point: " + restorePoint.Reason + ".");
                }
            }

            WriteText(dir, "READ ME.txt", ReadMe);
            var manifest = new BackupManifest
            {
                Id = id,
                CreatedAt = DateTimeOffset.Now,
                AppVersion = AppInfo.Version,
                Kind = request.Kind,
                Title = request.Title,
                Items = request.Items,
                Changes = request.Changes,
                Settings = settings,
                RestorePoint = restorePoint,
                Files = Directory.EnumerateFiles(dir).Select(Describe).OrderBy(f => f.Name, StringComparer.Ordinal).ToList()
            };
            SafeFile.WriteAtomic(Path.Combine(dir, ManifestName), JsonSerializer.SerializeToUtf8Bytes(manifest, StateJson.Options));

            progress.Step("Checking the backup", 40);
            Verify(manifest, withBoot: !light);
            ledger.Update(l => l.FirstBackupId ??= id);
            SetOutcome(id, "started");
            log.Info($"Backup {id} created and verified ({manifest.Files.Count} files, restore point {restorePoint.Status}).");
            return manifest;
        }
        catch (Exception ex)
        {
            log.Error(light ? "The original values could not be saved as a backup" : "Backup failed, nothing was changed", ex);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (light) return new BackupManifest { Id = id, CreatedAt = DateTimeOffset.Now, AppVersion = AppInfo.Version, Kind = request.Kind, Title = request.Title, Items = [], Changes = [], Settings = [], RestorePoint = new("not-wanted"), Files = [] };
            throw new UserException($"The backup did not work, so nothing was changed. {ex.Message} You can turn off full backups in Settings.", ex is UserException u ? u.Code : "backup-failed");
        }
    }

    /// <summary>Reads the whole backup again from disk and compares it with what was meant to be saved.</summary>
    private void Verify(BackupManifest expected, bool withBoot)
    {
        var read = Load(expected.Id);
        if (read.Settings.Count != expected.Settings.Count) throw new UserException("The saved settings are incomplete.");
        var saved = read.Settings.ToDictionary(s => s.Address.Key, s => s.Value);
        foreach (var s in expected.Settings)
            if (!saved.TryGetValue(s.Address.Key, out var v) || !v.SameAs(s.Value) || v.MissingKeys != s.Value.MissingKeys)
                throw new UserException($"The saved value of {s.Address.Display} does not match.");
        CheckFiles(read);
        if (!withBoot) return;
        using var bcd = File.OpenRead(Path.Combine(paths.Backups, expected.Id, "bcd.bak"));
        Span<byte> magic = stackalloc byte[4];
        if (bcd.ReadAtLeast(magic, 4, false) < 4 || !magic.SequenceEqual("regf"u8)) throw new UserException("The boot configuration export is not valid.");
    }

    private void CheckFiles(BackupManifest m)
    {
        foreach (var f in m.Files)
        {
            var path = Path.Combine(paths.Backups, m.Id, Path.GetFileName(f.Name));
            if (!File.Exists(path)) throw new UserException($"The backup file {f.Name} is missing.", "backup-damaged");
            if (Describe(path) != f) throw new UserException($"The backup file {f.Name} is damaged.", "backup-damaged");
            if (f.Size == 0) throw new UserException($"The backup file {f.Name} is empty.", "backup-damaged");
        }
    }

    public BackupManifest Load(string id, bool checkFiles = false)
    {
        var path = Path.Combine(Folder(id), ManifestName);
        if (!File.Exists(path)) throw new UserException("That backup no longer exists.", "backup-missing");
        BackupManifest m;
        try { m = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllBytes(path), StateJson.Options) ?? throw new JsonException(); }
        catch (JsonException) { throw new UserException("That backup is damaged and cannot be read.", "backup-damaged"); }
        if (m.Id != id || m.Version != 1) throw new UserException("That backup is damaged and cannot be read.", "backup-damaged");
        if (checkFiles) CheckFiles(m);
        return m;
    }

    /// <summary>Turns an ID from the page into a folder. Only IDs this app creates are accepted.</summary>
    public string Folder(string id)
    {
        if (id.Length is < 15 or > 20 || id.Any(c => !char.IsAsciiDigit(c) && c != '-')) throw new UserException("Unknown backup.", "backup-missing");
        return Path.Combine(paths.Backups, id);
    }

    public List<BackupSummary> List()
    {
        if (!Directory.Exists(paths.Backups)) return [];
        var list = new List<BackupSummary>();
        foreach (var dir in new DirectoryInfo(paths.Backups).EnumerateDirectories())
        {
            var size = dir.EnumerateFiles().Sum(f => f.Length);
            var first = ledger.Value.FirstBackupId == dir.Name;
            try
            {
                var m = Load(dir.Name);
                list.Add(new(m.Id, m.CreatedAt, m.Kind, m.Title, m.Items, m.RestorePoint, size, first, true, Outcome(m.Id)));
            }
            catch (UserException)
            {
                if (DateTime.TryParseExact(dir.Name.Length >= 15 ? dir.Name[..15] : "", "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var when))
                    list.Add(new(dir.Name, when, "apply", "Unreadable backup", [], null, size, first, false, ""));
            }
        }
        return list.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id, StringComparer.Ordinal).ToList();
    }

    public void SetOutcome(string id, string text) { if (Directory.Exists(Folder(id))) File.WriteAllText(Path.Combine(Folder(id), OutcomeName), text); }
    private string Outcome(string id)
    {
        var f = Path.Combine(Folder(id), OutcomeName);
        return File.Exists(f) ? File.ReadAllText(f) : "";
    }

    public void Delete(string id)
    {
        var dir = Folder(id);
        if (!Directory.Exists(dir)) throw new UserException("That backup no longer exists.", "backup-missing");
        Directory.Delete(dir, recursive: true);
        log.Info($"Backup {id} deleted.");
    }

    /// <summary>Keeps the newest ten and the very first one.</summary>
    public void Prune()
    {
        foreach (var b in List().Skip(Keep).Where(b => !b.First))
            try { Delete(b.Id); } catch (IOException ex) { log.Error($"Could not remove old backup {b.Id}", ex); }
    }

    /// <summary>Copies a backup to a folder the user picked and checks the copy.</summary>
    public string CopyTo(string id, string destination)
    {
        var m = Load(id, checkFiles: true);
        var target = Path.Combine(destination, $"KernelTweak backup {id}");
        if (Directory.Exists(target) || File.Exists(target)) throw new UserException("That folder already has a copy of this backup.", "exists");
        Directory.CreateDirectory(target);
        foreach (var f in Directory.EnumerateFiles(Folder(id))) File.Copy(f, Path.Combine(target, Path.GetFileName(f)));
        foreach (var f in m.Files)
            if (Describe(Path.Combine(target, f.Name)) != f) throw new UserException($"The copy of {f.Name} does not match the original.");
        return target;
    }

    private string NewId()
    {
        var baseId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var id = baseId;
        for (var i = 2; Directory.Exists(Path.Combine(paths.Backups, id)); i++) id = $"{baseId}-{i}";
        return id;
    }

    private static BackupFile Describe(string path)
    {
        using var f = File.OpenRead(path);
        return new(Path.GetFileName(path), f.Length, Convert.ToHexString(SHA256.HashData(f)));
    }

    private static void WriteText(string dir, string name, string text) => File.WriteAllText(Path.Combine(dir, name), text, System.Text.Encoding.Unicode);
    private static void WriteJson<T>(string dir, string name, T value) => File.WriteAllBytes(Path.Combine(dir, name), JsonSerializer.SerializeToUtf8Bytes(value, StateJson.Options));

    private const string ReadMe =
        "KernelTweak backup\r\n\r\n" +
        "The easy way back is inside KernelTweak: open Backups and choose Restore.\r\n\r\n" +
        "manifest.json    What was about to change, and the value of every setting before that\r\n" +
        "settings.reg     The affected registry values. Double-click to import them\r\n" +
        "bcd.bak          Boot configuration (not when full backups are off). Restore with: bcdedit /import <path to bcd.bak>\r\n" +
        "services.json    Startup type of every service (full backups only)\r\n" +
        "tasks.json       State of every scheduled task (full backups only)\r\n" +
        "power-plan.pow   Active power plan. Restore with: powercfg /import <path to power-plan.pow>\r\n" +
        "apps.json        Installed apps. This is a list, not a copy: removed apps must be installed again\r\n\r\n" +
        "This folder can contain your account ID. Look through it before you share it.\r\n";
}

public static class AppInfo
{
    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
}
