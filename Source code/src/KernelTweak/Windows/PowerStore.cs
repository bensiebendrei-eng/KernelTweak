using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using KernelTweak.Core;

namespace KernelTweak.Windows;

public sealed partial class PowerStore : ISettingStore, IPowerSchemes
{
    public SettingKind Kind => SettingKind.Power;

    public Guid ActiveScheme
    {
        get
        {
            Check(PowerGetActiveScheme(0, out var p));
            try { return Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); }
        }
    }

    private static (Guid Scheme, Guid Sub, Guid Setting) Parse(SettingAddress a)
    {
        var p = a.Path.Split('\\');
        return (Guid.Parse(p[0]), Guid.Parse(p[1]), Guid.Parse(p[2]));
    }

    public SettingValue Read(SettingAddress a)
    {
        var (scheme, sub, setting) = Parse(a);
        uint value;
        var r = a.Name == "ac" ? PowerReadACValueIndex(0, in scheme, in sub, in setting, out value) : PowerReadDCValueIndex(0, in scheme, in sub, in setting, out value);
        if (r is 2 or 1168) return SettingValue.Unavailable; // The setting or plan is not on this PC.
        Check(r);
        return SettingValue.Of("dword", value.ToString(CultureInfo.InvariantCulture));
    }

    public void Write(SettingAddress a, SettingValue v)
    {
        var (scheme, sub, setting) = Parse(a);
        var value = uint.Parse(v.Data!, CultureInfo.InvariantCulture);
        Check(a.Name == "ac" ? PowerWriteACValueIndex(0, in scheme, in sub, in setting, value) : PowerWriteDCValueIndex(0, in scheme, in sub, in setting, value));
        if (ActiveScheme == scheme) Check(PowerSetActiveScheme(0, in scheme)); // Makes Windows pick up the new value now.
    }

    private static void Check(uint r)
    {
        if (r == 5) throw new UnauthorizedAccessException();
        if (r != 0) throw new Win32Exception((int)r);
    }

    [LibraryImport("powrprof.dll")] private static partial uint PowerGetActiveScheme(nint root, out nint scheme);
    [LibraryImport("powrprof.dll")] private static partial uint PowerSetActiveScheme(nint root, in Guid scheme);
    [LibraryImport("powrprof.dll")] private static partial uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, out uint value);
    [LibraryImport("powrprof.dll")] private static partial uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, out uint value);
    [LibraryImport("powrprof.dll")] private static partial uint PowerWriteACValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, uint value);
    [LibraryImport("powrprof.dll")] private static partial uint PowerWriteDCValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, uint value);
    [LibraryImport("kernel32.dll")] private static partial nint LocalFree(nint memory);
}

/// <summary>The memory manager switches behind Enable-MMAgent and Disable-MMAgent.</summary>
public sealed class MemoryAgentStore : ISettingStore
{
    private const string Scope = @"\\.\root\Microsoft\Windows\PS_MMAgent";
    private const string Class = "PS_MMAgent";
    private volatile bool _broken;
    public SettingKind Kind => SettingKind.MemoryAgent;

    public SettingValue Read(SettingAddress a)
    {
        // Where WMI hangs, wait once and not again every time the page loads.
        if (_broken || !Wmi.Answers) throw new TimeoutException("Windows Management did not answer in time.");
        try
        {
            return Wmi.Call(8, () =>
            {
                var result = Wmi.InvokeRaw(Scope, Class, "Get");
                var output = result?["CmdletOutput"];
                var state = output as System.Management.ManagementBaseObject ?? (output as System.Management.ManagementBaseObject[])?.FirstOrDefault();
                return state?[a.Name] is bool on ? SettingValue.Of("bool", on ? "true" : "false") : SettingValue.Unavailable;
            });
        }
        catch (TimeoutException) { _broken = true; throw; }
    }

    public void Write(SettingAddress a, SettingValue v) => Wmi.Call(60, () =>
        Wmi.InvokeRaw(Scope, Class, v.Data == "true" ? "Enable" : "Disable", (a.Name, true)));
}
