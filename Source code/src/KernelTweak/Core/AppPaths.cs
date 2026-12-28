namespace KernelTweak.Core;

/// <summary>
/// Every folder the app writes to. Real runs use %ProgramData%\KernelTweak, simulation uses a temp folder.
/// The browser profile is the exception: Windows starts the browser part with the normal rights of the
/// signed-in person, even when the app is elevated, so it cannot open a folder that is only for administrators.
/// </summary>
public sealed class AppPaths
{
    public string Root { get; }
    public bool Secured { get; }
    public string Backups => Path.Combine(Root, "Backups");
    public string Recovery => Path.Combine(Root, "Recovery");
    public string Logs => Path.Combine(Root, "Logs");
    public string Bin => Path.Combine(Root, "Bin");
    public string Runtime => Path.Combine(Root, "Runtime");
    public string WebView { get; }
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string LedgerFile => Path.Combine(Root, "ledger.json");

    private AppPaths(string root, bool secured, string webView) { Root = root; Secured = secured; WebView = webView; }

    /// <param name="localAppData">The signed-in person's folder, which can belong to someone else than the administrator who approved the start.</param>
    public static AppPaths ForMachine(string localAppData) =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KernelTweak"), true, BrowserProfile(localAppData, "WebView"));

    public static AppPaths ForFolder(string root, string? webView = null) => new(root, false, webView ?? Path.Combine(root, "WebView"));

    public static string BrowserProfile(string localAppData, string name) => Path.Combine(localAppData, "KernelTweak", name);

    public void Create()
    {
        if (Secured) Windows.SecureFolder.Ensure(Root);
        foreach (var dir in new[] { Root, Backups, Recovery, Logs, Runtime }) Directory.CreateDirectory(dir);
    }
}

public static class SafeFile
{
    /// <summary>Writes to a temp file, flushes it to disk, then swaps it in, so a crash never leaves half a file.</summary>
    public static void WriteAtomic(string path, byte[] content)
    {
        var temp = path + ".new";
        using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            f.Write(content);
            f.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    public static void WriteAtomic(string path, string content) => WriteAtomic(path, new System.Text.UTF8Encoding(false).GetBytes(content));
}
