using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using KernelTweak.App;
using KernelTweak.Cleaner;
using KernelTweak.Core;
using KernelTweak.Windows;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace KernelTweak.Tests;

/// <summary>A private registry file in the temp folder. It is never part of the real registry.</summary>
public sealed partial class PrivateHive : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "KernelTweak tests", $"hive {Guid.NewGuid():N}")).FullName;
    public RegistryKey Root { get; }

    static PrivateHive()
    {
        // Windows can hold a file until the test program ends. Those are removed at the next run.
        var all = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "KernelTweak tests"));
        if (!all.Exists) return;
        foreach (var old in all.EnumerateDirectories("hive *")) try { old.Delete(true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public PrivateHive()
    {
        Assert.Equal(0, RegLoadAppKeyW(Path.Combine(_folder, "test.dat"), out var key, 0xF003F, 0, 0));
        Root = RegistryKey.FromHandle(new SafeRegistryHandle(key, true));
    }

    public void Dispose()
    {
        Root.Dispose();
        // Windows lets go of the file once the last key inside it is closed.
        for (var i = 0; i < 20 && Directory.Exists(_folder); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try { Directory.Delete(_folder, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
        }
    }

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegLoadAppKeyW(string file, out nint key, uint access, uint options, uint reserved);
}

public class RegistryTests
{
    public static TheoryData<string, string> Kinds => new()
    {
        { "dword", "0" }, { "dword", "4294967295" }, { "qword", "18446744073709551615" }, { "string", "" }, { "string", "Grüße \"李\" \\ %PATH%" },
        { "expandstring", @"%SystemRoot%\x" }, { "binary", "00FF10" }, { "binary", "" }, { "none", "0102" }, { "multistring", "610000006200630000000000" }, { "multistring", "0000" }
    };

    [Theory, MemberData(nameof(Kinds))]
    public void Every_type_survives_a_round_trip(string type, string data)
    {
        using var hive = new PrivateHive();
        var store = new RegistryStore(hive.Root, "T");
        var a = new SettingAddress(SettingKind.Registry, @"HKLM\SOFTWARE\Some Key\Deeper", "Välue");
        Assert.Equal(5, store.Read(a).MissingKeys); // T, HKLM, SOFTWARE, Some Key, Deeper
        new SettingStores([store]).WriteVerified(a, SettingValue.Of(type, data));
        var text = RegFile.Build([new Baseline { Address = a, Value = store.Read(a) }], _ => true);
        Assert.Contains(@"[HKEY_LOCAL_MACHINE\SOFTWARE\Some Key\Deeper]", text);
    }

    [Fact]
    public void Undo_removes_keys_that_did_not_exist_but_nothing_else()
    {
        using var hive = new PrivateHive();
        hive.Root.CreateSubKey(@"T\HKCU\Software").Dispose();
        var store = new RegistryStore(hive.Root, "T");
        var a = new SettingAddress(SettingKind.Registry, @"HKCU\Software\New\Sub", "V");
        var before = store.Read(a);
        store.Write(a, SettingValue.Of("dword", "1"));
        store.Write(a, before);
        Assert.Empty(hive.Root.OpenSubKey(@"T\HKCU\Software")!.GetSubKeyNames());

        store.Write(a, SettingValue.Of("dword", "1"));
        store.Write(a with { Path = @"HKCU\Software\New", Name = "Other program" }, SettingValue.Of("string", "keep"));
        store.Write(a, before);
        Assert.Equal("keep", hive.Root.OpenSubKey(@"T\HKCU\Software\New")!.GetValue("Other program"));
        Assert.Null(hive.Root.OpenSubKey(@"T\HKCU\Software\New\Sub"));
    }

    [Fact]
    public void Other_registry_areas_are_refused() =>
        Assert.Throws<InvalidOperationException>(() => new RegistryStore("S-1-5-21-1-2-3-4").Read(new(SettingKind.Registry, @"HKCR\txtfile", "")));

    [Fact]
    public void Reg_file_marks_new_values_for_removal()
    {
        var a = new SettingAddress(SettingKind.Registry, @"HKCU\Software\X", "Quote\"d");
        var text = RegFile.Build([new Baseline { Address = a, Value = SettingValue.Absent(1) }], _ => true);
        Assert.Contains("[HKEY_CURRENT_USER\\Software\\X]\r\n\"Quote\\\"d\"=-\r\n", text);
        Assert.DoesNotContain("Quote", RegFile.Build([new Baseline { Address = a, Value = SettingValue.Absent(1) }], _ => false));
    }

    [Fact]
    public void Boot_values_are_read_without_parsing_translated_text()
    {
        using var hive = new PrivateHive();
        const string id = "{aaaaaaaa-0000-0000-0000-000000000001}";
        var store = new BcdStore(hive.Root, "BCD", () => id);
        var tick = new SettingAddress(SettingKind.Bcd, "{current}", "disabledynamictick");
        Assert.Throws<UnauthorizedAccessException>(() => store.Read(tick)); // Unknown is never treated as "not set".
        hive.Root.CreateSubKey($@"BCD\Objects\{id}\Elements\260000a5").SetValue("Element", new byte[] { 1 });
        hive.Root.CreateSubKey($@"BCD\Objects\{id}\Elements\250000f0").SetValue("Element", BitConverter.GetBytes(1L));
        Assert.Equal("true", store.Read(tick).Data);
        Assert.Equal("1", store.Read(tick with { Name = "hypervisorlaunchtype" }).Data);
        Assert.False(store.Read(tick with { Name = "tscsyncpolicy" }).Exists);
        Assert.Equal("yes", BcdStore.ToArgument("disabledynamictick", "true"));
        Assert.Throws<InvalidOperationException>(() => BcdStore.ToArgument("tscsyncpolicy", "5 & calc"));
    }
}

public class PrivacyTests
{
    [Theory]
    [InlineData("José O'Neil (test)")]
    [InlineData("李雷")]
    [InlineData("Jean-Luc.D")]
    [InlineData("Åsa Öberg")]
    [InlineData("a+b [x]")]
    public void Names_never_reach_the_log(string user)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "KernelTweak tests", $"log {Guid.NewGuid():N}")).FullName;
        try
        {
            var log = new AppLog(folder, new Redactor([user], ["PC-Name-7"]));
            log.Info($@"C:\Users\{user}\AppData\Local\Temp\x.tmp and {user.ToUpperInvariant()} on pc-name-7");
            log.Error("failed", new IOException($@"Access to 'D:\Users\{user}\file' denied for S-1-5-21-111-222-333-1001"));
            log.Info("C:\\Users\\Someone Else\\file");
            foreach (var text in new[] { log.Export(), string.Join("\n", log.Tail(50)) })
            {
                Assert.DoesNotContain(user, text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("pc-name-7", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("S-1-5-21", text);
                Assert.DoesNotContain("Someone Else", text);
                Assert.Contains("Temp\\x.tmp", text);
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}

public class LanguageTests
{
    [Theory]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    [InlineData("ar-SA")]
    [InlineData("ja-JP")]
    [InlineData("th-TH")]
    [InlineData("fa-IR")]
    public void Backup_apply_and_restore_work_in(string culture)
    {
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            using var kit = new Kit($"Müller & Söhne {culture}");
            var first = kit.Apply(kit.Fitting(t => t.Risk != Risk.Extreme)).BackupId;
            Assert.Matches("^20[0-9]{6}-[0-9]{6}$", first);
            Assert.Contains("dword:0000", File.ReadAllText(Path.Combine(kit.S.Backups.Folder(first), "settings.reg"), Encoding.Unicode));
            kit.S.Engine.Restore(first, kit.Progress);
            kit.AssertUntouched();
            Assert.Equal("1.5 KB", CleanerEngine.Size(1536));
            Assert.True(kit.S.Backups.List().All(b => b.Readable));
        }
        finally { (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before; }
    }
}

public class AppsTests
{
    [Fact]
    public void Essential_apps_are_not_listed_and_cannot_be_removed()
    {
        using var kit = new Kit();
        var list = kit.S.Debloat.List();
        Assert.All(new[] { "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.VCLibs.140.00" }, n =>
        {
            Assert.DoesNotContain(list, a => a.Id.StartsWith(n));
            Assert.Equal("unknown-app", Assert.Throws<UserException>(() => kit.S.Debloat.Remove([n + "_8wekyb3d8bbwe"], true, "create", kit.Progress)).Code);
        });
        Assert.Equal("optional", list.Single(a => a.Name == "Contoso Notes").Group);
    }

    [Fact]
    public void Removing_makes_a_backup_first_and_offers_the_app_again()
    {
        using var kit = new Kit();
        var app = kit.S.Debloat.List().First(a => a.Name == "Clipchamp");
        kit.Pc.FailBcdExport = true;
        Assert.Throws<UserException>(() => kit.S.Debloat.Remove([app.Id], true, "create", kit.Progress));
        Assert.Contains(kit.S.Debloat.List(), a => a.Id == app.Id);
        kit.Pc.FailBcdExport = false;
        Assert.True(((ApplyResult)kit.S.Debloat.Remove([app.Id], true, "create", kit.Progress)).Outcomes.Single().Ok);
        Assert.Contains(kit.Pc.Log, l => l.EndsWith("and blocked"));
        Assert.Equal(app.Id, kit.S.Debloat.Removed().Single().Id);
        Assert.Equal("store", kit.S.Debloat.Reinstall(app.Id, kit.Shell));
        Assert.StartsWith("ms-windows-store://pdp/?PFN=Clipchamp", kit.Shell.Opened.Single());
        Assert.Throws<UserException>(() => kit.S.Debloat.Reinstall("something else", kit.Shell));
    }

    [Fact]
    public void Company_PCs_keep_their_apps()
    {
        using var kit = new Kit(change: p => p.Info = p.Info with { Managed = true });
        Assert.Equal("blocked", Assert.Throws<UserException>(() => kit.S.Debloat.Remove([kit.S.Debloat.List()[0].Id], true, "create", kit.Progress)).Code);
    }

    [Theory]
    [InlineData("DE", true)]
    [InlineData("US", false)]
    [InlineData(null, false)]
    public void Edge_follows_the_region_rules_of_Windows(string? region, bool allowed)
    {
        var file = """{"policies":[{"guid":"{other}","defaultState":"enabled"},{"guid":"{1BCA278A-5D11-4ACF-AD2F-F9AB6D7F93A6}","defaultState":"disabled","conditions":{"region":{"enabled":["AT","DE"]}}}]}"""u8.ToArray();
        Assert.Equal(allowed, InboxApps.EdgeRemovalAllowed(file, region));
        Assert.False(InboxApps.EdgeRemovalAllowed("""{"policies":[]}"""u8.ToArray(), region));
    }

    [Theory]
    [InlineData(@"""C:\Users\A B\AppData\Local\Microsoft\OneDrive\25.1\OneDriveSetup.exe""  /uninstall ", @"C:\Users\A B\AppData\Local\Microsoft\OneDrive\25.1\OneDriveSetup.exe", "/uninstall")]
    [InlineData(@"C:\Program Files\Microsoft OneDrive\OneDriveSetup.exe /uninstall /allusers", @"C:\Program Files\Microsoft OneDrive\OneDriveSetup.exe", "/uninstall /allusers")]
    [InlineData(@"cmd.exe /c calc", null, null)]
    [InlineData(@"OneDriveSetup.exe /uninstall", null, null)]
    [InlineData(@"C:\x\OneDriveSetup.exe & calc", @"C:\x\OneDriveSetup.exe", "/uninstall")]
    public void The_OneDrive_command_is_rebuilt_and_not_trusted(string command, string? exe, string? arguments)
    {
        var r = InboxApps.ParseUninstaller(command);
        Assert.Equal((exe, arguments), (r?.Exe, r?.Arguments));
    }
}

/// <summary>Looks at the real Windows without changing anything.</summary>
public class ReadOnlyTests
{
    private static readonly AppLog Log = new(Path.Combine(Path.GetTempPath(), "KernelTweak tests missing"), new Redactor([], []));

    [Fact]
    public void System_facts_can_be_read()
    {
        var i = new SystemProbe(new BitLocker(), Log).Get();
        Assert.True(i.Build >= 19041);
        Assert.InRange(i.RamGb, 1, 4096);
        Assert.NotEmpty(i.CpuVendor);
        Assert.InRange(i.BootTime, DateTimeOffset.Now.AddYears(-3), DateTimeOffset.Now);
    }

    [Fact]
    public void All_settings_that_need_no_admin_rights_can_be_read()
    {
        var user = new UserContext();
        Assert.True(UserContext.IsAccountSid(user.Sid));
        var power = new PowerStore();
        var stores = new SettingStores([new RegistryStore(user.Sid), new ServiceStore(), new TaskStore(), power]);
        var resolver = new TweakResolver(new SystemProbe(new BitLocker(), Log), power);
        var read = 0;
        foreach (var r in Catalog.LoadEmbedded().Tweaks.SelectMany(resolver.Resolve).Where(r => r.Address.Kind is not (SettingKind.Bcd or SettingKind.MemoryAgent))) { stores.Read(r.Address); read++; }
        Assert.True(read > 80);
    }

    [Fact]
    public void Lists_for_the_backup_are_complete()
    {
        Assert.Contains(ServiceStore.ListAll(), s => s.Name == "EventLog" && s.Start == "auto");
        Assert.NotEmpty(TaskStore.ListAll());
        Assert.Contains(StoreApps.All(new UserContext().Sid), p => p.Name == "Microsoft.WindowsStore");
    }

    [Fact]
    public void System_Protection_can_be_read()
    {
        Assert.SkipUnless(Environment.IsPrivilegedProcess, "Windows shows this only to administrators.");
        Assert.Contains(new BackupSource(new PowerStore(), new UserContext()).SystemProtection, new[] { "on", "off", "blocked" });
    }

    [Fact]
    public void The_browser_profile_is_outside_the_folder_for_administrators()
    {
        // WebView2 runs without administrator rights, so it could not open anything in there.
        var user = new UserContext();
        var paths = AppPaths.ForMachine(user.LocalAppData);
        Assert.StartsWith(user.LocalAppData + "\\", paths.WebView);
        Assert.False(SafeDelete.IsInside(paths.WebView, paths.Root));
        foreach (var protectedPath in new[] { paths.Backups, paths.Recovery, paths.Logs, paths.Bin, paths.Runtime, paths.SettingsFile, paths.LedgerFile }) Assert.True(SafeDelete.IsInside(protectedPath, paths.Root));
    }

    [Fact]
    public void Only_files_signed_by_Microsoft_are_trusted()
    {
        Assert.True(WebViewRuntime.SignedByMicrosoft(Path.Combine(AppContext.BaseDirectory, "Microsoft.Web.WebView2.Core.dll")));
        Assert.False(WebViewRuntime.SignedByMicrosoft(typeof(Kit).Assembly.Location));
    }

    [Fact]
    public void Folders_made_by_others_are_not_trusted()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "KernelTweak tests", $"plain {Guid.NewGuid():N}"));
        try { Assert.False(SecureFolder.IsTrusted(dir)); } finally { dir.Delete(); }
    }
}
