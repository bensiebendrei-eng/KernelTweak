using System.Diagnostics;
using System.Runtime.InteropServices;
using KernelTweak.Core;

namespace KernelTweak.Windows;

/// <summary>Reaches the signed-in person's desktop. Dialogs run on the window's thread.</summary>
public sealed class DesktopShell(Func<Form?> window) : IDesktopShell
{
    private static readonly string[] Allowed = ["ms-settings:", "ms-windows-store://pdp/", "https://www.microsoft.com/", "https://account.microsoft.com/"];

    public void Open(string uri)
    {
        if (!Allowed.Any(a => uri.StartsWith(a, StringComparison.Ordinal)) || uri.Any(c => c is '"' or ' ' || char.IsControl(c)))
            throw new InvalidOperationException("This address is not allowed");
        // Explorer already runs as the signed-in person, so the target opens without administrator rights.
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, $"\"{uri}\"") { UseShellExecute = false })?.Dispose();
    }

    /// <summary>Asks the running Explorer to start a program, which is Microsoft's documented way to drop administrator rights.</summary>
    public void RunAsUser(string exe, string arguments)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var type = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")) ?? throw new InvalidOperationException(); // ShellWindows
                dynamic windows = Activator.CreateInstance(type)!;
                object empty = 0;
                dynamic desktop = windows.FindWindowSW(ref empty, ref empty, 8 /* desktop */, out int _, 1 /* need dispatch */) ??
                                  throw new InvalidOperationException("The desktop was not found. Is Explorer running?");
                desktop.Document.Application.ShellExecute(exe, arguments, Path.GetDirectoryName(exe) ?? "", "open", 1);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30))) throw new TimeoutException("Explorer did not answer.");
        if (error is not null) throw new InvalidOperationException($"The program could not be started: {error.Message}", error);
    }

    public string? PickFolder(string title) => OnWindow(owner =>
    {
        using var d = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true, ShowNewFolderButton = true };
        return d.ShowDialog(owner) == DialogResult.OK ? d.SelectedPath : null;
    });

    public string? PickSaveFile(string title, string suggestedName, string filter) => OnWindow(owner =>
    {
        using var d = new SaveFileDialog { Title = title, FileName = suggestedName, Filter = filter, OverwritePrompt = true, RestoreDirectory = true };
        return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
    });

    public string? PickOpenFile(string title, string filter) => OnWindow(owner =>
    {
        using var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, RestoreDirectory = true };
        return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
    });

    private string? OnWindow(Func<IWin32Window, string?> show) =>
        window() is { IsDisposed: false } form ? (string?)form.Invoke(() => show(form)) : null;
}
