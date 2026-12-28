using KernelTweak.Core;
using global::Windows.ApplicationModel;
using global::Windows.Foundation;
using global::Windows.Management.Deployment;

namespace KernelTweak.Windows;

/// <summary>Store apps through the documented PackageManager API.</summary>
public sealed class StoreApps(UserContext user) : IStoreApps
{
    public IReadOnlyList<StorePackage> List() => All(user.Sid);

    public static IReadOnlyList<StorePackage> All(string sid)
    {
        var list = new List<StorePackage>();
        foreach (var p in new PackageManager().FindPackagesForUserWithPackageTypes(sid, PackageTypes.Main))
        {
            try
            {
                var v = p.Id.Version;
                var system = p.IsFramework || p.IsResourcePackage || p.SignatureKind == PackageSignatureKind.System;
                list.Add(new(p.Id.Name, p.Id.FamilyName, p.Id.FullName, Title(p), $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}", system));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* half-removed packages throw; they cannot be handled anyway */ }
        }
        return list;
    }

    private static string Title(Package p)
    {
        try { return string.IsNullOrWhiteSpace(p.DisplayName) ? p.Id.Name : p.DisplayName; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return p.Id.Name; }
    }

    public void Remove(StorePackage app, bool block)
    {
        if (Debloat.IsProtected(app.Name) || app.Protected) throw new UserException("This app is protected.", "blocked");
        var manager = new PackageManager();
        Wait(manager.RemovePackageAsync(app.FullName, RemovalOptions.RemoveForAllUsers));
        if (!block) return;
        // Provisioned apps come back for new accounts and after big updates. Apps that were never provisioned report an error here, which is fine.
        try { Wait(manager.DeprovisionPackageForAllUsersAsync(app.FamilyName)); }
        catch (InvalidOperationException) { }
    }

    public bool TryReinstall(string familyName)
    {
        var manager = new PackageManager();
        if (!manager.FindPackages(familyName).Any()) return false;
        Wait(manager.RegisterPackageByFamilyNameAsync(familyName, null, DeploymentOptions.None, null, null));
        return manager.FindPackagesForUser(user.Sid, familyName).Any();
    }

    private static void Wait(IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> operation)
    {
        var task = operation.AsTask();
        if (!task.Wait(TimeSpan.FromMinutes(5))) throw new InvalidOperationException("Windows did not finish in five minutes.");
        var r = task.Result;
        if (r.ExtendedErrorCode is { } error) throw new InvalidOperationException(string.IsNullOrWhiteSpace(r.ErrorText) ? error.Message : r.ErrorText.ReplaceLineEndings(" "));
    }
}
