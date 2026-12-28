using System.Globalization;
using System.Text.RegularExpressions;
using KernelTweak.Core;
using Microsoft.Win32;

namespace KernelTweak.Windows;

/// <summary>
/// Boot configuration. Values are read from the loaded BCD hive because bcdedit's text output is
/// translated into the Windows language. Changes always go through bcdedit.
/// </summary>
public sealed partial class BcdStore : ISettingStore, IBootInfo
{
    public sealed record Element(uint Id, string Type);

    /// <summary>The only boot elements this app may change.</summary>
    public static readonly IReadOnlyDictionary<string, Element> Elements = new Dictionary<string, Element>
    {
        ["disabledynamictick"] = new(0x260000A5, "bool"),
        ["useplatformtick"] = new(0x260000A4, "bool"),
        ["useplatformclock"] = new(0x260000A2, "bool"),
        ["tscsyncpolicy"] = new(0x250000A6, "tsc"),
        ["hypervisorlaunchtype"] = new(0x250000F0, "hypervisor"),
    };

    private readonly RegistryKey _root;
    private readonly string _path;
    private readonly Lazy<string> _loader;
    public SettingKind Kind => SettingKind.Bcd;

    public BcdStore() : this(Registry.LocalMachine, "BCD00000000", FindLoader) { }

    internal BcdStore(RegistryKey root, string path, Func<string> loader)
    {
        _root = root;
        _path = path;
        _loader = new Lazy<string>(loader);
    }

    public string LoaderId => _loader.Value;

    public int ControlSet
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\Select");
            return key?.GetValue("Current") as int? ?? throw new InvalidOperationException("The current control set is unknown");
        }
    }

    [GeneratedRegex(@"\{[0-9a-f]{8}-([0-9a-f]{4}-){3}[0-9a-f]{12}\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GuidPattern();

    // With /v the first GUID in the output is the entry's own identifier, whatever the language.
    private static string FindLoader()
    {
        var r = SystemTool.Run("bcdedit.exe", ["/enum", "{current}", "/v"], 20);
        var m = GuidPattern().Match(r.Output);
        // Another boot loader can start Windows with an entry that is not in Windows' own list. Guessing one could break the start.
        return r.ExitCode == 0 && m.Success ? m.Value.ToLowerInvariant()
            : throw new UserException("This PC was started with a boot entry that is not in Windows' own list, for example by another boot loader. KernelTweak leaves boot settings alone then.", "boot-entry");
    }

    public SettingValue Read(SettingAddress a)
    {
        var e = Elements[a.Name];
        using var entry = _root.OpenSubKey($@"{_path}\Objects\{LoaderId}\Elements") ??
            throw new UnauthorizedAccessException("The boot configuration cannot be read.");
        using var key = entry.OpenSubKey(e.Id.ToString("x8", CultureInfo.InvariantCulture));
        if (key?.GetValue("Element") is not byte[] { Length: > 0 } raw) return SettingValue.Absent();
        return SettingValue.Of(e.Type, e.Type == "bool"
            ? (raw[0] != 0 ? "true" : "false")
            : (raw.Length >= 8 ? BitConverter.ToUInt64(raw) : raw[0]).ToString(CultureInfo.InvariantCulture));
    }

    public void Write(SettingAddress a, SettingValue v)
    {
        if (!Elements.ContainsKey(a.Name)) throw new InvalidOperationException("Unknown boot element");
        if (v.Exists) SystemTool.Require("bcdedit.exe", ["/set", LoaderId, a.Name, ToArgument(a.Name, v.Data!)]);
        else if (Read(a).Exists) SystemTool.Require("bcdedit.exe", ["/deletevalue", LoaderId, a.Name]);
    }

    /// <summary>Turns a stored value into the word bcdedit expects.</summary>
    public static string ToArgument(string element, string data) => (Elements[element].Type, data) switch
    {
        ("bool", "true") => "yes",
        ("bool", "false") => "no",
        ("tsc", "0") => "default", ("tsc", "1") => "legacy", ("tsc", "2") => "enhanced",
        ("hypervisor", "0") => "off", ("hypervisor", "1") => "auto",
        _ => throw new InvalidOperationException($"Unsupported value for {element}")
    };
}
