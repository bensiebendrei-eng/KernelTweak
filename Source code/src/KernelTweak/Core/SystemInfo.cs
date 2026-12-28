namespace KernelTweak.Core;

public sealed record PciDevice(string InstanceId, string Name, string Class, uint InterruptSupport)
{
    public bool SupportsMsi => (InterruptSupport & 0b110) != 0;
}

/// <summary>Facts about this PC that decide which tweaks fit. Holds no user name or PC name.</summary>
public sealed record SystemInfo
{
    public string WindowsName { get; init; } = "Windows";
    public string DisplayVersion { get; init; } = "";
    public int Build { get; init; }
    public int Revision { get; init; }
    public string Edition { get; init; } = "";
    public string CpuName { get; init; } = "";
    public string CpuVendor { get; init; } = "";
    public string[] Gpus { get; init; } = [];
    public int RamGb { get; init; }
    public bool Laptop { get; init; }
    public bool SystemDriveSsd { get; init; }
    public bool Managed { get; init; }
    public string ManagedReason { get; init; } = "";
    /// <summary>"on", "off" or "unknown".</summary>
    public string BitLocker { get; init; } = "unknown";
    public bool SecureBoot { get; init; }
    public bool MemoryIntegrityRunning { get; init; }
    public bool VbsLocked { get; init; }
    public bool HvciLocked { get; init; }
    public bool HagsSupported { get; init; }
    public bool RecallAvailable { get; init; }
    public DateTimeOffset BootTime { get; init; }
    public IReadOnlyList<PciDevice> Devices { get; init; } = [];

    public bool Windows11 => Build >= 22000;
}

public interface ISystemProbe
{
    SystemInfo Get(bool refresh = false);
}

public static class Compatibility
{
    /// <summary>Returns why a tweak cannot be used here, or null when it can.</summary>
    public static string? Blocked(Tweak t, SystemInfo s)
    {
        var r = t.Requires;
        if (s.Managed && (t.Risk != Risk.Safe || t.Actions.Any(a => a.Key?.Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase) == true)))
            return "This PC is managed by a company or school. Ask your administrator.";
        if (r.MinBuild is { } min && s.Build < min)
            return min >= 22000 && s.Build < 22000 ? "Needs Windows 11." : $"Needs Windows build {min} or newer.";
        if (r.MaxBuild is { } max && s.Build > max)
            return s.Windows11 && max < 22000 ? "Only for Windows 10." : $"No longer has an effect after Windows build {max}.";
        if (r.DesktopOnly && s.Laptop) return "Not for laptops: it would cost battery life and add heat.";
        if (r.MinRamGb is { } ramMin && s.RamGb < ramMin) return $"Needs at least {ramMin} GB of memory.";
        if (r.MaxRamGb is { } ramMax && s.RamGb > ramMax) return $"Has no effect with more than {ramMax} GB of memory.";
        if (r.Ssd && !s.SystemDriveSsd) return "Only makes sense when Windows is on an SSD.";
        if (r.CpuVendor is { } v && !s.CpuVendor.Contains(v, StringComparison.OrdinalIgnoreCase)) return $"Only for {v} processors.";
        if (r.Editions is { } ed && !ed.Any(e => s.Edition.Contains(e, StringComparison.OrdinalIgnoreCase)))
            return "Windows ignores this setting on your edition.";
        if (r.NotDualCcdX3d && IsDualCcdX3d(s.CpuName))
            return "Your processor relies on core parking to pick the right cores for games.";
        return r.Feature switch
        {
            "hags" when !s.HagsSupported => "Your graphics card or driver does not support this.",
            "vbs-unlocked" when s.VbsLocked => "Locked in firmware (UEFI lock). It cannot be changed from Windows.",
            "hvci-unlocked" when s.HvciLocked || s.VbsLocked => "Locked in firmware (UEFI lock). It cannot be changed from Windows.",
            "recall" when !s.RecallAvailable => "Recall is not on this PC.",
            _ => null
        };
    }

    public static bool IsDualCcdX3d(string cpu) =>
        cpu.Contains("X3D", StringComparison.OrdinalIgnoreCase) &&
        (cpu.Contains("900X3D", StringComparison.OrdinalIgnoreCase) || cpu.Contains("950X3D", StringComparison.OrdinalIgnoreCase) ||
         cpu.Contains("955HX3D", StringComparison.OrdinalIgnoreCase) || cpu.Contains("945HX3D", StringComparison.OrdinalIgnoreCase));
}
