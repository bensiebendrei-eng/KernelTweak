using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using KernelTweak.Core;
using KernelTweak.Windows;
using Microsoft.Web.WebView2.Core;

namespace KernelTweak.App;

/// <summary>Finds the WebView2 Runtime, and installs it from Microsoft when the user agrees.</summary>
public static partial class WebViewRuntime
{
    private const string Installer = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    /// <summary>
    /// The loader is unpacked into the admin-only folder. The usual temp folder can be written by any
    /// program, which could then plant its own file for an elevated process to load.
    /// </summary>
    public static void PrepareLoader(AppPaths paths)
    {
        using var stream = typeof(WebViewRuntime).Assembly.GetManifestResourceStream("native/WebView2Loader.dll") ?? throw new InvalidOperationException("The WebView2 loader is missing");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var file = Path.Combine(paths.Runtime, "WebView2Loader.dll");
        if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes)) SafeFile.WriteAtomic(file, bytes);
        CoreWebView2Environment.SetLoaderDllFolderPath(paths.Runtime);
    }

    /// <summary>Lets go of the loader file after the window is gone, so that its folder can be deleted.</summary>
    public static void ReleaseLoader()
    {
        for (var i = 0; i < 8 && GetModuleHandleW("WebView2Loader.dll") is var module && module != 0; i++) FreeLibrary(module);
    }

    public static bool Installed()
    {
        try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch (WebView2RuntimeNotFoundException) { return false; }
    }

    /// <summary>Explains the problem and offers the install. Returns true once the runtime is there.</summary>
    public static bool OfferInstall(AppPaths paths, AppLog log)
    {
        var install = new TaskDialogCommandLinkButton("Install it now", "Downloads Microsoft's installer (about 2 MB) and runs it");
        var page = new TaskDialogPage
        {
            Caption = "KernelTweak", Heading = "The WebView2 Runtime is missing",
            Text = "KernelTweak needs this free Microsoft component to show its window. Windows 11 normally includes it.\n\nThis is the only time KernelTweak uses the internet itself.",
            Icon = TaskDialogIcon.Information, Buttons = { install, TaskDialogButton.Close }, DefaultButton = install
        };
        if (TaskDialog.ShowDialog(page) != install) return false;
        try
        {
            Task.Run(() => Install(paths)).GetAwaiter().GetResult();
            if (Installed()) { log.Info("WebView2 Runtime installed."); return true; }
            throw new InvalidOperationException("The installer finished, but the runtime is still missing.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.Error("WebView2 install failed", ex);
            TaskDialog.ShowDialog(new TaskDialogPage
            {
                Caption = "KernelTweak", Heading = "The WebView2 Runtime could not be installed", Icon = TaskDialogIcon.Warning, Buttons = { TaskDialogButton.Close },
                Text = $"{ex.Message}\n\nYou can install it yourself: search the web for \"Microsoft Edge WebView2 Runtime\" and choose the page on microsoft.com. Then start KernelTweak again."
            });
            return false;
        }
    }

    private static async Task Install(AppPaths paths)
    {
        var file = Path.Combine(paths.Runtime, "MicrosoftEdgeWebview2Setup.exe");
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) })
            await File.WriteAllBytesAsync(file, await http.GetByteArrayAsync(Installer));
        try
        {
            if (!SignedByMicrosoft(file)) throw new InvalidOperationException("The downloaded file is not signed by Microsoft, so it was not started.");
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, "/silent /install") { UseShellExecute = false })!;
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            await p.WaitForExitAsync(limit.Token);
        }
        finally { File.Delete(file); }
    }

    internal static bool SignedByMicrosoft(string file)
    {
        if (!TrustedSignature(file)) return false;
#pragma warning disable SYSLIB0057 // There is no replacement that reads the signer of a program file.
        using var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
        return signer.GetNameInfo(X509NameType.SimpleName, false) == "Microsoft Corporation";
    }

    private static unsafe bool TrustedSignature(string file)
    {
        fixed (char* path = file)
        {
            var info = new TrustFile { Size = (uint)sizeof(TrustFile), Path = path };
            var data = new TrustData { Size = (uint)sizeof(TrustData), UiChoice = 2, Union = 1, File = &info, StateAction = 1, Flags = 0x80 /* also refuse certificates that were withdrawn, except the root */ };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var ok = WinVerifyTrust(-1, ref action, ref data) == 0;
            data.StateAction = 2;
            WinVerifyTrust(-1, ref action, ref data);
            return ok;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustFile { public uint Size; public char* Path; public nint Handle; public Guid* Subject; }
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustData
    {
        public uint Size; public nint Policy, Sip; public uint UiChoice, Revocation, Union; public TrustFile* File; public uint StateAction;
        public nint State; public char* Url; public uint Flags, UiContext; public nint Signature;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string name);
    [LibraryImport("kernel32.dll")]
    private static partial int FreeLibrary(nint module);
    [LibraryImport("wintrust.dll")]
    private static partial int WinVerifyTrust(nint window, ref Guid action, ref TrustData data);
}
