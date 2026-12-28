using System.Management;
using KernelTweak.Core;
using Microsoft.Win32;

namespace KernelTweak.Windows;

public sealed class BackupSource(PowerStore power, UserContext user) : IBackupSource
{
    private const string RestoreKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
    private const string Frequency = "SystemRestorePointCreationFrequency";
    private const string Scope = @"\\.\root\default";

    public string SystemProtection
    {
        get
        {
            using (var policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore"))
                if (policy?.GetValue("DisableSR") is 1 || policy?.GetValue("DisableConfig") is 1) return "blocked";
            using var clients = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients");
            var volumes = clients?.GetValue("{09F7EDC5-294E-4180-AF6A-FB0E6A0E9513}") as string[] ?? [];
            // Entries look like \\?\Volume{...}\:(C%3A). The drive letter is language neutral.
            var drive = Path.GetPathRoot(Environment.SystemDirectory)![..1];
            return volumes.Any(v => v.Contains($"({drive}%3A)", StringComparison.OrdinalIgnoreCase) || v.Contains($"({drive}:)", StringComparison.OrdinalIgnoreCase)) ? "on" : "off";
        }
    }

    public bool ManagementAnswers => Wmi.Answers;

    public void EnableSystemProtection()
    {
        if (SystemProtection == "blocked") throw new UserException("Your administrator has blocked System Protection.", "blocked");
        Wmi.Require();
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        var r = Wmi.Call(60, () => Wmi.Invoke(Scope, "SystemRestore", "Enable", ("Drive", drive)));
        if (r != 0 || SystemProtection != "on") throw new UserException($"Windows could not turn on System Protection (code {r}). You can turn it on in Control Panel under System Protection.", "protection-off");
    }

    public void PrepareRestorePoint() => Wmi.Require();

    public long CreateRestorePoint(string description)
    {
        // Windows quietly skips a restore point when the last one is less than 24 hours old.
        // The documented switch for that is set for this one call and then put back.
        using var key = Registry.LocalMachine.OpenSubKey(RestoreKey, writable: true) ?? throw new UserException("Windows restore points are not available on this PC.");
        var old = key.GetValue(Frequency);
        try
        {
            key.SetValue(Frequency, 0, RegistryValueKind.DWord);
            var before = Newest();
            var r = Wmi.Call(300, () => Wmi.Invoke(Scope, "SystemRestore", "CreateRestorePoint",
                ("Description", description), ("RestorePointType", 12u /* settings change */), ("EventType", 100u /* begin change */)));
            if (r == 1058) throw new UserException("System Protection is off, so Windows cannot make a restore point.", "protection-off");
            if (r != 0) throw new UserException($"Windows could not create a restore point (code {r}).", "restore-point");
            for (var i = 0; i < 20; i++)
            {
                var now = Newest();
                if (now > before) return now;
                Thread.Sleep(500);
            }
            throw new UserException("Windows reported success but no new restore point appeared.", "restore-point");
        }
        finally
        {
            if (old is int i) key.SetValue(Frequency, i, RegistryValueKind.DWord); else key.DeleteValue(Frequency, throwOnMissingValue: false);
        }
    }

    private static long Newest() => Wmi.Call(60, () =>
    {
        using var search = new ManagementObjectSearcher(new ManagementScope(Scope), new ObjectQuery("SELECT SequenceNumber FROM SystemRestore"));
        long max = 0;
        foreach (var o in search.Get()) max = Math.Max(max, Convert.ToInt64(o["SequenceNumber"]));
        return max;
    });

    public void ExportBcd(string file) => SystemTool.Require("bcdedit.exe", ["/export", file]);
    public void ExportPowerPlan(string file) => SystemTool.Require("powercfg.exe", ["/export", file, power.ActiveScheme.ToString("D")]);
    public IReadOnlyList<ServiceRecord> Services() => ServiceStore.ListAll();
    public IReadOnlyList<TaskRecord> Tasks() => TaskStore.ListAll();

    public IReadOnlyList<AppRecord> Apps()
    {
        var list = StoreApps.All(user.Sid).Select(p => new AppRecord(p.Name, p.Version, "Store", p.FamilyName)).ToList();
        foreach (var (root, path) in new[]
                 {
                     (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                     (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                     (Registry.Users, $@"{user.Sid}\Software\Microsoft\Windows\CurrentVersion\Uninstall")
                 })
        {
            using var key = root.OpenSubKey(path);
            foreach (var name in key?.GetSubKeyNames() ?? [])
            {
                using var app = key!.OpenSubKey(name);
                if (app?.GetValue("DisplayName") is string { Length: > 0 } title && app.GetValue("SystemComponent") is not 1)
                    list.Add(new(title, app.GetValue("DisplayVersion") as string, "Desktop", name));
            }
        }
        return list.DistinctBy(a => (a.Name, a.Version, a.Id)).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
