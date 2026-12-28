using System.Runtime.InteropServices;

namespace KernelTweak.App;

/// <summary>Lets only one window run per signed-in session. A second start brings the first window forward.</summary>
public sealed partial class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private RegisteredWaitHandle? _wait;
    public bool First { get; }

    public SingleInstance(bool simulated)
    {
        var name = @"Local\KernelTweak" + (simulated ? "-simulation" : "");
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-show");
        _mutex = new Mutex(false, name + "-running");
        try { First = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { First = true; } // The previous one crashed.
    }

    public void ShowOther()
    {
        AllowSetForegroundWindow(-1);
        _show.Set();
    }

    public void OnShow(Action show) => _wait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _wait?.Unregister(null);
        if (First) _mutex.ReleaseMutex();
        _mutex.Dispose();
        _show.Dispose();
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);
}
