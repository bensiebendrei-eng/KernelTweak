using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KernelTweak.Core;

[JsonConverter(typeof(JsonStringEnumConverter<Risk>))]
public enum Risk { Safe, Advanced, Extreme }

public sealed class TweakAction
{
    public required string Type { get; init; }
    public string? Key { get; init; }
    public string? Name { get; init; }
    public string? Kind { get; init; }
    public string? Value { get; init; }
    /// <summary>"absent", a value, or null when the Windows default is not known.</summary>
    public string? Default { get; init; }
    /// <summary>For "a=1;b=2;" style strings: only this part is changed, the rest stays.</summary>
    public string? Merge { get; init; }
    public string? Subgroup { get; init; }
    public string? Setting { get; init; }
    public string? Source { get; init; }
    public string? Device { get; init; }
    public string? NeedsInterrupt { get; init; }
}

public sealed class Requirements
{
    public int? MinBuild { get; init; }
    public int? MaxBuild { get; init; }
    public bool DesktopOnly { get; init; }
    public int? MinRamGb { get; init; }
    public int? MaxRamGb { get; init; }
    public bool Ssd { get; init; }
    public string? CpuVendor { get; init; }
    public string[]? Editions { get; init; }
    public bool NotDualCcdX3d { get; init; }
    public string? Feature { get; init; }
}

public sealed class Tweak
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public required string Name { get; init; }
    public required Risk Risk { get; init; }
    /// <summary>"documented", "established" or "unproven".</summary>
    public required string Evidence { get; init; }
    public required string Description { get; init; }
    public required string Benefit { get; init; }
    public required string Breaks { get; init; }
    /// <summary>"none", "signout" or "restart".</summary>
    public required string Restart { get; init; }
    public string[] Presets { get; init; } = [];
    public string[] Warnings { get; init; } = [];
    public Requirements Requires { get; init; } = new();
    public required TweakAction[] Actions { get; init; }
}

public sealed class Category
{
    public required string Id { get; init; }
    public required string Page { get; init; }
    public required string Name { get; init; }
    public required string Summary { get; init; }
}

public sealed class Preset
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
}

public sealed class CatalogFile
{
    public Category[] Categories { get; init; } = [];
    public Preset[] Presets { get; init; } = [];
    public Tweak[] Tweaks { get; init; } = [];
}

/// <summary>All tweaks the app knows. Loaded from embedded JSON and checked before use.</summary>
public sealed class Catalog
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly Dictionary<string, Tweak> _byId;
    public IReadOnlyList<Category> Categories { get; }
    public IReadOnlyList<Preset> Presets { get; }
    public IReadOnlyList<Tweak> Tweaks { get; }

    public Catalog(IEnumerable<CatalogFile> files)
    {
        var all = files.ToList();
        Categories = all.SelectMany(f => f.Categories).ToList();
        Presets = all.SelectMany(f => f.Presets).ToList();
        Tweaks = all.SelectMany(f => f.Tweaks).ToList();
        _byId = Tweaks.ToDictionary(t => t.Id, StringComparer.Ordinal);
        Validate();
    }

    public Tweak? Find(string id) => _byId.GetValueOrDefault(id);

    public Tweak Get(string id) => Find(id) ?? throw new UserException("Unknown tweak.", "unknown-tweak");

    public IEnumerable<Tweak> InPreset(string preset) => Tweaks.Where(t => t.Presets.Contains(preset));

    public static Catalog LoadEmbedded()
    {
        var asm = typeof(Catalog).Assembly;
        var files = asm.GetManifestResourceNames().Where(n => n.StartsWith("data/tweaks", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n => ReadEmbedded<CatalogFile>(asm, n));
        return new Catalog(files);
    }

    public static T ReadEmbedded<T>(Assembly asm, string name)
    {
        using var stream = asm.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing resource {name}");
        return JsonSerializer.Deserialize<T>(stream, Json) ?? throw new InvalidOperationException($"Empty resource {name}");
    }

    private void Validate()
    {
        var categories = Categories.Select(c => c.Id).ToHashSet();
        var presets = Presets.Select(p => p.Id).ToHashSet();
        foreach (var t in Tweaks)
        {
            void Fail(string why) => throw new InvalidOperationException($"Tweak {t.Id}: {why}");
            if (!categories.Contains(t.Category)) Fail("unknown category");
            if (t.Actions.Length == 0) Fail("no actions");
            if (t.Evidence is not ("documented" or "established" or "unproven")) Fail("bad evidence value");
            if (t.Restart is not ("none" or "signout" or "restart")) Fail("bad restart value");
            if (t.Presets.Any(p => !presets.Contains(p))) Fail("unknown preset");
            if (t.Evidence == "unproven" && t.Presets.Length > 0) Fail("unproven tweaks cannot be in a preset");
            if (t.Presets.Contains("safe") && t.Risk != Risk.Safe) Fail("the Safe preset only takes safe tweaks");
            if (t.Presets.Contains("gaming") && t.Risk == Risk.Extreme) Fail("the Gaming preset cannot contain extreme tweaks");
            foreach (var a in t.Actions)
            {
                var ok = a.Type switch
                {
                    "registry" => a.Key is { } k && (k.StartsWith(@"HKLM\", StringComparison.Ordinal) || k.StartsWith(@"HKCU\", StringComparison.Ordinal)) &&
                                  a.Name is not null && (a.Merge is not null || (a.Kind is "dword" or "qword" or "string" or "expandstring" && a.Value is not null)),
                    "service" => a.Name is not null && a.Value is "auto" or "delayed" or "manual" or "disabled",
                    "task" => a.Key?.StartsWith('\\') == true && a.Value is "enabled" or "disabled",
                    "bcd" => a.Name is not null && Windows.BcdStore.Elements.ContainsKey(a.Name) && a.Value is not null,
                    "power" => Guid.TryParse(a.Subgroup, out _) && Guid.TryParse(a.Setting, out _) && a.Source is "ac" or "dc" && uint.TryParse(a.Value, out _),
                    "device" => a.Device is "gpu" or "nic" && a.Key is not null && a.Name is not null && a.Kind == "dword" && a.Value is not null,
                    "memoryAgent" => a.Name is not null && a.Value is "true" or "false",
                    _ => false
                };
                if (!ok) Fail($"invalid {a.Type} action");
                if (IsForbidden(a)) Fail("touches a protected security component");
            }
        }
    }

    // Defender, the firewall and Windows Update are off limits for every definition.
    private static readonly string[] ForbiddenServices =
        ["WinDefend", "WdNisSvc", "WdFilter", "Sense", "SecurityHealthService", "wscsvc", "mpssvc", "BFE", "wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS", "CryptSvc", "TrustedInstaller"];
    private static readonly string[] ForbiddenTasks = ["Windows Defender", @"\WindowsUpdate\", @"\UpdateOrchestrator\", @"\WaaSMedic\", @"\ExploitGuard\", @"\SystemRestore\"];
    private static readonly string[] ForbiddenKeys =
        ["Windows Defender", "WindowsFirewall", "SharedAccess", @"Policies\Microsoft\Windows\WindowsUpdate", @"\WindowsUpdate\"];

    private static bool IsForbidden(TweakAction a) => a.Type switch
    {
        "service" => ForbiddenServices.Contains(a.Name, StringComparer.OrdinalIgnoreCase),
        "registry" => ForbiddenKeys.Any(k => a.Key!.Contains(k, StringComparison.OrdinalIgnoreCase)) ||
                      ForbiddenServices.Any(s => a.Key!.Contains($@"\Services\{s}", StringComparison.OrdinalIgnoreCase)),
        "task" => ForbiddenTasks.Any(t => a.Key!.Contains(t, StringComparison.OrdinalIgnoreCase)),
        "bcd" => a.Name is "testsigning" or "nointegritychecks" or "safeboot",
        _ => false
    };
}
