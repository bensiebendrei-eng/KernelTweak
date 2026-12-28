namespace KernelTweak.Core;

public interface IProgressSink
{
    void Step(string text, double percent);
    void Note(string text);
}

public sealed class Job : IProgressSink
{
    private readonly Lock _gate = new();
    private readonly List<string> _notes = [];
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public required string Kind { get; init; }
    private string _step = "Starting";
    private double _percent;
    private string _state = "running";
    private object? _result;
    private string? _error, _code;
    internal Task Work { get; set; } = Task.CompletedTask;

    public void Step(string text, double percent) { lock (_gate) { _step = text; _percent = Math.Clamp(percent, 0, 100); } }
    public void Note(string text) { lock (_gate) { if (_notes.Count < 500) _notes.Add(text); } }
    internal void Done(object? result) { lock (_gate) { _state = "done"; _percent = 100; _result = result; } }
    internal void Fail(string error, string code) { lock (_gate) { _state = "failed"; _error = error; _code = code; } }

    public bool Running { get { lock (_gate) return _state == "running"; } }

    public object View()
    {
        lock (_gate) return new { id = Id, kind = Kind, step = _step, percent = _percent, state = _state, notes = _notes.ToArray(), result = _result, error = _error, code = _code };
    }
}

/// <summary>Runs one system-changing job at a time.</summary>
public sealed class JobRunner(AppLog log)
{
    private readonly Lock _gate = new();
    private Job? _current;
    private readonly Dictionary<string, Job> _jobs = [];

    public bool Busy { get { lock (_gate) return _current?.Running == true; } }

    public Job Start(string kind, Func<IProgressSink, object?> work)
    {
        lock (_gate)
        {
            if (_current?.Running == true) throw new UserException("Something is still running. Wait until it finishes.", "busy");
            var job = new Job { Kind = kind };
            if (_jobs.Count > 20) _jobs.Clear();
            _jobs[job.Id] = _current = job;
            job.Work = Task.Factory.StartNew(() => Run(job, work), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            return job;
        }
    }

    private void Run(Job job, Func<IProgressSink, object?> work)
    {
        try { job.Done(work(job)); }
        catch (UserException ex) { log.Warn($"{job.Kind} stopped: {ex.Message}"); job.Fail(ex.Message, ex.Code); }
        catch (Exception ex) { log.Error($"{job.Kind} failed", ex); job.Fail(ex.Message, "failed"); }
    }

    public Job? Find(string id) { lock (_gate) return _jobs.GetValueOrDefault(id); }
}
