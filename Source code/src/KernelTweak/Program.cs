using System.Security.Principal;
using KernelTweak.App;
using KernelTweak.Cleaner;
using KernelTweak.Core;
using KernelTweak.Server;
using KernelTweak.Simulation;
using KernelTweak.Windows;

namespace KernelTweak;

internal static class Program
{
    // Any program can set these for the signed-in person. An elevated app must not obey them.
    private static readonly string[] UnsafeVariables =
    [
        "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", "WEBVIEW2_USER_DATA_FOLDER", "WEBVIEW2_RELEASE_CHANNEL_PREFERENCE", "WEBVIEW2_RELEASE_CHANNELS",
        "WEBVIEW2_CHANNEL_SEARCH_KIND", "WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER", "WEBVIEW2_WAIT_FOR_SCRIPT_DEBUGGER", "ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", "ASPNETCORE_URLS", "DOTNET_STARTUP_HOOKS"
    ];

    [STAThread]
    private static int Main(string[] args)
    {
        foreach (var v in UnsafeVariables) Environment.SetEnvironmentVariable(v, null);
        Environment.CurrentDirectory = SystemTool.System32;
        if (args is [ScheduleXml.Argument, var sid]) return CleanOnSchedule(sid);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var simulate = args is ["--simulate"];
        if (args.Length > 0 && !simulate) return Problem("Unknown option", "KernelTweak accepts only --simulate, which shows the app on a pretend PC and changes nothing.");
        if (!simulate && !Elevated()) return Problem("Administrator rights are missing", "KernelTweak changes system settings. Start it again and approve the Windows prompt.");

        using var instance = new SingleInstance(simulate);
        if (!instance.First) { instance.ShowOther(); return 0; }

        string? temp = null;
        try
        {
            MainWindow? window = null;
            var dialogs = new DesktopShell(() => window);
            AppServices services;
            if (simulate)
            {
                // With administrator rights even the pretend PC stays out of the temp folder, because other programs can write there.
                var elevated = Elevated();
                temp = Path.Combine(elevated ? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) : Path.GetTempPath(), $"KernelTweak simulation {Guid.NewGuid():N}");
                if (elevated) SecureFolder.Ensure(temp);
                services = Composition.ForSimulation(new SimulatedPc { Delay = 120 }, AppPaths.ForFolder(Path.Combine(temp, "Data"), elevated ? AppPaths.BrowserProfile(new UserContext().LocalAppData, "WebView simulation") : null), SimulatedPc.CreateFiles(Path.Combine(temp, "PC")), new SimulatedShell(dialogs));
            }
            else services = Composition.ForWindows(new UserContext(), () => window);

            services.Log.Info($"KernelTweak {AppInfo.Version} started{(simulate ? " in simulation" : "")}.");
            _ = services.Startup.Begin(); // Runs while the window opens.
            WebViewRuntime.PrepareLoader(services.Paths);
            if (!WebViewRuntime.Installed() && !WebViewRuntime.OfferInstall(services.Paths, services.Log)) return 1;
            if (services.Scheduler is CleanerScheduler scheduler) Task.Run(() => Quietly(scheduler.RefreshProgram, services.Log));

            var server = Task.Run(() => LocalServer.StartAsync(new Api(services), services.Log)).GetAwaiter().GetResult();
            try
            {
                window = new MainWindow(server, services);
                instance.OnShow(window.ComeForward);
                Application.Run(window);
                window.CloseBrowser();
            }
            finally { Task.Run(async () => await server.DisposeAsync()).GetAwaiter().GetResult(); }
            services.Log.Info("Closed.");
            return 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Problem("KernelTweak could not start", ex.Message);
        }
        finally
        {
            if (temp is not null) { WebViewRuntime.ReleaseLoader(); RemoveSimulation(temp); }
        }
    }

    private static int CleanOnSchedule(string sid)
    {
        if (!Elevated() || !UserContext.IsAccountSid(sid) || UserContext.ProfileOf(sid) is null) return 2;
        var (engine, settings, log) = Composition.ForScheduledCleaner(new UserContext(sid));
        try
        {
            var saved = settings.Value.CleanerTargets;
            var ids = engine.Targets.Where(t => saved.Length > 0 ? saved.Contains(t.Id) : t.Default).Select(t => t.Id).ToArray();
            log.Info("Scheduled cleaning started.");
            engine.Run(engine.Preview(ids, new Silent()), new Silent());
            return 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.Error("Scheduled cleaning failed", ex);
            return 1;
        }
    }

    private sealed class Silent : IProgressSink { public void Step(string text, double percent) { } public void Note(string text) { } }

    private static void Quietly(Action work, AppLog log)
    {
        try { work(); } catch (Exception ex) when (ex is not OutOfMemoryException) { log.Error("Updating the scheduled copy failed", ex); }
    }

    private static bool Elevated()
    {
        using var me = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static int Problem(string heading, string text)
    {
        TaskDialog.ShowDialog(new TaskDialogPage { Caption = "KernelTweak", Heading = heading, Text = text, Icon = TaskDialogIcon.Warning, Buttons = { TaskDialogButton.Close } });
        return 1;
    }

    private static void RemoveSimulation(string folder)
    {
        for (var i = 0; i < 10; i++)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); return; }
            catch (IOException) { Thread.Sleep(200); }
            catch (UnauthorizedAccessException) { Thread.Sleep(200); }
        }
    }
}
