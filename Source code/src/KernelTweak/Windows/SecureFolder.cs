using System.Security.AccessControl;
using System.Security.Principal;
using KernelTweak.Core;

namespace KernelTweak.Windows;

/// <summary>
/// A folder that only administrators and SYSTEM can open. Everything the elevated app trusts lives here:
/// saved originals, recovery scripts, the scheduled copy of the program and the WebView2 profile.
/// </summary>
public static class SecureFolder
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    private static DirectorySecurity Rules()
    {
        var s = new DirectorySecurity();
        s.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        s.SetOwner(Admins);
        foreach (var sid in new[] { Admins, LocalSystem })
            s.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return s;
    }

    public static void Ensure(string path)
    {
        var dir = new DirectoryInfo(path);
        // Anyone may create folders in ProgramData. If somebody else made ours, do not trust what is inside.
        if (dir.Exists && !IsTrusted(dir))
        {
            var aside = $"{path}.untrusted-{Guid.NewGuid():N}";
            Directory.Move(path, aside);
            dir.Refresh();
        }
        if (!dir.Exists) dir.Create(Rules());
        dir.Refresh();
        if (!IsTrusted(dir)) throw new UserException("The KernelTweak data folder could not be protected, so the app cannot start safely.", "folder");
    }

    internal static bool IsTrusted(DirectoryInfo dir)
    {
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        var s = dir.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        if (s.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || (owner != Admins && owner != LocalSystem)) return false;
        return s.AreAccessRulesProtected && s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .All(r => r.AccessControlType == AccessControlType.Deny || r.IdentityReference == Admins || r.IdentityReference == LocalSystem);
    }
}
