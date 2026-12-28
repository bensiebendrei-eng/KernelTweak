using System.Globalization;
using KernelTweak.Cleaner;
using KernelTweak.Core;
using KernelTweak.Windows;

namespace KernelTweak.Tests;

public sealed class CleanerTests : IDisposable
{
    // Deliberately awkward: spaces, an apostrophe, accents and characters from other scripts.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KernelTweak tests", $"Zoë O'Näme 李 {Guid.NewGuid():N}");
    private readonly CleanerFolders _folders;
    private readonly AppLog _log;
    private readonly Services _services = new();
    private readonly Quiet _progress = new();

    private sealed class Services : IServiceControl
    {
        public List<string> Stopped { get; } = [];
        public string TryStop(string name) { Stopped.Add(name); return "stopped"; }
    }

    public CleanerTests()
    {
        _folders = new(Path.Combine(_root, "Local"), Path.Combine(_root, "ProgramData"), Path.Combine(_root, "Windows"));
        Directory.CreateDirectory(_root);
        _log = new AppLog(_root, new Redactor([], []));
    }

    public void Dispose()
    {
        // Links first, so removing the test folder can never follow one.
        foreach (var d in new DirectoryInfo(_root).EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Where(d => d.LinkTarget is not null).ToList()) d.Delete();
        Directory.Delete(_root, recursive: true);
    }

    private CleanerEngine Engine(Func<string, bool>? running = null) =>
        new(Catalog.ReadEmbedded<CleanTargets>(typeof(Catalog).Assembly, "data/cleaner.json"), _folders, _services, _log, running ?? (_ => false));

    private string Make(string relative, int days = 10, int size = 1000)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        Age(path, days);
        return path;
    }

    private static void Age(string path, int days)
    {
        var t = DateTime.UtcNow.AddDays(-days);
        File.SetCreationTimeUtc(path, t);
        File.SetLastWriteTimeUtc(path, t);
    }

    [Fact]
    public void Deletes_old_files_and_reports_the_space()
    {
        var old = Make(@"Local\Temp\a\b\old.tmp", size: 5000);
        var fresh = Make(@"Local\Temp\fresh.tmp", days: 0);
        var outside = Make(@"Local\Documents\letter.docx");
        var e = Engine();
        var plan = e.Preview(["temp"], _progress);
        Assert.Equal([old], plan.Targets.SelectMany(t => t.Roots).SelectMany(r => r.Files).Select(f => f.Path));
        Assert.True(File.Exists(old)); // A preview never deletes.
        var r = e.Run(plan, _progress);
        Assert.Equal((5000, 1), (r.Freed, r.Deleted));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(outside));
        Assert.True(Directory.Exists(Path.Combine(_root, @"Local\Temp")));
    }

    [Fact]
    public void Files_in_use_changed_or_added_after_the_preview_stay()
    {
        var open = Make(@"Local\Temp\open.tmp");
        var changed = Make(@"Local\Temp\changed.tmp");
        var e = Engine();
        var plan = e.Preview(["temp"], _progress);
        File.WriteAllText(changed, "new content");
        var added = Make(@"Local\Temp\added.tmp");
        using (File.OpenRead(open))
        {
            var r = e.Run(plan, _progress);
            Assert.Equal((0, 1, 1), (r.Deleted, r.InUse, r.Kept));
        }
        Assert.All(new[] { open, changed, added }, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public void Links_are_never_followed()
    {
        var precious = Make(@"Private\precious.tmp");
        Make(@"Local\Temp\normal.tmp");
        Junction(Path.Combine(_root, @"Local\Temp\link"), Path.Combine(_root, "Private"));
        var e = Engine();
        var plan = e.Preview(["temp"], _progress);
        Assert.DoesNotContain(plan.Targets.SelectMany(t => t.Roots).SelectMany(r => r.Files), f => f.Path.Contains("precious"));
        e.Run(plan, _progress);
        Assert.True(File.Exists(precious));
    }

    [Fact]
    public void A_folder_swapped_for_a_link_after_the_preview_is_refused()
    {
        Make(@"Local\Temp\sub\same-name.tmp");
        var precious = Make(@"Private\same-name.tmp");
        var e = Engine();
        var plan = e.Preview(["temp"], _progress);
        File.SetLastWriteTimeUtc(precious, new DateTime(plan.Targets[0].Roots.SelectMany(r => r.Files).Single().WrittenTicks, DateTimeKind.Utc));
        Directory.Delete(Path.Combine(_root, @"Local\Temp\sub"), true);
        Junction(Path.Combine(_root, @"Local\Temp\sub"), Path.Combine(_root, "Private"));
        var r = e.Run(plan, _progress);
        Assert.Equal((0, 1), (r.Deleted, r.Kept));
        Assert.True(File.Exists(precious));
    }

    [Fact]
    public void A_linked_temp_folder_is_skipped_completely()
    {
        var precious = Make(@"Private\precious.tmp");
        Directory.CreateDirectory(Path.Combine(_root, "Local"));
        Junction(Path.Combine(_root, @"Local\Temp"), Path.Combine(_root, "Private"));
        var e = Engine();
        Assert.Equal(0, e.Run(e.Preview(["temp"], _progress), _progress).Deleted);
        Assert.True(File.Exists(precious));
    }

    [Fact]
    public void Browser_caches_leave_personal_data_alone()
    {
        var cache = Make(@"Local\Google\Chrome\User Data\Profile 1\Cache\Cache_Data\f_0001");
        var personal = new[] { "Login Data", "Cookies", "History", "Bookmarks", "Web Data", @"Network\Cookies" }.Select(n => Make($@"Local\Google\Chrome\User Data\Profile 1\{n}")).ToArray();
        var blocked = Engine(p => p == "chrome");
        Assert.Contains("Google Chrome", blocked.Preview(["chrome-cache"], _progress).Targets[0].Skipped);
        var e = Engine();
        Assert.Equal(1, e.Run(e.Preview(["chrome-cache"], _progress), _progress).Deleted);
        Assert.False(File.Exists(cache));
        Assert.All(personal, p => Assert.True(File.Exists(p), p));
    }

    [Fact]
    public void Every_target_together_deletes_only_inside_its_own_folders()
    {
        var keep = new[]
        {
            Make(@"Local\notes.tmp"), Make(@"Windows\System32\drivers\x.sys"), Make(@"Windows\Prefetch\a.pf"), Make(@"ProgramData\Microsoft\Windows\keep.dat"),
            Make(@"Local\Microsoft\Windows\Explorer\iconcache.db"), Make(@"Local\Mozilla\Firefox\Profiles\x.default\logins.json"), Make(@"Local\Packages\app\data.bin")
        };
        Make(@"Local\Microsoft\Windows\Explorer\thumbcache_256.db");
        Make(@"Local\CrashDumps\app.exe.1.dmp");
        var e = Engine();
        var r = e.Run(e.Preview(e.Targets.Select(t => t.Id).ToArray(), _progress), _progress);
        Assert.Equal(2, r.Deleted);
        Assert.All(keep, k => Assert.True(File.Exists(k), k));
        Assert.Equal(["DiagTrack", "MapsBroker", "RetailDemo", "TrkWks", "WerSvc"], _services.Stopped);
    }

    [Theory]
    [InlineData("..\\x", "*")]
    [InlineData("C:\\x", "*")]
    [InlineData("", "*")]
    [InlineData("a\\\\b", "*")]
    [InlineData("Documents", "*")]
    [InlineData("Google\\Chrome\\User Data\\Default", "Login Data")]
    [InlineData("Temp", "..\\*")]
    [InlineData("SoftwareDistribution\\Download", "*")]
    public void Unsafe_definitions_do_not_load(string path, string files) =>
        Assert.Throws<InvalidOperationException>(() => new CleanerEngine(new CleanTargets
        {
            Targets = [new CleanTarget { Id = "x", Name = "x", About = "x", Folders = [new CleanFolder { Root = "LocalAppData", Path = path, Files = files }] }]
        }, _folders, _services, _log));

    [Fact]
    public void Unknown_items_are_refused() => Assert.Throws<UserException>(() => Engine().Preview([@"C:\Users"], _progress));

    [Theory]
    [InlineData("login", 5, 12, 0)]
    [InlineData("login", 0, 12, 0)]
    [InlineData("daily", 0, 0, 0)]
    [InlineData("daily", 0, 23, 0)]
    [InlineData("weekly", 0, 18, 6)]
    public void Schedules_read_back_the_same(string frequency, int delay, int hour, int day)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "en-US", "de-DE", "ar-SA", "th-TH", "fa-IR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                var options = new ScheduleOptions(frequency, delay, hour, day);
                var xml = ScheduleXml.Build(options, @"C:\Program Data & Co\KernelTweak.exe", "S-1-5-21-1-2-3-1001", false, new DateTime(2026, 3, 1));
                Assert.Equal(options, ScheduleXml.Parse(xml));
                Assert.Contains("HighestAvailable", xml);
                Assert.Contains("<Hidden>true</Hidden>", xml);
                Assert.Contains("--clean-scheduled S-1-5-21-1-2-3-1001", xml);
                if (frequency != "login") Assert.Contains("2026-03-01T", xml);
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [InlineData("hourly", 0, 0, 0)]
    [InlineData("daily", 0, 24, 0)]
    [InlineData("login", 61, 0, 0)]
    [InlineData("weekly", 0, 0, 7)]
    public void Bad_schedules_are_refused(string f, int d, int h, int w) => Assert.Throws<UserException>(() => new ScheduleOptions(f, d, h, w).Checked());

    /// <summary>Folder junctions need no administrator rights, unlike symbolic links.</summary>
    private static void Junction(string link, string target)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }
}
