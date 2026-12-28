using System.Globalization;
using KernelTweak.Core;
using Microsoft.Win32;

namespace KernelTweak.Windows;

public sealed class RegistryStore : ISettingStore
{
    private readonly Func<string, (RegistryKey Root, string Path)> _map;
    public SettingKind Kind => SettingKind.Registry;

    /// <summary>HKCU paths go to the signed-in person's hive, even when another account approved the prompt.</summary>
    public RegistryStore(string userSid) => _map = path =>
        path.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase) ? (Registry.LocalMachine, path[5..]) :
        path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase) ? (Registry.Users, $@"{userSid}\{path[5..]}") :
        throw new InvalidOperationException("Only HKLM and HKCU paths are allowed");

    /// <summary>Test constructor: everything happens under one throwaway key.</summary>
    internal RegistryStore(RegistryKey root, string prefix) => _map = path => (root, $@"{prefix}\{path}");

    public SettingValue Read(SettingAddress a)
    {
        var (root, path) = _map(a.Path);
        using var key = root.OpenSubKey(path);
        if (key is null) return SettingValue.Absent(MissingLevels(root, path));
        var data = key.GetValue(a.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (data is null) return SettingValue.Absent();
        var kind = key.GetValueKind(a.Name);
        return kind switch
        {
            RegistryValueKind.DWord => SettingValue.Of("dword", unchecked((uint)(int)data).ToString(CultureInfo.InvariantCulture)),
            RegistryValueKind.QWord => SettingValue.Of("qword", unchecked((ulong)(long)data).ToString(CultureInfo.InvariantCulture)),
            RegistryValueKind.String => SettingValue.Of("string", (string)data),
            RegistryValueKind.ExpandString => SettingValue.Of("expandstring", (string)data),
            RegistryValueKind.MultiString => SettingValue.Of("multistring", Convert.ToHexString(
                System.Text.Encoding.Unicode.GetBytes(string.Concat(((string[])data).Select(s => s + "\0")) + "\0"))),
            RegistryValueKind.Binary => SettingValue.Of("binary", Convert.ToHexString((byte[])data)),
            RegistryValueKind.None => SettingValue.Of("none", Convert.ToHexString((byte[])data)),
            _ => throw new InvalidOperationException($"Unsupported registry type at {a.Display}")
        };
    }

    private static int MissingLevels(RegistryKey root, string path)
    {
        var missing = 0;
        while (path.Length > 0)
        {
            using (var key = root.OpenSubKey(path)) if (key is not null) break;
            missing++;
            var cut = path.LastIndexOf('\\');
            path = cut < 0 ? "" : path[..cut];
        }
        return missing;
    }

    public void Write(SettingAddress a, SettingValue v)
    {
        var (root, path) = _map(a.Path);
        if (!v.Exists) { Remove(root, path, a.Name, v.MissingKeys); return; }
        using var key = root.CreateSubKey(path, writable: true) ?? throw new UnauthorizedAccessException();
        var d = v.Data ?? "";
        switch (v.Type)
        {
            case "dword": key.SetValue(a.Name, unchecked((int)uint.Parse(d, CultureInfo.InvariantCulture)), RegistryValueKind.DWord); break;
            case "qword": key.SetValue(a.Name, unchecked((long)ulong.Parse(d, CultureInfo.InvariantCulture)), RegistryValueKind.QWord); break;
            case "string": key.SetValue(a.Name, d, RegistryValueKind.String); break;
            case "expandstring": key.SetValue(a.Name, d, RegistryValueKind.ExpandString); break;
            case "binary": key.SetValue(a.Name, Convert.FromHexString(d), RegistryValueKind.Binary); break;
            case "none": key.SetValue(a.Name, Convert.FromHexString(d), RegistryValueKind.None); break;
            case "multistring":
                var text = System.Text.Encoding.Unicode.GetString(Convert.FromHexString(d));
                // The stored form ends every string with NUL and the list with one more.
                key.SetValue(a.Name, text.Length <= 1 ? [] : text[..^2].Split('\0'), RegistryValueKind.MultiString);
                break;
            default: throw new InvalidOperationException($"Unsupported registry type {v.Type}");
        }
    }

    private static void Remove(RegistryKey root, string path, string name, int createdLevels)
    {
        using (var key = root.OpenSubKey(path, writable: true)) key?.DeleteValue(name, throwOnMissingValue: false);
        // Also remove keys that did not exist before, but only while they are empty.
        for (; createdLevels > 0 && path.Length > 0; createdLevels--)
        {
            using (var key = root.OpenSubKey(path))
            {
                if (key is not null)
                {
                    if (key.ValueCount > 0 || key.SubKeyCount > 0) return;
                    root.DeleteSubKey(path, throwOnMissingSubKey: false);
                }
            }
            var cut = path.LastIndexOf('\\');
            if (cut < 0) return;
            path = path[..cut];
        }
    }
}
