using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace KernelTweak.Windows;

/// <summary>
/// The person who is signed in to this desktop. That can differ from the account that approved the
/// administrator prompt, and per-user settings must go to the person, not to the administrator.
/// </summary>
public sealed partial class UserContext
{
    public string Sid { get; }
    public string ProfilePath { get; }
    public string LocalAppData { get; }
    public string? UserName { get; }
    public bool SameAsProcess { get; }

    public UserContext(string? sid = null)
    {
        using var me = WindowsIdentity.GetCurrent();
        var own = me.User?.Value ?? throw new InvalidOperationException("No account ID");
        Sid = sid ?? SessionUserSid() ?? own;
        SameAsProcess = Sid == own;
        ProfilePath = ProfileOf(Sid) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        LocalAppData = Folder("Local AppData") ?? Path.Combine(ProfilePath, "AppData", "Local");
        UserName = NameOf(Sid) ?? (SameAsProcess ? Environment.UserName : null);
    }

    public static string? ProfileOf(string sid)
    {
        if (!IsAccountSid(sid)) return null;
        using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{sid}");
        return key?.GetValue("ProfileImagePath") as string is { Length: > 3 } p ? Path.GetFullPath(p) : null;
    }

    /// <summary>Only real user accounts (local, domain or Entra ID), never SYSTEM or service accounts.</summary>
    public static bool IsAccountSid(string sid) =>
        (sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) || sid.StartsWith("S-1-12-1-", StringComparison.Ordinal)) &&
        sid.Length < 100 && sid.All(c => char.IsAsciiDigit(c) || c is '-' or 'S');

    private string? Folder(string name)
    {
        using var key = Registry.Users.OpenSubKey($@"{Sid}\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders");
        return key?.GetValue(name) as string is { Length: > 3 } p && Path.IsPathFullyQualified(p) ? Path.GetFullPath(p) : null;
    }

    private static string? NameOf(string sid)
    {
        try { return ((NTAccount)new SecurityIdentifier(sid).Translate(typeof(NTAccount))).Value.Split('\\').Last(); }
        catch (SystemException) { return null; }
    }

    private static string? SessionUserSid()
    {
        var session = Process.GetCurrentProcess().SessionId;
        var name = Query(session, 5);
        var domain = Query(session, 7);
        if (string.IsNullOrEmpty(name)) return null;
        try { return new NTAccount(domain ?? "", name).Translate(typeof(SecurityIdentifier)).Value; }
        catch (SystemException) { return null; }
    }

    private static string? Query(int session, int what)
    {
        if (!WTSQuerySessionInformationW(0, session, what, out var buffer, out _)) return null;
        try { return Marshal.PtrToStringUni(buffer); } finally { WTSFreeMemory(buffer); }
    }

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(nint server, int session, int info, out nint buffer, out uint bytes);
    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(nint memory);
}
