using System.Text.Json;

namespace KernelTweak.Core;

public sealed record PresetFile(string Format, int Version, string[] Tweaks);
public sealed record PresetImport(List<string> Accepted, List<string> Unavailable, int Unknown, int Extreme);

/// <summary>Custom presets are plain lists of tweak IDs. Imported files are untrusted.</summary>
public static class Presets
{
    public const int MaxBytes = 64 * 1024;
    private const string Format = "kerneltweak-preset";

    public static string Export(IEnumerable<string> ids, Catalog catalog) =>
        JsonSerializer.Serialize(new PresetFile(Format, 1, ids.Select(i => catalog.Get(i).Id).Distinct().Order(StringComparer.Ordinal).ToArray()), StateJson.Options);

    public static PresetImport Import(byte[] content, Catalog catalog, Func<Tweak, string?> blocked, bool extremeUnlocked)
    {
        if (content.Length > MaxBytes) throw new UserException("That file is too large to be a preset.", "bad-preset");
        PresetFile? file;
        try
        {
            file = JsonSerializer.Deserialize<PresetFile>(content, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                MaxDepth = 4,
                UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
            });
        }
        catch (JsonException) { throw new UserException("That file is not a KernelTweak preset.", "bad-preset"); }
        if (file is not { Format: Format, Version: 1, Tweaks: not null }) throw new UserException("That file is not a KernelTweak preset.", "bad-preset");

        var accepted = new List<string>();
        var unavailable = new List<string>();
        int unknown = 0, extreme = 0;
        foreach (var id in file.Tweaks.Distinct())
        {
            if (id is null || catalog.Find(id) is not { } t) { unknown++; continue; }
            if (t.Risk == Risk.Extreme && !extremeUnlocked) { extreme++; continue; }
            if (blocked(t) is not null) { unavailable.Add(t.Name); continue; }
            accepted.Add(t.Id);
        }
        return new(accepted, unavailable, unknown, extreme);
    }
}
