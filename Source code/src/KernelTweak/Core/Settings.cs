using System.Text.Json.Serialization;

namespace KernelTweak.Core;

[JsonConverter(typeof(JsonStringEnumConverter<SettingKind>))]
public enum SettingKind { Registry, Service, Task, Bcd, Power, MemoryAgent }

/// <summary>Points at exactly one Windows setting, for example one registry value.</summary>
public sealed record SettingAddress(SettingKind Kind, string Path, string Name = "")
{
    [JsonIgnore] public string Key => $"{Kind}:{Path}|{Name}".ToLowerInvariant();

    [JsonIgnore] public string Display => Kind switch
    {
        SettingKind.Registry => $"{Path}\\{(Name.Length == 0 ? "(Default)" : Name)}",
        SettingKind.Service => $"Service {Path}, startup type",
        SettingKind.Task => $"Scheduled task {Path}",
        SettingKind.Bcd => $"Boot configuration {Name}",
        SettingKind.Power => $"Power plan setting {Path.Split('\\').Last()} ({(Name == "ac" ? "plugged in" : "on battery")})",
        SettingKind.MemoryAgent => $"Memory manager {Name}",
        _ => $"{Path} {Name}"
    };

    public bool Equals(SettingAddress? other) => other is not null && Key == other.Key;
    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
}

/// <summary>
/// A captured value. <see cref="Available"/> is false when the thing itself (service, task, device)
/// is not on this PC. <see cref="Exists"/> is false when Windows is using its built-in default.
/// </summary>
public sealed record SettingValue(bool Available, bool Exists, string? Type, string? Data, int MissingKeys = 0)
{
    public static readonly SettingValue Unavailable = new(false, false, null, null);
    public static SettingValue Absent(int missingKeys = 0) => new(true, false, null, null, missingKeys);
    public static SettingValue Of(string type, string data) => new(true, true, type.ToLowerInvariant(), data);

    public bool SameAs(SettingValue? other) =>
        other is not null && Available == other.Available && Exists == other.Exists &&
        (!Exists || (string.Equals(Type, other.Type, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(Data, other.Data, StringComparison.Ordinal)));

    [JsonIgnore] public string Display => !Available ? "not present" : !Exists ? "not set" :
        Type is "dword" or "qword" && ulong.TryParse(Data, out var n) && n > 9 ? $"{n} (0x{n:X})" :
        string.IsNullOrEmpty(Data) ? "(empty)" : Data!;
}

/// <summary>Reads and writes one kind of setting. Implementations never interpret tweak definitions.</summary>
public interface ISettingStore
{
    SettingKind Kind { get; }
    SettingValue Read(SettingAddress address);
    void Write(SettingAddress address, SettingValue value);
}

public sealed class SettingStores(IEnumerable<ISettingStore> stores)
{
    private readonly Dictionary<SettingKind, ISettingStore> _stores = stores.ToDictionary(s => s.Kind);

    public SettingValue Read(SettingAddress a) => _stores[a.Kind].Read(a);
    public void Write(SettingAddress a, SettingValue v) => _stores[a.Kind].Write(a, v);

    /// <summary>Writes, reads the value back and throws when Windows did not keep it.</summary>
    public void WriteVerified(SettingAddress a, SettingValue v)
    {
        Write(a, v);
        var now = Read(a);
        if (!now.SameAs(v))
            throw new InvalidOperationException($"Windows did not keep the change to {a.Display}. It is still {now.Display}.");
    }
}

/// <summary>An error whose message is written for the user.</summary>
public class UserException(string message, string code = "failed") : Exception(message)
{
    public string Code { get; } = code;
}
