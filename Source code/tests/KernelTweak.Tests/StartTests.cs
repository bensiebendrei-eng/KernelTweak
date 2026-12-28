using System.Diagnostics;
using KernelTweak.Core;
using KernelTweak.Server;
using KernelTweak.Windows;
using Xunit;

namespace KernelTweak.Tests;

public class StartTests
{
    private static Startup Make(Kit kit, params Startup.Part[] parts) => new(parts, new(Path.Combine(kit.Folder, "times.json"), () => new StartTimes()), kit.S.Log);

    [Fact]
    public async Task The_page_sees_each_part_and_the_time_left()
    {
        using var kit = new Kit();
        using var first = new ManualResetEventSlim();
        using var second = new ManualResetEventSlim();
        var start = Make(kit, new("a", "Part one", 4000, first.Wait), new("b", "Part two", 6000, second.Wait));
        var v = start.View();
        Assert.Equal((false, "Part one", 10, false), (v.Ready, v.Step, v.SecondsLeft, v.Late));
        first.Set();
        await Until(() => start.View().Step == "Part two");
        v = start.View();
        Assert.Equal(6, v.SecondsLeft);
        Assert.InRange(v.Percent, 40, 45);
        second.Set();
        await start.Begin();
        Assert.Equal(new StartView(true, "Ready", 100, 0, false), start.View());
    }

    [Fact]
    public async Task The_next_start_knows_how_long_the_last_one_took()
    {
        using var kit = new Kit();
        await Make(kit, new Startup.Part("a", "Part", 30_000, () => Thread.Sleep(1200))).Begin();
        using var hold = new ManualResetEventSlim();
        var next = Make(kit, new Startup.Part("a", "Part", 30_000, hold.Wait));
        Assert.InRange(next.View().SecondsLeft, 1, 5);
        hold.Set();
        await next.Begin();
    }

    [Fact]
    public async Task A_slow_part_is_called_late_and_never_shows_as_finished()
    {
        using var kit = new Kit();
        using var hold = new ManualResetEventSlim();
        var start = Make(kit, new Startup.Part("a", "Part", 100, hold.Wait));
        await Until(() => start.View().Late);
        Assert.InRange(start.View().Percent, 80, 99);
        Assert.False(start.View().Ready);
        hold.Set();
        await start.Begin();
    }

    [Fact]
    public async Task A_part_that_fails_or_a_damaged_time_file_never_blocks_the_window()
    {
        using var kit = new Kit();
        File.WriteAllText(Path.Combine(kit.Folder, "times.json"), "{ not json");
        var start = Make(kit, new("a", "Broken", 50, () => throw new InvalidOperationException("no")), new("b", "Fine", 50, () => { }));
        await start.Begin();
        Assert.True(start.View().Ready);
    }

    [Fact]
    public void A_Windows_part_that_hangs_cannot_hold_up_the_start()
    {
        using var kit = new Kit();
        using var hang = new HangingBitLocker();
        var clock = Stopwatch.StartNew();
        var info = new SystemProbe(hang, kit.S.Log).Get();
        Assert.Equal("unknown", info.BitLocker);
        Assert.True(info.Build >= 19041);
        Assert.InRange(clock.Elapsed.TotalSeconds, 7, 12);
    }

    [Fact]
    public void Silent_Windows_Management_is_noticed_within_its_deadline()
    {
        Assert.False(Wmi.Within(new TaskCompletionSource().Task, TimeSpan.FromMilliseconds(80)));
        Assert.False(Wmi.Within(new TaskCompletionSource().Task, TimeSpan.FromSeconds(-5)));
        Assert.False(Wmi.Within(Task.FromException(new InvalidOperationException()), TimeSpan.FromSeconds(1)));
        Assert.True(Wmi.Within(Task.CompletedTask, TimeSpan.Zero));
        // The real one, whatever its state on this PC: many questions together still take one deadline.
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++) _ = Wmi.Answers;
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Without_Windows_Management_nothing_is_changed()
    {
        using var kit = new Kit(change: p => p.ManagementAnswers = false);
        var before = kit.Pc.Values.ToDictionary();
        var plan = kit.S.Planner.Build([kit.S.Catalog.InPreset("safe").First().Id], []);
        var ex = Assert.Throws<UserException>(() => kit.S.Engine.Apply(plan, new("create", [], false, false), kit.Progress));
        Assert.Equal("wmi-silent", ex.Code);
        Assert.Equal(before, kit.Pc.Values);
        Assert.Empty(kit.S.Backups.List());
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private sealed class HangingBitLocker : IBitLocker, IDisposable
    {
        private readonly ManualResetEventSlim _never = new();
        public string Status { get { _never.Wait(); return "off"; } }
        public void SuspendForOneRestart() { }
        public void Dispose() => _never.Set();
    }
}
