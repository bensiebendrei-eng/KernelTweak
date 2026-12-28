using System.Security.Cryptography;

namespace KernelTweak.Core;

/// <summary>One concrete setting a tweak wants, worked out for this PC.</summary>
public sealed record ResolvedSetting(SettingAddress Address, Func<SettingValue, SettingValue> Desired, SettingValue? WindowsDefault);

public interface IPowerSchemes { Guid ActiveScheme { get; } }

public sealed class TweakResolver(ISystemProbe probe, IPowerSchemes power)
{
    public List<ResolvedSetting> Resolve(Tweak t) => t.Actions.SelectMany(Resolve).ToList();

    private IEnumerable<ResolvedSetting> Resolve(TweakAction a)
    {
        switch (a.Type)
        {
            case "registry" when a.Merge is { } merge:
                yield return new(new(SettingKind.Registry, a.Key!, a.Name!), current => MergeToken(current, merge), null);
                break;
            case "registry":
                yield return Fixed(new(SettingKind.Registry, a.Key!, a.Name!), a.Kind!, a.Value!, a.Default);
                break;
            case "service":
                yield return Fixed(new(SettingKind.Service, a.Name!), "start", a.Value!, a.Default);
                break;
            case "task":
                yield return Fixed(new(SettingKind.Task, a.Key!), "state", a.Value!, a.Default);
                break;
            case "bcd":
                yield return Fixed(new(SettingKind.Bcd, "{current}", a.Name!), Windows.BcdStore.Elements[a.Name!].Type, a.Value!, a.Default);
                break;
            case "power":
                yield return Fixed(new(SettingKind.Power, $@"{power.ActiveScheme:D}\{a.Subgroup}\{a.Setting}", a.Source!), "dword", a.Value!, a.Default);
                break;
            case "memoryAgent":
                yield return Fixed(new(SettingKind.MemoryAgent, "mmagent", a.Name!), "bool", a.Value!, a.Default);
                break;
            case "device":
                foreach (var d in probe.Get().Devices.Where(d => d.Class == a.Device && (a.NeedsInterrupt != "msi" || d.SupportsMsi)))
                    yield return Fixed(new(SettingKind.Registry, $@"HKLM\SYSTEM\CurrentControlSet\Enum\{d.InstanceId}\{a.Key}", a.Name!), a.Kind!, a.Value!, a.Default);
                break;
            default:
                throw new InvalidOperationException($"Unknown action type {a.Type}");
        }
    }

    private static ResolvedSetting Fixed(SettingAddress address, string type, string value, string? fallback)
    {
        var desired = SettingValue.Of(type, value);
        return new(address, _ => desired, fallback switch
        {
            null => null,
            "absent" => SettingValue.Absent(),
            _ => SettingValue.Of(type, fallback)
        });
    }

    /// <summary>Sets one "name=value" part of a "a=1;b=2;" string and leaves the other parts alone.</summary>
    internal static SettingValue MergeToken(SettingValue current, string token)
    {
        var name = token[..(token.IndexOf('=') + 1)];
        var parts = (current.Exists ? current.Data ?? "" : "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var at = parts.FindIndex(p => p.StartsWith(name, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) parts[at] = token; else parts.Add(token);
        return SettingValue.Of("string", string.Join(';', parts) + ";");
    }
}

public sealed record PlannedChange
{
    public required string TweakId { get; init; }
    public required string TweakName { get; init; }
    public required Risk Risk { get; init; }
    /// <summary>"apply", "undo", "default" (no saved original, so the Windows default) or "restore".</summary>
    public required string Direction { get; init; }
    public required SettingAddress Address { get; init; }
    public required SettingValue Before { get; init; }
    public required SettingValue After { get; init; }
    /// <summary>True when something else changed this setting after KernelTweak did.</summary>
    public bool ChangedElsewhere { get; init; }
}

public sealed class Plan
{
    public string Id { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    public DateTimeOffset Created { get; } = DateTimeOffset.UtcNow;
    public required List<string> Enable { get; init; }
    public required List<string> Disable { get; init; }
    public required List<PlannedChange> Changes { get; init; }
    public required List<string> Extreme { get; init; }
    public required string Restart { get; init; }
    public bool TouchesBoot => Changes.Any(c => c.Address.Kind == SettingKind.Bcd);
}

public sealed record TweakState(string Status, string? BlockedReason, bool Applied, int Active, int Total);

public sealed class Planner(Catalog catalog, TweakResolver resolver, SettingStores stores, ISystemProbe probe, JsonState<LedgerData> ledger, JsonState<AppSettings> settings)
{
    /// <summary>Works out whether a tweak is on, and who turned it on.</summary>
    public TweakState StateOf(Tweak t)
    {
        var applied = ledger.Value.Applied.ContainsKey(t.Id);
        var blocked = Compatibility.Blocked(t, probe.Get());
        try
        {
            var here = resolver.Resolve(t).Select(r => (r, now: stores.Read(r.Address))).Where(x => x.now.Available).ToList();
            if (here.Count == 0) return new("off", blocked ?? "Not present on this PC.", applied, 0, 0);
            var active = here.Count(x => x.now.SameAs(x.r.Desired(x.now)));
            var status = active == here.Count ? (applied ? "on" : "on-elsewhere") : applied ? "changed" : active > 0 ? "partial" : "off";
            return new(status, applied ? null : blocked, applied, active, here.Count);
        }
        catch (UserException ex) { return new("off", blocked ?? ex.Message, applied, 0, 0); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new("off", blocked ?? "KernelTweak could not read this setting, so it is left alone.", applied, 0, 0);
        }
    }

    public Plan Build(IReadOnlyCollection<string> enable, IReadOnlyCollection<string> disable)
    {
        if (enable.Intersect(disable).Any()) throw new UserException("A tweak cannot be turned on and off at once.");
        var changes = new List<PlannedChange>();
        var extreme = new List<string>();
        var restart = "none";

        void Track(Tweak t)
        {
            if (t.Restart == "restart" || (t.Restart == "signout" && restart == "none")) restart = t.Restart;
        }

        foreach (var t in enable.Distinct().Select(catalog.Get))
        {
            if (Compatibility.Blocked(t, probe.Get()) is { } why) throw new UserException($"{t.Name}: {why}", "blocked");
            if (t.Risk == Risk.Extreme)
            {
                if (!settings.Value.ExtremeUnlocked) throw new UserException("Extreme tweaks are locked. Unlock them in Settings first.", "extreme-locked");
                extreme.Add(t.Id);
            }
            var found = changes.Count;
            foreach (var r in resolver.Resolve(t))
            {
                var now = stores.Read(r.Address);
                if (!now.Available) continue;
                var want = r.Desired(now);
                if (!now.SameAs(want)) changes.Add(Change(t, "apply", r.Address, now, want));
            }
            if (changes.Count > found) Track(t);
        }

        foreach (var t in disable.Distinct().Select(catalog.Get))
        {
            var found = changes.Count;
            if (ledger.Value.Applied.TryGetValue(t.Id, out var entry))
            {
                foreach (var s in entry.Settings)
                {
                    var now = stores.Read(s.Address);
                    if (now.Available && !now.SameAs(s.Original))
                        changes.Add(Change(t, "undo", s.Address, now, s.Original) with { ChangedElsewhere = !now.SameAs(s.Applied) });
                }
            }
            else
            {
                foreach (var r in resolver.Resolve(t))
                {
                    var now = stores.Read(r.Address);
                    if (!now.Available) continue;
                    if (r.WindowsDefault is null)
                        throw new UserException($"{t.Name} was turned on outside KernelTweak, so there is no saved value to go back to.", "no-original");
                    if (!now.SameAs(r.WindowsDefault)) changes.Add(Change(t, "default", r.Address, now, r.WindowsDefault));
                }
            }
            if (changes.Count > found) Track(t);
        }

        return new Plan { Enable = enable.Distinct().ToList(), Disable = disable.Distinct().ToList(), Changes = changes, Extreme = extreme, Restart = restart };
    }

    /// <summary>The present settings of one tweak with their current values. Empty when they cannot be read.</summary>
    public List<Baseline> Settings(Tweak t)
    {
        try
        {
            return resolver.Resolve(t).Select(r => new Baseline { Address = r.Address, Value = stores.Read(r.Address) }).Where(b => b.Value.Available).ToList();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return []; }
    }

    /// <summary>A snapshot of every setting any tweak could change on this PC, plus everything ever touched.</summary>
    public List<Baseline> Snapshot()
    {
        var all = new Dictionary<string, SettingAddress>();
        foreach (var t in catalog.Tweaks)
        {
            try { foreach (var r in resolver.Resolve(t)) all[r.Address.Key] = r.Address; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* unreadable here, so it can never be changed either */ }
        }
        foreach (var b in ledger.Value.Touched.Values) all[b.Address.Key] = b.Address;

        var result = new List<Baseline>();
        foreach (var a in all.Values)
        {
            try { result.Add(new Baseline { Address = a, Value = stores.Read(a) }); }
            catch (Exception) when (!ledger.Value.Touched.ContainsKey(a.Key)) { }
        }
        return result;
    }

    private static PlannedChange Change(Tweak t, string direction, SettingAddress a, SettingValue before, SettingValue after) =>
        new() { TweakId = t.Id, TweakName = t.Name, Risk = t.Risk, Direction = direction, Address = a, Before = before, After = after };
}
