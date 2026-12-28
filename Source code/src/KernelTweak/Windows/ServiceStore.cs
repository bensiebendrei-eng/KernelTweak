using System.ComponentModel;
using System.Runtime.InteropServices;
using KernelTweak.Core;
using Microsoft.Win32;

namespace KernelTweak.Windows;

public interface IServiceControl
{
    /// <summary>Stops a service now. Returns "stopped", "not running", "not installed" or a reason it could not.</summary>
    string TryStop(string name);
}

public sealed partial class ServiceStore : ISettingStore, IServiceControl
{
    private const string Root = @"SYSTEM\CurrentControlSet\Services";
    public SettingKind Kind => SettingKind.Service;

    public SettingValue Read(SettingAddress a)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"{Root}\{a.Path}");
        if (key?.GetValue("Start") is not int start) return SettingValue.Unavailable;
        return SettingValue.Of("start", Describe(start, key.GetValue("DelayedAutostart") is 1));
    }

    private static string Describe(int start, bool delayed) => start switch
    {
        0 => "boot", 1 => "system", 2 => delayed ? "delayed" : "auto", 3 => "manual", 4 => "disabled", _ => "unknown"
    };

    public void Write(SettingAddress a, SettingValue v)
    {
        uint start = v.Data switch
        {
            "auto" or "delayed" => 2, "manual" => 3, "disabled" => 4,
            _ => throw new InvalidOperationException("Unsupported startup type")
        };
        using var service = Open(a.Path, 0x0002 /* change config */ | 0x0010 /* start */ | 0x0020 /* stop */ | 0x0004 /* query status */);
        if (!ChangeServiceConfigW(service, NoChange, start, NoChange, null, null, 0, null, null, null, null)) throw Error();
        if (start == 2)
        {
            var delayed = v.Data == "delayed" ? 1 : 0;
            if (!ChangeServiceConfig2W(service, 3 /* delayed auto start */, ref delayed)) throw Error();
            StartServiceW(service, 0, 0); // Best effort: it starts with Windows anyway.
        }
        if (start == 4) ControlService(service, 1 /* stop */, out _); // Best effort: disabled services stay off after a restart.
    }

    public string TryStop(string name)
    {
        try
        {
            using var service = Open(name, 0x0020 | 0x0004);
            if (!QueryServiceStatus(service, out var status)) return new Win32Exception().Message;
            if (status.State == 1) return "not running";
            if (!ControlService(service, 1, out status)) return Marshal.GetLastPInvokeError() == 1062 ? "not running" : new Win32Exception().Message;
            for (var i = 0; i < 40 && status.State != 1; i++)
            {
                Thread.Sleep(250);
                if (!QueryServiceStatus(service, out status)) break;
            }
            return status.State == 1 ? "stopped" : "still stopping";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1060) { return "not installed"; }
        catch (Win32Exception ex) { return ex.Message; }
        catch (UnauthorizedAccessException ex) { return ex.Message; }
    }

    public static IReadOnlyList<ServiceRecord> ListAll()
    {
        var list = new List<ServiceRecord>();
        using var root = Registry.LocalMachine.OpenSubKey(Root) ?? throw new InvalidOperationException("Services are not readable");
        foreach (var name in root.GetSubKeyNames())
        {
            using var key = root.OpenSubKey(name);
            // 0x30: programs that run as a service, not drivers.
            if (key?.GetValue("Type") is int type && (type & 0x30) != 0 && key.GetValue("Start") is int start)
                list.Add(new(name, Describe(start, key.GetValue("DelayedAutostart") is 1)));
        }
        return list;
    }

    private const uint NoChange = 0xFFFFFFFF;

    private static ServiceHandle Open(string name, uint access)
    {
        using var manager = OpenSCManagerW(null, null, 0x0001);
        if (manager.IsInvalid) throw Error();
        var service = OpenServiceW(manager, name, access);
        if (service.IsInvalid) { var e = Error(); service.Dispose(); throw e; }
        return service;
    }

    private static Exception Error()
    {
        var e = new Win32Exception();
        return e.NativeErrorCode == 5 ? new UnauthorizedAccessException(e.Message, e) : e;
    }

    internal sealed class ServiceHandle() : SafeHandle(0, true)
    {
        public override bool IsInvalid => handle == 0;
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus { public uint Type, State, Accepted, ExitCode, SpecificCode, CheckPoint, WaitHint; }

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial ServiceHandle OpenSCManagerW(string? machine, string? database, uint access);
    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial ServiceHandle OpenServiceW(ServiceHandle manager, string name, uint access);
    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfigW(ServiceHandle service, uint type, uint start, uint error, string? path, string? group, nint tag, string? dependencies, string? account, string? password, string? display);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig2W(ServiceHandle service, uint level, ref int info);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ControlService(ServiceHandle service, uint control, out ServiceStatus status);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatus(ServiceHandle service, out ServiceStatus status);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool StartServiceW(ServiceHandle service, uint count, nint args);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint handle);
}
