using System.Text.Json;

namespace KernelTweak.Core;

public sealed record AppSettings
{
    public bool WelcomeAccepted { get; init; }
    public bool ExtremeUnlocked { get; init; }
    public bool BackgroundMotion { get; init; } = true;
    /// <summary>Off: only the original values are saved before a change, and nothing waits for Windows.</summary>
    public bool FullBackups { get; init; } = true;
    public string[] CleanerTargets { get; init; } = [];
}

public sealed class LedgerSetting
{
    public required SettingAddress Address { get; init; }
    public required SettingValue Original { get; init; }
    public required SettingValue Applied { get; init; }
}

public sealed class LedgerEntry
{
    public required string TweakId { get; init; }
    public required DateTimeOffset AppliedAt { get; init; }
    public required string BackupId { get; init; }
    public required List<LedgerSetting> Settings { get; init; }
}

public sealed class Baseline
{
    public required SettingAddress Address { get; init; }
    public required SettingValue Value { get; init; }
}

public sealed class LedgerData
{
    public int Version { get; init; } = 1;
    /// <summary>Tweaks that are on because of this app, with the values to go back to.</summary>
    public Dictionary<string, LedgerEntry> Applied { get; init; } = [];
    /// <summary>Every setting this app ever changed, with the value from before the first change.</summary>
    public Dictionary<string, Baseline> Touched { get; init; } = [];
    public string? FirstBackupId { get; set; }
    public DateTimeOffset? RestartNeededSince { get; set; }
    public DateTimeOffset? SignOutNeededSince { get; set; }
}

public sealed class JsonState<T>(string path, Func<T> create) where T : class
{
    private readonly Lock _gate = new();
    private T? _value;

    public T Value
    {
        get
        {
            lock (_gate) return _value ??= Load();
        }
    }

    private T Load()
    {
        if (!File.Exists(path)) return create();
        try { return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), StateJson.Options) ?? create(); }
        catch (JsonException)
        {
            // Never silently drop saved originals: keep the unreadable file and stop.
            throw new UserException($"The file {Path.GetFileName(path)} is damaged. It was left in place so nothing is lost. Restore a backup or move that file away.", "state-damaged");
        }
    }

    public void Save(T value)
    {
        lock (_gate)
        {
            SafeFile.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(value, StateJson.Options));
            _value = value;
        }
    }

    public void Update(Action<T> change)
    {
        lock (_gate)
        {
            var v = Value;
            change(v);
            Save(v);
        }
    }
}

public static class StateJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}
