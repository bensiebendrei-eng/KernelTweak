using System.Diagnostics;
using KernelTweak.Core;

namespace KernelTweak.Server;

/// <summary>How long each part of the last start took on this PC, in milliseconds.</summary>
public sealed class StartTimes { public Dictionary<string, long> Parts { get; init; } = []; }

public sealed record StartView(bool Ready, string Step, int Percent, int SecondsLeft, bool Late);

/// <summary>
/// Reads the PC once, part by part, while the page shows how far it is. The time left comes from the last start
/// on this PC. The very first start uses typical values.
/// </summary>
public sealed class Startup(IReadOnlyList<Startup.Part> parts, JsonState<StartTimes> times, AppLog log)
{
    public sealed record Part(string Id, string Text, int Typical, Action Work);

    private readonly Lock _gate = new();
    private readonly Stopwatch _clock = new();
    private long[] _expected = [];
    private int _index = -1;
    private Task? _run;

    /// <summary>Starts once. Later calls return the same run.</summary>
    public Task Begin()
    {
        lock (_gate)
        {
            if (_run is not null) return _run;
            var known = Known();
            _expected = [.. parts.Select(p => Math.Clamp(known.GetValueOrDefault(p.Id, p.Typical), 20, 60_000))];
            _index = 0;
            _clock.Restart();
            return _run = Task.Run(Run);
        }
    }

    private void Run()
    {
        var took = new Dictionary<string, long>();
        foreach (var part in parts)
        {
            // A part that fails never blocks the window. The page that needs it shows its own message.
            try { part.Work(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { log.Error($"{part.Text} failed", ex); }
            lock (_gate)
            {
                took[part.Id] = _clock.ElapsedMilliseconds;
                _index++;
                _clock.Restart();
            }
        }
        log.Info($"Ready after {took.Values.Sum() / 1000.0:0.0} s ({string.Join(", ", took.Select(t => $"{t.Key} {t.Value} ms"))}).");
        try { times.Save(new StartTimes { Parts = took }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Error("Saving the start times failed", ex); }
    }

    private Dictionary<string, long> Known()
    {
        try { return times.Value.Parts; }
        catch (Exception ex) when (ex is UserException or IOException or UnauthorizedAccessException) { return []; }
    }

    public StartView View()
    {
        Begin();
        lock (_gate)
        {
            if (_index >= parts.Count) return new(true, "Ready", 100, 0, false);
            var (now, expected) = (_clock.ElapsedMilliseconds, _expected[_index]);
            var total = _expected.Sum();
            // A part that needs longer than expected stops just before its end instead of running past it.
            var done = _expected.Take(_index).Sum() + Math.Min(now, expected * 95 / 100);
            var left = Math.Max(0, expected - now) + _expected.Skip(_index + 1).Sum();
            return new(false, parts[_index].Text, (int)(done * 100 / total), (int)Math.Ceiling(left / 1000.0), now > expected * 3 / 2 + 700);
        }
    }
}
