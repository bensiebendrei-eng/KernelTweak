using System.Diagnostics;
using System.Management;
using KernelTweak.Core;

namespace KernelTweak.Windows;

public sealed record ToolResult(int ExitCode, string Output);

/// <summary>Runs Microsoft's own command line tools from System32, with fixed arguments and a time limit.</summary>
public static class SystemTool
{
    public static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

    public static ToolResult Run(string exe, IEnumerable<string> args, int seconds = 60)
    {
        var info = new ProcessStartInfo(Path.Combine(System32, exe))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = System32
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info) ?? throw new InvalidOperationException($"{exe} did not start");
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(TimeSpan.FromSeconds(seconds)))
        {
            p.Kill(entireProcessTree: true);
            throw new TimeoutException($"{exe} did not finish in {seconds} seconds");
        }
        p.WaitForExit();
        return new(p.ExitCode, (output.Result + error.Result).Trim());
    }

    public static ToolResult Require(string exe, IEnumerable<string> args, int seconds = 60)
    {
        var r = Run(exe, args, seconds);
        if (r.ExitCode != 0) throw new InvalidOperationException($"{exe} reported an error ({r.ExitCode}). {r.Output}");
        return r;
    }
}

/// <summary>WMI can hang on damaged systems, so every call gets a time limit.</summary>
public static class Wmi
{
    private static readonly Lock Gate = new();
    private static Task? _question;
    private static long _asked;

    /// <summary>
    /// Windows Management can hang without an error, and everything that needs it hangs too. One small question
    /// shows that early. All callers share it and its deadline, so together they wait a few seconds at most.
    /// </summary>
    public static bool Answers
    {
        get
        {
            var question = Ask();
            return Within(question, TimeSpan.FromSeconds(3) - TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _asked)));
        }
    }

    /// <summary>For work that cannot be skipped: gives Windows Management more time, then stops with a clear message.</summary>
    public static void Require()
    {
        if (!Within(Ask(), TimeSpan.FromSeconds(15)))
            throw new UserException("Windows Management (WMI) is not answering on this PC, and Windows needs it for restore points. Restart the PC and try again.", "wmi-silent");
    }

    private static Task Ask()
    {
        lock (Gate)
        {
            if (_question is null or { IsFaulted: true })
            {
                Interlocked.Exchange(ref _asked, Environment.TickCount64);
                _question = Task.Factory.StartNew(() => new ManagementScope(@"\\.\root\cimv2").Connect(), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
            return _question;
        }
    }

    internal static bool Within(Task question, TimeSpan time)
    {
        try { return question.Wait(time > TimeSpan.Zero ? time : TimeSpan.Zero); }
        catch (AggregateException) { return false; }
    }

    public static T Call<T>(int seconds, Func<T> work)
    {
        var task = Task.Run(work);
        try
        {
            if (!task.Wait(TimeSpan.FromSeconds(seconds))) throw new TimeoutException("Windows Management did not answer in time.");
        }
        catch (AggregateException ex) { throw new InvalidOperationException(ex.InnerException!.Message, ex.InnerException); }
        return task.Result;
    }

    public static uint Invoke(string scope, string cls, string method, params (string Name, object Value)[] args) =>
        InvokeRaw(scope, cls, method, args)?["ReturnValue"] is { } r ? Convert.ToUInt32(r) : 0;

    public static ManagementBaseObject? InvokeRaw(string scope, string cls, string method, params (string Name, object Value)[] args)
    {
        using var c = new ManagementClass(new ManagementScope(scope), new ManagementPath(cls), null);
        using var input = args.Length > 0 ? c.GetMethodParameters(method) : null;
        foreach (var (name, value) in args) input![name] = value;
        return c.InvokeMethod(method, input, null);
    }
}
