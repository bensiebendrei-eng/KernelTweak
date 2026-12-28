using System.Runtime.InteropServices;
using KernelTweak.Core;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace KernelTweak.Windows;

public sealed partial class SystemProbe(IBitLocker bitLocker, AppLog log) : ISystemProbe
{
    private readonly Lock _gate = new();
    private SystemInfo? _info;

    public SystemInfo Get(bool refresh = false)
    {
        lock (_gate) return refresh || _info is null ? _info = Read() : _info;
    }

    private SystemInfo Read()
    {
        const string nt = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        const string cpu = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
        const string guard = @"SYSTEM\CurrentControlSet\Control\DeviceGuard";
        var build = Environment.OSVersion.Version.Build;
        // Everything is asked at once and gets the same few seconds, so one part that hangs cannot hold up the start.
        var until = Environment.TickCount64 + 8000;
        var askDevices = Task.Run(PciDevices.List);
        var askManaged = Task.Run(ManagedReason);
        var askLaptop = Task.Run(IsLaptop);
        var askSsd = Task.Run(SystemDriveIsSsd);
        var askBitLocker = Task.Run(() => bitLocker.Status);
        var askIntegrity = Task.Run(MemoryIntegrity);
        var askScheduling = Task.Run(GpuScheduling.Supported);
        var askRecall = Task.Run(RecallPresent);
        T Take<T>(string what, Task<T> answer, T fallback) =>
            Try(what, () => answer.Wait((int)Math.Max(0, until - Environment.TickCount64)) ? answer.Result : throw new TimeoutException("Windows did not answer in time."), fallback);

        var devices = Take("devices", askDevices, []);
        var managed = Take("management state", askManaged, "");
        return new SystemInfo
        {
            Build = build,
            Revision = Dword(nt, "UBR") ?? 0,
            WindowsName = build >= 22000 ? "Windows 11" : "Windows 10",
            DisplayVersion = Text(nt, "DisplayVersion"),
            Edition = Text(nt, "EditionID"),
            CpuName = Text(cpu, "ProcessorNameString").Trim(),
            CpuVendor = Text(cpu, "VendorIdentifier") switch { "GenuineIntel" => "Intel", "AuthenticAMD" => "AMD", var v => v },
            Gpus = devices.Where(d => d.Class == "gpu").Select(d => d.Name).Distinct().ToArray(),
            Devices = devices,
            RamGb = Try("memory", RamGb, 0),
            Laptop = Take("form factor", askLaptop, false),
            SystemDriveSsd = Take("disk type", askSsd, false),
            Managed = managed.Length > 0,
            ManagedReason = managed,
            BitLocker = Take("BitLocker", askBitLocker, "unknown"),
            SecureBoot = Dword(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") == 1,
            MemoryIntegrityRunning = Take("memory integrity", askIntegrity, false),
            VbsLocked = Dword(guard, "Locked") == 1,
            HvciLocked = Dword(guard + @"\Scenarios\HypervisorEnforcedCodeIntegrity", "Locked") == 1,
            HagsSupported = Take("GPU scheduling", askScheduling, false),
            RecallAvailable = build >= 26100 && RuntimeInformation.OSArchitecture is Architecture.Arm64 or Architecture.X64 && Take("Recall", askRecall, false),
            BootTime = DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64)
        };
    }

    private T Try<T>(string what, Func<T> read, T fallback)
    {
        try { return read(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { log.Error($"Could not read {what}", ex); return fallback; }
    }

    private static string Text(string key, string name)
    {
        using var k = Registry.LocalMachine.OpenSubKey(key);
        return k?.GetValue(name) as string ?? "";
    }

    private static int? Dword(string key, string name)
    {
        using var k = Registry.LocalMachine.OpenSubKey(key);
        return k?.GetValue(name) as int?;
    }

    private static int RamGb()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref m)) throw new System.ComponentModel.Win32Exception();
        return (int)Math.Round(m.TotalPhysical / (1024.0 * 1024 * 1024)); // Rounds up what the firmware keeps for itself.
    }

    private static bool IsLaptop()
    {
        var role = PowerDeterminePlatformRoleEx(2);
        if (role is 2 or 8) return true; // Mobile or slate.
        return GetSystemPowerStatus(out var s) && (s.BatteryFlag & 128) == 0 && s.BatteryFlag != 255;
    }

    /// <summary>Asks the drive itself whether it has to move a head to seek. Needs no special rights.</summary>
    private static bool SystemDriveIsSsd()
    {
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        using var h = CreateFileW($@"\\.\{drive}", 0, 3, 0, 3, 0, 0);
        if (h.IsInvalid) return false;
        var query = new StorageQuery { PropertyId = 7 };
        return DeviceIoControl(h, 0x002D1400, ref query, (uint)Marshal.SizeOf<StorageQuery>(), out var r, (uint)Marshal.SizeOf<SeekPenalty>(), out _, 0) && r.Penalty == 0;
    }

    private static bool MemoryIntegrity()
    {
        var info = new CodeIntegrity { Length = 8 };
        return NtQuerySystemInformation(103, ref info, 8, out _) == 0 && (info.Options & 0x400) != 0;
    }

    private static bool RecallPresent()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\InboxApplications");
        var inbox = k?.GetSubKeyNames().Any(n => n.Contains("CoreAI", StringComparison.OrdinalIgnoreCase)) == true;
        return inbox || Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps", "MicrosoftWindows.Client.CoreAI_cw5n1h2txyewy"));
    }

    private static string ManagedReason()
    {
        if (NetGetJoinInformation(null, out var name, out var status) == 0)
        {
            NetApiBufferFree(name);
            if (status == 3) return "It is joined to a company domain.";
        }
        if (NetGetAadJoinInformation(null, out var aad) == 0 && aad != 0)
        {
            var type = Marshal.ReadInt32(aad);
            NetFreeAadJoinInformation(aad);
            if (type == 1) return "It is joined to a work or school account.";
        }
        if (IsDeviceRegisteredWithManagement(out var registered, 0, 0) == 0 && registered != 0) return "It is managed remotely (MDM).";
        return "";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Load; public ulong TotalPhysical, FreePhysical, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte AcLine, BatteryFlag, BatteryPercent, SystemFlag; public int BatteryTime, BatteryFullTime; }
    [StructLayout(LayoutKind.Sequential)]
    private struct StorageQuery { public uint PropertyId, QueryType; public byte Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct SeekPenalty { public uint Version, Size; public byte Penalty; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CodeIntegrity { public uint Length, Options; }

    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus m);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus s);
    [LibraryImport("powrprof.dll")] private static partial int PowerDeterminePlatformRoleEx(uint version);
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle h, uint code, ref StorageQuery input, uint inputSize, out SeekPenalty output, uint outputSize, out uint returned, nint overlapped);
    [LibraryImport("ntdll.dll")] private static partial int NtQuerySystemInformation(int cls, ref CodeIntegrity info, int length, out int returned);
    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int NetGetJoinInformation(string? server, out nint name, out int status);
    [LibraryImport("netapi32.dll")] private static partial int NetApiBufferFree(nint buffer);
    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int NetGetAadJoinInformation(string? tenant, out nint info);
    [LibraryImport("netapi32.dll")] private static partial void NetFreeAadJoinInformation(nint info);
    [LibraryImport("mdmregistration.dll")] private static partial int IsDeviceRegisteredWithManagement(out int registered, uint length, nint upn);
}

public static unsafe partial class PciDevices
{
    private static readonly (string Class, string Guid)[] Classes =
        [("gpu", "{4d36e968-e325-11ce-bfc1-08002be10318}"), ("nic", "{4d36e972-e325-11ce-bfc1-08002be10318}")];

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid id, uint pid) { public Guid Id = id; public uint Pid = pid; }

    private static readonly PropertyKey Description = new(new("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
    private static readonly PropertyKey FriendlyName = new(new("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly PropertyKey InterruptSupport = new(new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62"), 14);

    /// <summary>Present PCI graphics cards and network adapters, with the interrupt types their hardware reports.</summary>
    public static IReadOnlyList<PciDevice> List()
    {
        var result = new List<PciDevice>();
        foreach (var (cls, guid) in Classes)
        {
            const uint filter = 0x200 | 0x100; // By class, present only.
            if (CM_Get_Device_ID_List_SizeW(out var size, guid, filter) != 0 || size < 2) continue;
            var ids = new char[size];
            fixed (char* p = ids) if (CM_Get_Device_ID_ListW(guid, p, size, filter) != 0) continue;
            foreach (var id in new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(i => i.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)))
            {
                if (CM_Locate_DevNodeW(out var node, id, 0) != 0) continue;
                var name = Text(node, FriendlyName) ?? Text(node, Description) ?? "PCI device";
                result.Add(new(id, name, cls, Number(node, InterruptSupport)));
            }
        }
        return result;
    }

    private static string? Text(uint node, PropertyKey key)
    {
        var buffer = new byte[1024];
        var size = (uint)buffer.Length;
        fixed (byte* p = buffer)
            return CM_Get_DevNode_PropertyW(node, in key, out _, p, ref size, 0) == 0 && size > 2 ? new string((char*)p, 0, (int)size / 2).TrimEnd('\0') : null;
    }

    private static uint Number(uint node, PropertyKey key)
    {
        uint value = 0, size = 4;
        return CM_Get_DevNode_PropertyW(node, in key, out _, (byte*)&value, ref size, 0) == 0 && size == 4 ? value : 0;
    }

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Get_Device_ID_ListW(string filter, char* buffer, uint length, uint flags);
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type, byte* buffer, ref uint size, uint flags);
}

/// <summary>Asks the graphics kernel whether hardware-accelerated GPU scheduling is supported.</summary>
public static unsafe partial class GpuScheduling
{
    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterInfo { public uint Handle; public uint LuidLow; public int LuidHigh; public uint Sources; public int MoveRegions; }
    [StructLayout(LayoutKind.Sequential)]
    private struct EnumAdapters { public uint Count; public AdapterInfo* Adapters; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Query { public uint Handle; public int Type; public void* Data; public uint Size; }

    public static bool Supported()
    {
        var e = new EnumAdapters();
        if (D3DKMTEnumAdapters2(ref e) != 0 || e.Count == 0) return false;
        var adapters = new AdapterInfo[e.Count];
        fixed (AdapterInfo* p = adapters)
        {
            e.Adapters = p;
            if (D3DKMTEnumAdapters2(ref e) != 0) return false;
        }
        var supported = false;
        foreach (var a in adapters.Take((int)e.Count))
        {
            uint caps = 0;
            var q = new Query { Handle = a.Handle, Type = 70 /* WDDM 2.7 caps */, Data = &caps, Size = 4 };
            if (D3DKMTQueryAdapterInfo(ref q) == 0 && (caps & 1) != 0) supported = true;
            var handle = a.Handle;
            D3DKMTCloseAdapter(ref handle);
        }
        return supported;
    }

    [LibraryImport("gdi32.dll")] private static partial int D3DKMTEnumAdapters2(ref EnumAdapters e);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryAdapterInfo(ref Query q);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTCloseAdapter(ref uint handle);
}

/// <summary>
/// BitLocker through manage-bde, using exit codes only because its text is translated. It needs Windows Management
/// and hangs with it. The state is then "unknown", which the app treats as carefully as "on".
/// </summary>
public sealed class BitLocker : IBitLocker
{
    private static string Drive => Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');

    public string Status
    {
        get
        {
            if (!File.Exists(Path.Combine(SystemTool.System32, "manage-bde.exe"))) return "off";
            if (!Wmi.Answers) return "unknown";
            var r = SystemTool.Run("manage-bde.exe", ["-status", Drive, "-protectionaserrorlevel"], 6);
            return r.ExitCode switch { 0 => "on", 1 => "off", _ => "unknown" };
        }
    }

    public void SuspendForOneRestart() =>
        SystemTool.Require("manage-bde.exe", ["-protectors", "-disable", Drive, "-RebootCount", "1"]);
}
