using System.Runtime.InteropServices;
using System.Text.Json;
using KernelTweak.Core;
using Microsoft.Win32;

namespace KernelTweak.Windows;

public sealed partial class InboxApps(UserContext user, IDesktopShell shell, AppLog log) : IInboxApps
{
    // ---- Edge ----

    private const string EdgeClient = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}";
    private const string EdgePolicy = "{1bca278a-5d11-4acf-ad2f-f9ab6d7f93a6}";

    public EdgeStatus Edge()
    {
        using var client = Registry.LocalMachine.OpenSubKey(EdgeClient);
        var installed = client?.GetValue("pv") is string;
        var others = OtherBrowser();
        if (!installed) return new(false, false, "Microsoft Edge is not installed.", others);
        try
        {
            var file = Path.Combine(SystemTool.System32, "IntegratedServicesRegionPolicySet.json");
            if (!File.Exists(file)) return new(true, false, "This Windows version does not offer a way to uninstall Edge.", others);
            using var region = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Control Panel\DeviceRegion");
            var code = region?.GetValue("DeviceRegion") is int geo ? GeoCode(geo) : null;
            return EdgeRemovalAllowed(File.ReadAllBytes(file), code)
                ? new(true, true, "Windows supports uninstalling Edge in your region.", others)
                : new(true, false, "Microsoft only supports uninstalling Edge on PCs set up in the European Economic Area. Forcing it elsewhere breaks updates and parts of Windows, so KernelTweak does not do it.", others);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Error("Edge region check failed", ex);
            return new(true, false, "KernelTweak could not confirm that Windows supports uninstalling Edge here.", others);
        }
    }

    /// <summary>Reads Windows' own region rules. Anything unexpected counts as "not allowed".</summary>
    internal static bool EdgeRemovalAllowed(byte[] policyFile, string? region)
    {
        using var doc = JsonDocument.Parse(policyFile);
        foreach (var p in doc.RootElement.GetProperty("policies").EnumerateArray())
        {
            if (!p.TryGetProperty("guid", out var id) || !EdgePolicy.Equals(id.GetString(), StringComparison.OrdinalIgnoreCase)) continue;
            var state = p.TryGetProperty("defaultState", out var d) && d.GetString() == "enabled";
            if (region is null || !p.TryGetProperty("conditions", out var c) || !c.TryGetProperty("region", out var r)) return state;
            bool Listed(string name) => r.TryGetProperty(name, out var list) && list.EnumerateArray().Any(x => region.Equals(x.GetString(), StringComparison.OrdinalIgnoreCase));
            return Listed("enabled") || (state && !Listed("disabled"));
        }
        return false;
    }

    private static unsafe string? GeoCode(int geo)
    {
        var buffer = stackalloc char[16];
        return GetGeoInfoW(geo, 4 /* ISO 3166 two letters */, buffer, 16, 0) > 1 ? new string(buffer) : null;
    }

    private bool OtherBrowser()
    {
        foreach (var (root, path) in new[] { (Registry.LocalMachine, @"SOFTWARE\Clients\StartMenuInternet"), (Registry.Users, $@"{user.Sid}\Software\Clients\StartMenuInternet") })
        {
            using var key = root.OpenSubKey(path);
            if (key?.GetSubKeyNames().Any(n => !n.Contains("Edge", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("IEXPLORE", StringComparison.OrdinalIgnoreCase)) == true) return true;
        }
        return false;
    }

    // ---- OneDrive ----

    private string UninstallKey => $@"{user.Sid}\Software\Microsoft\Windows\CurrentVersion\Uninstall\OneDriveSetup.exe";

    private (string Exe, string Arguments)? OneDriveUninstaller()
    {
        foreach (var (root, path) in new[] { (Registry.Users, UninstallKey), (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OneDriveSetup.exe") })
        {
            using var key = root.OpenSubKey(path);
            if (key?.GetValue("UninstallString") is string s && ParseUninstaller(s) is { } found && File.Exists(found.Exe)) return found;
        }
        return null;
    }

    /// <summary>Accepts only a path to OneDriveSetup.exe, and rebuilds the arguments instead of passing them on.</summary>
    internal static (string Exe, string Arguments)? ParseUninstaller(string command)
    {
        const string name = "OneDriveSetup.exe";
        var text = command.Trim();
        var end = text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
        if (end < 0) return null;
        var exe = text[..(end + name.Length)].TrimStart('"');
        if (!Path.IsPathFullyQualified(exe) || !Path.GetFileName(exe).Equals(name, StringComparison.OrdinalIgnoreCase)) return null;
        return (exe, text[(end + name.Length)..].Contains("/allusers", StringComparison.OrdinalIgnoreCase) ? "/uninstall /allusers" : "/uninstall");
    }

    private static string? InboxSetup()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return new[] { "System32", "SysWOW64" }.Select(d => Path.Combine(windows, d, "OneDriveSetup.exe")).FirstOrDefault(File.Exists);
    }

    public OneDriveStatus OneDrive()
    {
        var installed = OneDriveUninstaller() is not null;
        var folders = new List<string>();
        using (var accounts = Registry.Users.OpenSubKey($@"{user.Sid}\Software\Microsoft\OneDrive\Accounts"))
            foreach (var name in accounts?.GetSubKeyNames() ?? [])
            {
                using var account = accounts!.OpenSubKey(name);
                if (account?.GetValue("UserFolder") is string { Length: > 3 } f && Directory.Exists(f)) folders.Add(Path.GetFullPath(f));
            }
        var redirected = false;
        using (var shellFolders = Registry.Users.OpenSubKey($@"{user.Sid}\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders"))
            foreach (var name in new[] { "Desktop", "Personal", "My Pictures" })
                if (shellFolders?.GetValue(name) is string path && folders.Any(f => (path + "\\").StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) redirected = true;

        var scan = installed ? SyncCheck.Run(folders, TimeSpan.FromSeconds(20)) : new SyncResult(0, [], true);
        return new(installed, scan.NotSynced, scan.Examples, redirected, scan.Complete, InboxSetup() is not null);
    }

    public void UninstallOneDrive(IProgressSink progress)
    {
        var setup = OneDriveUninstaller() ?? throw new UserException("OneDrive is not installed.", "nothing");
        progress.Step("Running Microsoft's OneDrive uninstaller", 55);
        // The per-user installer sits in a folder the user can write to, so it must not run with administrator rights.
        shell.RunAsUser(setup.Exe, setup.Arguments);
        for (var i = 0; i < 120; i++)
        {
            Thread.Sleep(1000);
            progress.Step("Waiting for the uninstaller to finish", 55 + i * 0.35);
            if (OneDriveUninstaller() is null) { log.Info("OneDrive uninstalled."); return; }
        }
        throw new UserException("OneDrive is still installed after two minutes. The uninstaller may be waiting for you.", "timeout");
    }

    public void ReinstallOneDrive()
    {
        if (InboxSetup() is { } setup) shell.RunAsUser(setup, "");
        else shell.Open("https://www.microsoft.com/microsoft-365/onedrive/download");
    }

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetGeoInfoW(int geo, int type, char* data, int size, ushort language);
}

public sealed record SyncResult(int NotSynced, string[] Examples, bool Complete);

/// <summary>Finds files that Windows does not mark as in sync with the cloud, using the documented Cloud Files states.</summary>
public static partial class SyncCheck
{
    private const uint Placeholder = 1, InSync = 8;

    public static SyncResult Run(IEnumerable<string> folders, TimeSpan limit)
    {
        var stop = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        var examples = new List<string>();
        var count = 0;
        // Ask Windows to show this thread the real cloud markers instead of hiding them.
        var before = RtlSetThreadPlaceholderCompatibilityMode(2);
        try
        {
            foreach (var root in folders)
            {
                var pending = new Stack<string>([root]);
                while (pending.TryPop(out var dir))
                {
                    if (Environment.TickCount64 > stop) return new(count, [.. examples], false);
                    using var find = new FindHandle(FindFirstFileW(@"\\?\" + Path.Combine(dir, "*"), out var data));
                    if (find.IsInvalid) { count++; Add(examples, root, dir); continue; }
                    do
                    {
                        var name = data.Name;
                        if (name is "." or ".." || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        var path = Path.Combine(dir, name);
                        if (((FileAttributes)data.Attributes).HasFlag(FileAttributes.Directory)) { pending.Push(path); continue; }
                        var state = CfGetPlaceholderStateFromAttributeTag(data.Attributes, data.Reserved0);
                        if ((state & (Placeholder | InSync)) != (Placeholder | InSync)) { count++; Add(examples, root, path); }
                    } while (FindNextFileW(find, out data));
                }
            }
        }
        finally { if (before is >= 0) RtlSetThreadPlaceholderCompatibilityMode(before); }
        return new(count, [.. examples], true);
    }

    private static void Add(List<string> examples, string root, string path)
    {
        if (examples.Count < 5) examples.Add(Path.GetRelativePath(root, path));
    }

    private sealed class FindHandle(nint h) : SafeHandle(h, true)
    {
        public override bool IsInvalid => handle is 0 or -1;
        protected override bool ReleaseHandle() => FindClose(handle);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct FindData
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint SizeHigh, SizeLow, Reserved0, Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
    }

#pragma warning disable SYSLIB1054 // FindData needs the classic marshaller.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint FindFirstFileW(string name, out FindData data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool FindNextFileW(FindHandle h, out FindData data);
#pragma warning restore SYSLIB1054
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool FindClose(nint h);
    [LibraryImport("ntdll.dll")] private static partial sbyte RtlSetThreadPlaceholderCompatibilityMode(sbyte mode);
    [LibraryImport("cldapi.dll")] private static partial uint CfGetPlaceholderStateFromAttributeTag(uint attributes, uint reparseTag);
}
