using System.Runtime.InteropServices;
using KernelTweak.Core;
using KernelTweak.Server;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace KernelTweak.App;

public sealed partial class MainWindow : Form
{
    private static readonly Color Background = Color.FromArgb(11, 14, 19);
    private readonly LocalServer _server;
    private readonly AppServices _services;
    private readonly WebView2 _view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Background, AllowExternalDrop = false };
    private CoreWebView2Environment? _environment;

    public MainWindow(LocalServer server, AppServices services)
    {
        (_server, _services) = (server, services);
        Text = services.Simulated ? "KernelTweak (simulation)" : "KernelTweak";
        BackColor = Background;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(1120, 740);
        MinimumSize = new Size(860, 600);
        StartPosition = FormStartPosition.CenterScreen;
        using (var icon = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico")) if (icon is not null) Icon = new Icon(icon);
        Controls.Add(_view);
        Activated += (_, _) => TellPage();
        Deactivate += (_, _) => TellPage();
        Resize += (_, _) => TellPage();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var on = 1;
        DwmSetWindowAttribute(Handle, 20 /* dark title bar */, ref on, 4);
        var caption = ColorTranslator.ToWin32(Background);
        DwmSetWindowAttribute(Handle, 35 /* title bar color, Windows 11 */, ref caption, 4);
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try { await StartPage(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _services.Log.Error("The window could not load", ex);
            MessageBox.Show(this, $"KernelTweak could not show its window, because Microsoft's WebView2 did not start. Nothing on this PC was changed.\n\nRestart the PC and try again. If that does not help, delete this folder:\n{_services.Paths.WebView}\n\n{ex.Message}", "KernelTweak", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private async Task StartPage()
    {
        var options = new CoreWebView2EnvironmentOptions
        {
            // The page only ever talks to 127.0.0.1. Every other address is made unreachable, so the browser part cannot phone home.
            AdditionalBrowserArguments = "--host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\" --disable-background-networking --disable-component-update --disable-domain-reliability --no-pings",
            IsCustomCrashReportingEnabled = true, // Crash reports stay on this PC.
            AreBrowserExtensionsEnabled = false
        };
        _environment = await CoreWebView2Environment.CreateAsync(null, _services.Paths.WebView, options);
        await _view.EnsureCoreWebView2Async(_environment);
        var core = _view.CoreWebView2;
        var s = core.Settings;
        s.AreDevToolsEnabled = s.AreDefaultContextMenusEnabled = s.IsStatusBarEnabled = s.AreHostObjectsAllowed = s.AreDefaultScriptDialogsEnabled = false;
        s.IsPasswordAutosaveEnabled = s.IsGeneralAutofillEnabled = s.IsReputationCheckingRequired = s.AreBrowserAcceleratorKeysEnabled = s.IsSwipeNavigationEnabled = false;

        bool Ours(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var u) && u is { Scheme: "http", Host: "127.0.0.1" } && u.Port == _server.Port;
        // The secret is added here, outside the page, so scripts never see it.
        core.AddWebResourceRequestedFilter(_server.Address + "*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, a) => { if (Ours(a.Request.Uri)) a.Request.Headers.SetHeader(RequestGuard.Header, _server.Token); };
        core.NavigationStarting += (_, a) => a.Cancel = !Ours(a.Uri);
        core.FrameNavigationStarting += (_, a) => a.Cancel = true;
        core.NewWindowRequested += (_, a) => a.Handled = true;
        core.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, a) => a.Cancel = true;
        core.NavigationCompleted += (_, _) => TellPage();
        core.ProcessFailed += (_, a) =>
        {
            _services.Log.Warn($"The page process stopped ({a.ProcessFailedKind}).");
            if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) core.Reload();
        };
        core.Navigate(_server.Address);
    }

    /// <summary>Tells the page to pause its background while the window is hidden or not in use.</summary>
    private void TellPage()
    {
        if (IsDisposed || _view.CoreWebView2 is not { } core) return;
        var active = WindowState != FormWindowState.Minimized && ActiveForm == this;
        try { core.PostWebMessageAsJson(active ? "{\"active\":true}" : "{\"active\":false}"); }
        catch (InvalidOperationException) { }
        catch (COMException) { }
    }

    public void ComeForward()
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            if (WindowState == FormWindowState.Minimized) ShowWindow(Handle, 9 /* restore */);
            Activate();
            SetForegroundWindow(Handle);
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_services.Jobs.Busy && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            MessageBox.Show(this, "KernelTweak is still working. Stopping now could leave a change half done.\n\nThe window can be closed as soon as it finishes.", "KernelTweak", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        base.OnFormClosing(e);
    }

    /// <summary>Closes the browser part and waits until its processes are gone.</summary>
    public void CloseBrowser()
    {
        var gone = new ManualResetEventSlim();
        uint pid = 0;
        try
        {
            pid = _view.CoreWebView2?.BrowserProcessId ?? 0;
            if (_environment is not null) _environment.BrowserProcessExited += (_, _) => gone.Set();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
        _view.Dispose();
        if (pid == 0) return;
        // The exit event arrives through the message queue, so keep it moving.
        for (var i = 0; i < 60 && !gone.IsSet; i++) { Application.DoEvents(); Thread.Sleep(50); }
        if (gone.IsSet) return;
        try
        {
            // Our own browser process with our own profile folder. It serves no other program.
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            p.Kill(entireProcessTree: true);
            p.WaitForExit(2000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint window, int command);
}
