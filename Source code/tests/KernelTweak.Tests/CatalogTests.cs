using System.Text.Json;
using KernelTweak.Cleaner;
using KernelTweak.Core;

namespace KernelTweak.Tests;

public class CatalogTests
{
    private static readonly Catalog Catalog = Catalog.LoadEmbedded();

    [Fact]
    public void Every_category_is_used_and_every_text_is_filled_in()
    {
        Assert.All(Catalog.Categories, c => Assert.Contains(Catalog.Tweaks, t => t.Category == c.Id));
        Assert.All(Catalog.Tweaks, t =>
        {
            Assert.Matches("^[a-z]+\\.[a-z0-9-]+$", t.Id);
            foreach (var text in new[] { t.Name, t.Description, t.Benefit, t.Breaks }) { Assert.True(text.Length > 5, t.Id); Assert.DoesNotContain("TODO", text); }
            Assert.DoesNotContain("fps", (t.Benefit + t.Description).ToLowerInvariant());
        });
    }

    [Fact]
    public void No_two_tweaks_share_a_setting()
    {
        // Otherwise undoing one tweak could silently undo another.
        using var kit = new Kit();
        var resolver = new TweakResolver(kit.Pc, kit.Pc);
        var owners = Catalog.Tweaks.SelectMany(t => resolver.Resolve(t).Select(r => (r.Address.Key, t.Id)));
        Assert.All(owners.GroupBy(o => o.Key), g => Assert.True(g.Count() == 1, $"{g.Key}: {string.Join(", ", g.Select(o => o.Id))}"));
    }

    [Fact]
    public void Presets_keep_their_promises()
    {
        Assert.All(Catalog.InPreset("safe"), t => Assert.Equal(Risk.Safe, t.Risk));
        Assert.All(Catalog.InPreset("gaming"), t => Assert.NotEqual(Risk.Extreme, t.Risk));
        Assert.All(Catalog.Tweaks.Where(t => t.Presets.Length > 0), t => Assert.NotEqual("unproven", t.Evidence));
        Assert.All(Catalog.InPreset("safe"), t => Assert.Contains("gaming", t.Presets));
    }

    [Theory]
    [InlineData("service", "WinDefend", null)]
    [InlineData("service", "wuauserv", null)]
    [InlineData("service", "mpssvc", null)]
    [InlineData("registry", "DisableAntiSpyware", @"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender")]
    [InlineData("registry", "NoAutoUpdate", @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU")]
    [InlineData("registry", "Start", @"HKLM\SYSTEM\CurrentControlSet\Services\WinDefend")]
    [InlineData("registry", "EnableFirewall", @"HKLM\SOFTWARE\Policies\Microsoft\WindowsFirewall\StandardProfile")]
    [InlineData("task", null, @"\Microsoft\Windows\Windows Defender\Windows Defender Scheduled Scan")]
    [InlineData("bcd", "testsigning", null)]
    [InlineData("bcd", "nx", null)]
    public void Protected_parts_of_Windows_are_refused(string type, string? name, string? key)
    {
        var action = JsonSerializer.Serialize(new { type, name, key, kind = "dword", value = type == "service" ? "disabled" : type == "task" ? "disabled" : "1" });
        var json = $$"""
            { "categories": [{ "id": "c", "page": "tweaks", "name": "n", "summary": "s" }],
              "tweaks": [{ "id": "a.b", "category": "c", "name": "n", "risk": "Extreme", "evidence": "documented", "description": "d", "benefit": "b", "breaks": "x", "restart": "none", "actions": [{{action}}] }] }
            """;
        var file = JsonSerializer.Deserialize<CatalogFile>(json, Catalog.Json)!;
        Assert.Throws<InvalidOperationException>(() => new Catalog([file]));
    }

    [Theory]
    [InlineData("Microsoft.WindowsStore")]
    [InlineData("Microsoft.DesktopAppInstaller")]
    [InlineData("Microsoft.SecHealthUI")]
    [InlineData("Microsoft.VCLibs.140.00.UWPDesktop")]
    [InlineData("Microsoft.NET.Native.Runtime.2.2")]
    [InlineData("Microsoft.UI.Xaml.2.8")]
    [InlineData("Microsoft.WindowsAppRuntime.1.6")]
    [InlineData("Microsoft.MicrosoftEdge.Stable")]
    public void Essential_apps_are_protected(string name)
    {
        Assert.True(Debloat.IsProtected(name));
        var rules = Catalog.ReadEmbedded<AppRules>(typeof(Catalog).Assembly, "data/apps.json");
        Assert.DoesNotContain(rules.Apps, r => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(r.Match, name));
    }

    [Fact]
    public void App_list_uses_only_known_groups_and_never_a_protected_name()
    {
        var rules = Catalog.ReadEmbedded<AppRules>(typeof(Catalog).Assembly, "data/apps.json");
        Assert.Equal(rules.Apps.Length, rules.Apps.Select(a => a.Match).Distinct().Count());
        Assert.All(rules.Apps, a => { Assert.Contains(a.Group, new[] { "safe", "optional", "risky" }); Assert.False(Debloat.IsProtected(a.Match), a.Match); });
    }

    [Fact]
    public void Spec_list_of_kernel_settings_is_covered()
    {
        foreach (var id in new[]
                 {
                     "scheduler.foreground-priority", "scheduler.responsiveness", "scheduler.timer-resolution", "scheduler.dynamic-tick", "power.core-parking", "power.boost-mode", "power.throttling",
                     "devices.gpu-msi", "devices.nic-msi", "devices.gpu-affinity", "devices.nic-affinity", "memory.compression", "memory.paging-executive", "games.hags",
                     "security.memory-integrity", "security.vbs", "security.cpu-mitigations"
                 }) Assert.NotNull(Catalog.Find(id));
        Assert.All(Catalog.Tweaks.Where(t => t.Id is "security.memory-integrity" or "security.vbs" or "security.cpu-mitigations"), t => Assert.Equal(Risk.Extreme, t.Risk));
    }

    [Fact]
    public void Blocking_rules_match_the_PC()
    {
        using var kit = new Kit();
        string? Why(string id, Func<SystemInfo, SystemInfo> f) => Compatibility.Blocked(kit.S.Catalog.Get(id), f(kit.Pc.Info));
        Assert.Null(Why("power.core-parking", i => i));
        Assert.Contains("laptop", Why("power.core-parking", i => i with { Laptop = true }));
        Assert.NotNull(Why("power.core-parking", i => i with { CpuName = "AMD Ryzen 9 7950X3D 16-Core Processor" }));
        Assert.Null(Why("power.core-parking", i => i with { CpuName = "AMD Ryzen 7 7800X3D 8-Core Processor" }));
        Assert.Contains("firmware", Why("security.vbs", i => i with { VbsLocked = true }));
        Assert.Contains("managed", Why("security.vbs", i => i with { Managed = true }));
        Assert.Null(Why("desktop.file-extensions", i => i with { Managed = true }));
        Assert.NotNull(Why("games.hags", i => i with { HagsSupported = false }));
        Assert.Contains("Windows 11", Why("desktop.classic-menu", i => i with { Build = 19045 }));
    }
}
