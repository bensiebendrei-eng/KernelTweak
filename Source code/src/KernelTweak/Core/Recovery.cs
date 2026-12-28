using System.Text;

namespace KernelTweak.Core;

public interface IBootInfo
{
    /// <summary>The GUID of the Windows entry that is running now. {current} means something else inside Windows Recovery.</summary>
    string LoaderId { get; }
    /// <summary>The control set in use, from HKLM\SYSTEM\Select.</summary>
    int ControlSet { get; }
}

/// <summary>
/// Writes a script for the Windows Recovery command prompt. It loads the offline registry
/// and puts back every machine-wide setting that KernelTweak has changed or is about to change.
/// </summary>
public sealed class RecoveryWriter(AppPaths paths, IBootInfo boot, AppLog log)
{
    public const string ScriptName = "recover.cmd";
    public string ScriptPath => Path.Combine(paths.Recovery, ScriptName);

    public void Write(IReadOnlyCollection<Baseline> originals)
    {
        Directory.CreateDirectory(paths.Recovery);
        var set = $"ControlSet{boot.ControlSet:000}";
        var registry = originals.Where(o => o.Address.Kind == SettingKind.Registry).ToList();
        registry.AddRange(originals.Where(o => o.Address.Kind == SettingKind.Service && o.Value.Exists).SelectMany(ServiceValues));

        var system = RegFile.Build(registry, _ => true, p => Map(p, @"HKLM\SYSTEM\", @"HKEY_LOCAL_MACHINE\KT_SYSTEM\", set));
        var software = RegFile.Build(registry, _ => true, p => Map(p, @"HKLM\SOFTWARE\", @"HKEY_LOCAL_MACHINE\KT_SOFTWARE\", set));
        var bcd = originals.Where(o => o.Address.Kind == SettingKind.Bcd && o.Value.Available).ToList();

        File.WriteAllText(Path.Combine(paths.Recovery, "system.reg"), system, Encoding.Unicode);
        File.WriteAllText(Path.Combine(paths.Recovery, "software.reg"), software, Encoding.Unicode);
        File.WriteAllText(ScriptPath, Script(bcd), Encoding.ASCII);

        if (new FileInfo(ScriptPath).Length == 0 || File.ReadAllText(Path.Combine(paths.Recovery, "system.reg"), Encoding.Unicode) != system)
            throw new UserException("The recovery script could not be saved, so nothing was changed.", "recovery-failed");
        log.Info($"Recovery script written ({originals.Count} settings).");
    }

    private static string? Map(string path, string from, string to, string controlSet)
    {
        if (!path.StartsWith(from, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = path[from.Length..];
        const string current = @"CurrentControlSet\";
        if (rest.StartsWith(current, StringComparison.OrdinalIgnoreCase)) rest = controlSet + "\\" + rest[current.Length..];
        return to + rest;
    }

    private static IEnumerable<Baseline> ServiceValues(Baseline s)
    {
        var key = $@"HKLM\SYSTEM\CurrentControlSet\Services\{s.Address.Path}";
        var start = s.Value.Data switch { "auto" or "delayed" => "2", "manual" => "3", "disabled" => "4", _ => null };
        if (start is null) yield break;
        yield return new Baseline { Address = new(SettingKind.Registry, key, "Start"), Value = SettingValue.Of("dword", start) };
        if (s.Value.Data is "auto" or "delayed")
            yield return new Baseline { Address = new(SettingKind.Registry, key, "DelayedAutostart"), Value = SettingValue.Of("dword", s.Value.Data == "delayed" ? "1" : "0") };
    }

    private string Script(List<Baseline> bcd)
    {
        // Without boot settings to put back, the boot entry does not matter.
        var id = bcd.Count > 0 ? boot.LoaderId : "";
        if (bcd.Count > 0 && !Guid.TryParse(id, out _)) throw new UserException("The boot entry could not be identified, so no recovery script was made and nothing was changed.", "recovery-failed");
        var b = new StringBuilder();
        void L(string s = "") => b.Append(s).Append("\r\n");
        L("@echo off");
        L("rem Run this from the Windows Recovery command prompt. It undoes KernelTweak's machine-wide settings.");
        L("setlocal");
        L("set \"HERE=%~dp0\"");
        L("set \"WIN=%~d0\"");
        L("rem A copy on a USB stick looks for the Windows drive that KernelTweak was used on.");
        L("if not exist \"%WIN%\\Windows\\System32\\config\\SYSTEM\" for %%D in (C D E F G H I J K L M N O P Q R S T U V W Y Z) do if exist \"%%D:\\Windows\\System32\\config\\SYSTEM\" if exist \"%%D:\\ProgramData\\KernelTweak\\Recovery\\recover.cmd\" set \"WIN=%%D:\"");
        L("set FAILED=0");
        L("if not exist \"%WIN%\\Windows\\System32\\config\\SYSTEM\" (");
        L("  echo Windows was not found. Unlock the drive first if it uses BitLocker, then run this again.");
        L("  exit /b 1");
        L(")");
        L("if /i \"%SystemDrive%\"==\"%WIN%\" (");
        L("  echo Windows is running from this drive. Open KernelTweak and use Backups instead.");
        L("  echo This script only works from Windows Recovery.");
        L("  exit /b 1");
        L(")");
        L("echo Restoring Windows on %WIN%");
        foreach (var (hive, file) in new[] { ("SYSTEM", "system.reg"), ("SOFTWARE", "software.reg") })
        {
            L($"reg load HKLM\\KT_{hive} \"%WIN%\\Windows\\System32\\config\\{hive}\" || set FAILED=1");
            L($"reg import \"%HERE%{file}\" || set FAILED=1");
            L($"reg unload HKLM\\KT_{hive} || set FAILED=1");
        }
        foreach (var e in bcd)
        {
            var name = Windows.BcdStore.Elements.ContainsKey(e.Address.Name) ? e.Address.Name : throw new InvalidOperationException("Unknown boot element");
            L(e.Value.Exists
                ? $"bcdedit /set {id} {name} {Windows.BcdStore.ToArgument(name, e.Value.Data!)} || set FAILED=1"
                : $"bcdedit /deletevalue {id} {name} >nul 2>&1");
        }
        L("echo.");
        L("if \"%FAILED%\"==\"1\" (");
        L("  echo Some steps failed. Read the messages above. Your files were not touched.");
        L("  exit /b 1");
        L(")");
        L("echo Done. Close this window and choose Continue to start Windows.");
        L("exit /b 0");
        return b.ToString();
    }
}
