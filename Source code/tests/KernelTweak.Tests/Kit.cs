using KernelTweak.App;
using KernelTweak.Cleaner;
using KernelTweak.Core;
using KernelTweak.Server;
using KernelTweak.Simulation;

namespace KernelTweak.Tests;

/// <summary>One simulated PC in its own temp folder. Nothing in here can reach the real Windows settings.</summary>
public sealed class Kit : IDisposable
{
    public string Folder { get; }
    public SimulatedPc Pc { get; } = new();
    public AppServices S { get; }
    public FakeShell Shell { get; } = new();
    public Dictionary<string, SettingValue> Original { get; }
    public Quiet Progress { get; } = new();

    public Kit(string name = "kit", Action<SimulatedPc>? change = null)
    {
        Folder = Path.Combine(Path.GetTempPath(), "KernelTweak tests", $"{name} {Guid.NewGuid():N}");
        change?.Invoke(Pc);
        var root = Path.Combine(Folder, "PC");
        S = Composition.ForSimulation(Pc, AppPaths.ForFolder(Path.Combine(Folder, "Data")), new CleanerFolders(Path.Combine(root, "Local"), Path.Combine(root, "ProgramData"), Path.Combine(root, "Windows")), Shell);
        Original = new(Pc.Values);
    }

    public Plan Plan(string[] on, string[]? off = null) => S.Planner.Build(on, off ?? []);
    public ApplyResult Apply(string[] on, string[]? off = null, string restorePoint = "create")
    {
        var plan = Plan(on, off);
        return S.Engine.Apply(plan, new(restorePoint, plan.Extreme, false, true), Progress);
    }
    public string Status(string id) => S.Planner.StateOf(S.Catalog.Get(id)).Status;
    public string[] Fitting(Func<Tweak, bool> which) => S.Catalog.Tweaks.Where(which).Where(t => S.Planner.StateOf(t) is { BlockedReason: null, Total: > 0 }).Select(t => t.Id).ToArray();
    public void Unlock() => S.Settings.Save(S.Settings.Value with { ExtremeUnlocked = true });

    /// <summary>Every setting is exactly as Windows had it, including "was not there at all".</summary>
    public void AssertUntouched()
    {
        foreach (var (key, value) in Pc.Values)
            Assert.True(value.SameAs(Original.GetValueOrDefault(key) ?? SettingValue.Absent()), $"{key} is {value.Display}");
        foreach (var key in Original.Keys) Assert.True(Pc.Values.ContainsKey(key), key);
    }

    public void Dispose()
    {
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class Quiet : IProgressSink
{
    public List<string> Steps { get; } = [];
    public void Step(string text, double percent) { Assert.InRange(percent, 0, 100); Steps.Add(text); }
    public void Note(string text) { }
}

public sealed class FakeShell : IDesktopShell
{
    public List<string> Opened { get; } = [];
    public string? Folder, SaveAs, OpenThis;
    public void Open(string uri) => Opened.Add(uri);
    public void RunAsUser(string exe, string arguments) => Opened.Add(exe);
    public string? PickFolder(string title) => Folder;
    public string? PickSaveFile(string title, string suggestedName, string filter) => SaveAs;
    public string? PickOpenFile(string title, string filter) => OpenThis;
}
