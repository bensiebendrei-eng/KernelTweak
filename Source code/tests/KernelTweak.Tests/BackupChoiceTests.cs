using KernelTweak.Core;
using Xunit;

namespace KernelTweak.Tests;

/// <summary>Changing something without a full backup, or without a restore point.</summary>
public class BackupChoiceTests
{
    private static readonly string[] Some = ["desktop.menu-delay", "memory.sysmain"];
    private static void TurnOff(Kit kit) => kit.S.Settings.Save(kit.S.Settings.Value with { FullBackups = false });

    [Fact]
    public void Without_full_backups_nothing_in_Windows_can_stop_a_change()
    {
        using var kit = new Kit(change: p => { p.ManagementAnswers = false; p.FailBcdExport = p.FailRestorePoint = p.NoServices = true; p.Protection = "off"; });
        TurnOff(kit);
        Assert.Equal("not-wanted", kit.S.Backups.RestorePoints);
        var result = kit.Apply(Some);
        Assert.All(result.Outcomes, o => Assert.True(o.Ok, o.Message));
        Assert.All(Some, id => Assert.Equal("on", kit.Status(id)));
        var saved = kit.S.Backups.Load(result.BackupId, checkFiles: true);
        Assert.Equal("not-wanted", saved.RestorePoint.Status);
        Assert.NotEmpty(saved.Settings);
        Assert.DoesNotContain(saved.Files, f => f.Name is "bcd.bak" or "services.json");
        kit.S.Engine.RevertAll(kit.Progress);
        kit.AssertUntouched();
    }

    [Fact]
    public void Even_a_broken_backup_folder_does_not_stop_a_change_or_its_undo()
    {
        using var kit = new Kit();
        TurnOff(kit);
        Directory.Delete(kit.S.Paths.Backups, true);
        File.WriteAllText(kit.S.Paths.Backups, "a file is in the way");
        Assert.All(kit.Apply(Some).Outcomes, o => Assert.True(o.Ok, o.Message));
        Assert.All(kit.Apply([], Some).Outcomes, o => Assert.True(o.Ok, o.Message));
        kit.AssertUntouched();
    }

    [Fact]
    public void A_restore_brings_back_the_values_saved_without_a_full_backup()
    {
        using var kit = new Kit();
        TurnOff(kit);
        var first = kit.Apply(Some);
        kit.S.Engine.Restore(first.BackupId, kit.Progress);
        kit.AssertUntouched();
    }

    [Fact]
    public void Boot_changes_keep_their_own_protection()
    {
        using var kit = new Kit(change: p => p.BitLockerStatus = "unknown");
        TurnOff(kit);
        kit.Unlock();
        var boot = kit.Fitting(t => t.Actions.Any(a => a.Type == "bcd")).First();
        var plan = kit.Plan([boot]);
        var ex = Assert.Throws<UserException>(() => kit.S.Engine.Apply(plan, new("skip", plan.Extreme, false, false), kit.Progress));
        Assert.Equal("recovery-key", ex.Code);
        kit.AssertUntouched();
        Assert.True(kit.Apply([boot]).RecoveryScript);
        Assert.True(File.Exists(kit.S.Recovery.ScriptPath));
    }

    [Fact]
    public void Another_boot_loader_only_blocks_boot_settings()
    {
        using var kit = new Kit(change: p => p.ForeignBoot = true);
        kit.Unlock();
        var boot = kit.S.Catalog.Tweaks.First(t => t.Actions.All(a => a.Type == "bcd"));
        Assert.Contains("boot entry", kit.S.Planner.StateOf(boot).BlockedReason);
        var others = kit.Fitting(t => t.Risk == Risk.Extreme && t.Actions.All(a => a.Type != "bcd"));
        Assert.NotEmpty(others);
        var result = kit.Apply(others);
        Assert.All(result.Outcomes, o => Assert.True(o.Ok, o.Message));
        Assert.True(result.RecoveryScript);
        var script = File.ReadAllText(kit.S.Recovery.ScriptPath);
        Assert.DoesNotContain("bcdedit", script);
        Assert.Contains("reg import", script);
        kit.S.Engine.RevertAll(kit.Progress);
        kit.AssertUntouched();
    }

    [Fact]
    public void A_silent_Windows_Management_only_costs_the_restore_point()
    {
        using var kit = new Kit(change: p => p.ManagementAnswers = false);
        Assert.Equal("silent", kit.S.Backups.RestorePoints);
        Assert.Equal("wmi-silent", Assert.Throws<UserException>(() => kit.Apply(Some)).Code);
        kit.AssertUntouched();
        var saved = kit.S.Backups.Load(kit.Apply(Some, restorePoint: "skip").BackupId, checkFiles: true);
        Assert.Equal(("skipped", "Windows Management does not answer"), (saved.RestorePoint.Status, saved.RestorePoint.Reason));
        Assert.Contains(saved.Files, f => f.Name == "bcd.bak");
        Assert.Contains(saved.Files, f => f.Name == "services.json");
    }

    [Fact]
    public void A_restore_point_cannot_be_skipped_when_Windows_can_make_one()
    {
        using var kit = new Kit();
        Assert.Equal("on", kit.S.Backups.RestorePoints);
        Assert.Equal("created", kit.S.Backups.Load(kit.Apply(Some, restorePoint: "skip").BackupId).RestorePoint.Status);
    }

    [Fact]
    public void Full_backups_are_on_unless_someone_turns_them_off()
    {
        Assert.True(new AppSettings().FullBackups);
        using var kit = new Kit();
        // A settings file from an older version does not know the option.
        File.WriteAllText(kit.S.Paths.SettingsFile, """{"welcomeAccepted":true}""");
        Assert.True(new JsonState<AppSettings>(kit.S.Paths.SettingsFile, () => new AppSettings()).Value.FullBackups);
    }
}
