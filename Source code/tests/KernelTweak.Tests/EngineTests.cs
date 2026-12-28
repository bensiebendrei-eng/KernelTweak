using System.Text;
using KernelTweak.Core;

namespace KernelTweak.Tests;

public class EngineTests
{
    [Fact]
    public void Everything_can_be_turned_on_and_reverted_exactly()
    {
        using var kit = new Kit();
        kit.Unlock();
        var all = kit.Fitting(_ => true);
        Assert.True(all.Length > 55, $"{all.Length} tweaks fit");
        var result = kit.Apply(all);
        Assert.All(result.Outcomes, o => Assert.True(o.Ok, $"{o.Id}: {o.Message}"));
        Assert.All(all, id => Assert.Equal("on", kit.Status(id)));
        Assert.Equal("restart", result.Restart);

        var back = kit.S.Engine.RevertAll(kit.Progress);
        Assert.All(back.Outcomes, o => Assert.True(o.Ok, o.Message));
        kit.AssertUntouched();
        Assert.Empty(kit.S.Ledger.Value.Applied);
    }

    [Fact]
    public void One_tweak_can_be_undone_alone()
    {
        using var kit = new Kit();
        kit.Apply(["desktop.menu-delay", "games.mouse-acceleration"]);
        kit.Apply([], ["games.mouse-acceleration"]);
        Assert.Equal("on", kit.Status("desktop.menu-delay"));
        Assert.Equal("off", kit.Status("games.mouse-acceleration"));
        kit.Apply([], ["desktop.menu-delay"]);
        kit.AssertUntouched();
    }

    [Fact]
    public void Undo_returns_to_a_custom_original_and_not_to_the_default()
    {
        using var kit = new Kit();
        var address = new SettingAddress(SettingKind.Registry, @"HKCU\Control Panel\Desktop", "MenuShowDelay");
        kit.Pc.Values[address.Key] = SettingValue.Of("string", "250");
        kit.Apply(["desktop.menu-delay"]);
        kit.Apply([], ["desktop.menu-delay"]);
        Assert.Equal("250", kit.Pc.Values[address.Key].Data);
    }

    [Fact]
    public void Part_of_a_shared_text_value_is_changed_without_losing_the_rest()
    {
        using var kit = new Kit();
        var address = new SettingAddress(SettingKind.Registry, @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings");
        kit.Pc.Values[address.Key] = SettingValue.Of("string", "VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;");
        kit.Apply(["games.windowed"]);
        Assert.Equal("VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;", kit.Pc.Values[address.Key].Data);
        kit.Apply([], ["games.windowed"]);
        Assert.Equal("VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;", kit.Pc.Values[address.Key].Data);
    }

    public static TheoryData<string> Failures => ["bcd", "restore point", "protection off", "services", "disk"];

    [Theory, MemberData(nameof(Failures))]
    public void When_the_backup_fails_nothing_changes(string failure)
    {
        using var kit = new Kit();
        var plan = kit.Plan(["desktop.menu-delay", "memory.sysmain"]);
        switch (failure)
        {
            case "bcd": kit.Pc.FailBcdExport = true; break;
            case "restore point": kit.Pc.FailRestorePoint = true; break;
            case "protection off": kit.Pc.Protection = "off"; break;
            case "services": kit.Pc.NoServices = true; break;
            case "disk": Directory.Delete(kit.S.Paths.Backups, true); File.WriteAllText(kit.S.Paths.Backups, "a file is in the way"); break;
        }
        Assert.ThrowsAny<Exception>(() => kit.S.Engine.Apply(plan, new("create", [], false, false), kit.Progress));
        kit.AssertUntouched();
        Assert.Empty(kit.S.Ledger.Value.Applied);
        Assert.Empty(kit.S.Backups.List());
        Assert.DoesNotContain(kit.Progress.Steps, s => s.StartsWith("Turning on"));
    }

    [Fact]
    public void Without_a_restore_point_the_user_has_to_say_so()
    {
        using var kit = new Kit(change: p => p.Protection = "off");
        var result = kit.Apply(["desktop.menu-delay"], restorePoint: "skip");
        Assert.Equal("skipped", kit.S.Backups.Load(result.BackupId).RestorePoint.Status);
    }

    [Fact]
    public void A_failed_tweak_is_rolled_back_and_the_others_continue()
    {
        using var kit = new Kit();
        var second = new SettingAddress(SettingKind.Registry, @"HKCU\Control Panel\Mouse", "MouseThreshold2");
        kit.Pc.RefuseWrites.Add(second.Key);
        var result = kit.Apply(["games.mouse-acceleration", "desktop.menu-delay"]);
        Assert.False(result.Outcomes.Single(o => o.Id == "games.mouse-acceleration").Ok);
        Assert.True(result.Outcomes.Single(o => o.Id == "desktop.menu-delay").Ok);
        Assert.Equal("off", kit.Status("games.mouse-acceleration"));
        Assert.DoesNotContain("games.mouse-acceleration", kit.S.Ledger.Value.Applied.Keys);
        Assert.Equal("partial", kit.S.Backups.List()[0].Outcome);
        kit.S.Engine.RevertAll(kit.Progress);
        kit.AssertUntouched();
    }

    [Fact]
    public void A_write_that_Windows_ignores_counts_as_a_failure()
    {
        using var kit = new Kit(change: p => p.IgnoreWrites = true);
        var result = kit.Apply(["desktop.menu-delay"]);
        Assert.False(result.Outcomes.Single().Ok);
        Assert.Contains("did not keep", result.Outcomes.Single().Message);
        Assert.Equal("none", result.Restart);
    }

    [Fact]
    public void A_change_after_the_review_stops_everything()
    {
        using var kit = new Kit();
        var plan = kit.Plan(["desktop.menu-delay"]);
        kit.Pc.Values[plan.Changes[0].Address.Key] = SettingValue.Of("string", "9");
        var ex = Assert.Throws<UserException>(() => kit.S.Engine.Apply(plan, new("create", [], false, false), kit.Progress));
        Assert.Equal("plan-stale", ex.Code);
        Assert.Empty(kit.S.Backups.List());
    }

    [Fact]
    public void Extreme_needs_unlocking_and_one_confirmation_each()
    {
        using var kit = new Kit();
        Assert.Equal("extreme-locked", Assert.Throws<UserException>(() => kit.Plan(["security.vbs"])).Code);
        kit.Unlock();
        var plan = kit.Plan(["security.vbs", "security.memory-integrity"]);
        var ex = Assert.Throws<UserException>(() => kit.S.Engine.Apply(plan, new("create", ["security.vbs"], false, true), kit.Progress));
        Assert.Equal("confirm-extreme", ex.Code);
        kit.AssertUntouched();
        kit.S.Engine.Apply(plan, new("create", plan.Extreme, false, true), kit.Progress);
        Assert.True(File.Exists(kit.S.Recovery.ScriptPath));
    }

    [Theory]
    [InlineData("on", true)]
    [InlineData("unknown", true)]
    [InlineData("off", false)]
    public void Boot_changes_need_the_BitLocker_key(string status, bool needed)
    {
        using var kit = new Kit(change: p => p.BitLockerStatus = status);
        var plan = kit.Plan(["scheduler.dynamic-tick"]);
        var options = new ApplyOptions("create", [], true, false);
        if (needed)
        {
            Assert.Equal("recovery-key", Assert.Throws<UserException>(() => kit.S.Engine.Apply(plan, options, kit.Progress)).Code);
            kit.AssertUntouched();
            kit.S.Engine.Apply(plan, options with { RecoveryKeySaved = true }, kit.Progress);
            Assert.Contains("bitlocker suspended", kit.Pc.Log);
        }
        else
        {
            kit.S.Engine.Apply(plan, options, kit.Progress);
            Assert.DoesNotContain("bitlocker suspended", kit.Pc.Log);
        }
    }

    [Fact]
    public void Blocked_tweaks_cannot_be_planned()
    {
        using var kit = new Kit(change: p => p.Info = p.Info with { Laptop = true });
        Assert.Equal("blocked", Assert.Throws<UserException>(() => kit.Plan(["power.core-parking"])).Code);
        Assert.Throws<UserException>(() => kit.Plan(["cmd.exe /c calc"]));
    }

    [Fact]
    public void A_backup_restores_the_state_of_its_moment()
    {
        using var kit = new Kit();
        kit.Apply(["desktop.menu-delay"]);
        var second = kit.Apply(["games.mouse-acceleration"], ["desktop.menu-delay"]);
        var preview = kit.S.Engine.PreviewRestore(second.BackupId);
        Assert.Equal(4, preview.Changes.Count);
        kit.S.Engine.Restore(second.BackupId, kit.Progress);
        Assert.Equal("on", kit.Status("desktop.menu-delay"));
        Assert.Equal("off", kit.Status("games.mouse-acceleration"));
        // The tweak that came back still knows the real original.
        kit.S.Engine.RevertAll(kit.Progress);
        kit.AssertUntouched();
    }

    [Fact]
    public void The_first_backup_returns_everything()
    {
        using var kit = new Kit();
        var first = kit.Apply(["desktop.menu-delay", "memory.sysmain", "scheduler.dynamic-tick"]);
        kit.Apply(kit.Fitting(t => t.Risk == Risk.Safe));
        kit.S.Engine.Restore(first.BackupId, kit.Progress);
        kit.AssertUntouched();
        Assert.Equal("nothing", Assert.Throws<UserException>(() => kit.S.Engine.Restore(first.BackupId, kit.Progress)).Code);
    }

    [Fact]
    public void A_restore_leaves_settings_alone_that_the_app_never_touched()
    {
        using var kit = new Kit();
        var backup = kit.Apply(["desktop.menu-delay"]).BackupId;
        var other = kit.S.Planner.Settings(kit.S.Catalog.Get("desktop.file-extensions"))[0].Address;
        kit.Pc.Values[other.Key] = SettingValue.Of("dword", "0"); // The user did this in Explorer.
        kit.S.Engine.Restore(backup, kit.Progress);
        Assert.Equal("0", kit.Pc.Values[other.Key].Data);
    }

    [Theory]
    [InlineData("settings.reg")]
    [InlineData("bcd.bak")]
    [InlineData("manifest.json")]
    public void A_damaged_backup_is_refused(string file)
    {
        using var kit = new Kit();
        var id = kit.Apply(["desktop.menu-delay"]).BackupId;
        File.WriteAllText(Path.Combine(kit.S.Paths.Backups, id, file), "broken");
        Assert.Equal("backup-damaged", Assert.Throws<UserException>(() => kit.S.Engine.PreviewRestore(id)).Code);
        Assert.Equal(file != "manifest.json", kit.S.Backups.List().Single().Readable);
        kit.S.Engine.RevertAll(kit.Progress); // The originals live in a second place.
        kit.AssertUntouched();
    }

    [Fact]
    public void Ten_backups_and_the_first_are_kept()
    {
        using var kit = new Kit();
        var first = kit.Apply(["desktop.menu-delay"]).BackupId;
        for (var i = 0; i < 14; i++) kit.Apply(i % 2 == 0 ? [] : ["desktop.menu-delay"], i % 2 == 0 ? ["desktop.menu-delay"] : []);
        var list = kit.S.Backups.List();
        Assert.Equal(11, list.Count);
        Assert.True(list.Single(b => b.Id == first).First);
        Assert.Equal(list.OrderByDescending(b => b.CreatedAt).Select(b => b.Id), list.Select(b => b.Id));
    }

    [Theory]
    [InlineData(@"..\..\Windows")]
    [InlineData("20260101-000000\\..")]
    [InlineData("C:\\")]
    [InlineData("")]
    public void Backup_ids_cannot_leave_the_folder(string id)
    {
        using var kit = new Kit();
        Assert.Throws<UserException>(() => kit.S.Backups.Delete(id));
        Assert.Throws<UserException>(() => kit.S.Engine.PreviewRestore(id));
    }

    [Fact]
    public void A_copy_on_another_drive_is_complete()
    {
        using var kit = new Kit();
        var id = kit.Apply(["desktop.menu-delay"]).BackupId;
        var target = kit.S.Backups.CopyTo(id, Directory.CreateDirectory(Path.Combine(kit.Folder, "Ünï côpy")).FullName);
        foreach (var name in new[] { "manifest.json", "settings.reg", "bcd.bak", "services.json", "tasks.json", "power-plan.pow", "apps.json", "READ ME.txt" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(kit.S.Backups.Folder(id), name)), File.ReadAllBytes(Path.Combine(target, name)));
        Assert.Throws<UserException>(() => kit.S.Backups.CopyTo(id, Path.GetDirectoryName(target)!));
    }

    [Fact]
    public void Changes_by_other_programs_are_noticed()
    {
        using var kit = new Kit();
        kit.Apply(["desktop.menu-delay"]);
        var a = kit.S.Planner.Settings(kit.S.Catalog.Get("desktop.menu-delay"))[0].Address;
        kit.Pc.Values[a.Key] = SettingValue.Of("string", "0");
        Assert.Equal("changed", kit.Status("desktop.menu-delay"));
        Assert.True(kit.Plan([], ["desktop.menu-delay"]).Changes[0].ChangedElsewhere);
        kit.Pc.Values[a.Key] = SettingValue.Of("string", "400");
        kit.S.Engine.Tidy();
        Assert.Equal("off", kit.Status("desktop.menu-delay"));
        Assert.Empty(kit.S.Ledger.Value.Applied);
    }

    [Fact]
    public void Applying_twice_keeps_the_first_original()
    {
        using var kit = new Kit();
        kit.Apply(["games.mouse-acceleration"]);
        var a = new SettingAddress(SettingKind.Registry, @"HKCU\Control Panel\Mouse", "MouseSpeed");
        kit.Pc.Values[a.Key] = SettingValue.Of("string", "2");
        kit.Apply(["games.mouse-acceleration"]);
        kit.S.Engine.RevertAll(kit.Progress);
        kit.AssertUntouched();
    }

    [Fact]
    public void A_damaged_ledger_is_never_overwritten()
    {
        using var kit = new Kit();
        kit.Apply(["desktop.menu-delay"]);
        File.WriteAllText(kit.S.Paths.LedgerFile, "{ half a fi");
        var again = new JsonState<LedgerData>(kit.S.Paths.LedgerFile, () => new LedgerData());
        Assert.Equal("state-damaged", Assert.Throws<UserException>(() => again.Value).Code);
        Assert.Equal("{ half a fi", File.ReadAllText(kit.S.Paths.LedgerFile));
    }

    [Fact]
    public void The_saved_state_survives_a_restart_of_the_app()
    {
        using var kit = new Kit();
        kit.Apply(["desktop.menu-delay", "memory.sysmain", "desktop.long-paths"]);
        var read = new JsonState<LedgerData>(kit.S.Paths.LedgerFile, () => new LedgerData()).Value;
        Assert.Equal(3, read.Applied.Count);
        Assert.All(read.Applied.Values.SelectMany(e => e.Settings), s => Assert.True(s.Original.SameAs(kit.Original[s.Address.Key])));
    }

    [Fact]
    public void Recovery_files_cover_all_machine_settings()
    {
        using var kit = new Kit();
        kit.Unlock();
        kit.Apply(kit.Fitting(t => t.Id is "memory.sysmain" or "desktop.menu-delay"));
        kit.Apply(kit.Fitting(t => t.Id is "security.vbs" or "scheduler.dynamic-tick" or "devices.gpu-msi" or "memory.service-hosts"));
        var script = File.ReadAllText(kit.S.Recovery.ScriptPath);
        var system = File.ReadAllText(Path.Combine(kit.S.Paths.Recovery, "system.reg"), Encoding.Unicode);
        Assert.StartsWith("Windows Registry Editor Version 5.00", system);
        Assert.Contains(@"[HKEY_LOCAL_MACHINE\KT_SYSTEM\ControlSet001\Services\SysMain]", system); // Applied earlier, still covered.
        Assert.Contains("\"Start\"=dword:00000002", system);
        Assert.Contains(@"[HKEY_LOCAL_MACHINE\KT_SYSTEM\ControlSet001\Control\DeviceGuard]", system);
        Assert.Contains("MessageSignaledInterruptProperties", system);
        Assert.DoesNotContain("CurrentControlSet", system);
        Assert.DoesNotContain("MenuShowDelay", system);
        Assert.Contains($"bcdedit /deletevalue {kit.Pc.LoaderId} disabledynamictick", script);
        Assert.DoesNotContain("{current}", script);
        Assert.All(script, c => Assert.True(c < 128));
    }
}
