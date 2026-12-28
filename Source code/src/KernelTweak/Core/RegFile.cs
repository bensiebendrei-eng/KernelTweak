using System.Globalization;
using System.Text;

namespace KernelTweak.Core;

/// <summary>Writes .reg files that regedit and reg.exe can import, on any Windows language.</summary>
public static class RegFile
{
    private const string Header = "Windows Registry Editor Version 5.00\r\n";

    /// <param name="mustRevert">Settings that are about to change. For these, a value in a key that did not exist yet is written as "remove".</param>
    public static string Build(IEnumerable<Baseline> values, Func<Baseline, bool> mustRevert, Func<string, string?>? mapKey = null)
    {
        mapKey ??= FullKey;
        var sb = new StringBuilder(Header);
        foreach (var group in values.Where(v => v.Value.Available).GroupBy(v => mapKey(v.Address.Path), StringComparer.OrdinalIgnoreCase))
        {
            if (group.Key is null) continue;
            var set = group.ToList();
            // Importing "remove this value" also creates its key, so only do that where it matters.
            set.RemoveAll(v => !v.Value.Exists && v.Value.MissingKeys > 0 && !mustRevert(v));
            if (set.Count == 0) continue;
            sb.Append("\r\n[").Append(group.Key).Append("]\r\n");
            foreach (var v in set) sb.Append(Name(v.Address.Name)).Append('=').Append(v.Value.Exists ? Data(v.Value) : "-").Append("\r\n");
        }
        return sb.Append("\r\n").ToString();
    }

    public static string FullKey(string path) =>
        path.StartsWith(@"HKLM\", StringComparison.Ordinal) ? @"HKEY_LOCAL_MACHINE\" + path[5..] :
        path.StartsWith(@"HKCU\", StringComparison.Ordinal) ? @"HKEY_CURRENT_USER\" + path[5..] : path;

    private static string Name(string name) => name.Length == 0 ? "@" : $"\"{Escape(name)}\"";
    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Data(SettingValue v)
    {
        var d = v.Data ?? "";
        return v.Type switch
        {
            "dword" => "dword:" + uint.Parse(d, CultureInfo.InvariantCulture).ToString("x8", CultureInfo.InvariantCulture),
            "qword" => "hex(b):" + Hex(BitConverter.GetBytes(ulong.Parse(d, CultureInfo.InvariantCulture))),
            "string" when !d.AsSpan().ContainsAny('\r', '\n', '\0') => $"\"{Escape(d)}\"",
            "string" => "hex(1):" + Hex(Encoding.Unicode.GetBytes(d + "\0")),
            "expandstring" => "hex(2):" + Hex(Encoding.Unicode.GetBytes(d + "\0")),
            "multistring" => "hex(7):" + Hex(Convert.FromHexString(d)),
            "binary" => "hex:" + Hex(Convert.FromHexString(d)),
            "none" => "hex(0):" + Hex(Convert.FromHexString(d)),
            _ => throw new InvalidOperationException($"Cannot export registry type {v.Type}")
        };
    }

    private static string Hex(byte[] bytes) => string.Join(',', bytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
}
