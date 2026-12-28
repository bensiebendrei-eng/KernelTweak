namespace KernelTweak.Core;

public sealed class AppRule
{
    /// <summary>Package name, or a pattern with *.</summary>
    public required string Match { get; init; }
    public required string Name { get; init; }
    /// <summary>"safe", "optional" or "risky".</summary>
    public required string Group { get; init; }
    public required string About { get; init; }
}

public sealed class AppRules
{
    public AppRule[] Apps { get; init; } = [];
}

public sealed record StorePackage(string Name, string FamilyName, string FullName, string DisplayName, string Version, bool Protected);
public sealed record AppEntry(string Id, string Name, string Group, string About, string Version);

public interface IStoreApps
{
    IReadOnlyList<StorePackage> List();
    /// <summary>Removes an app for everyone on this PC. With block, Windows also stops adding it to new accounts.</summary>
    void Remove(StorePackage app, bool block);
    /// <summary>Installs again from files Windows still has. Returns false when the Store is needed.</summary>
    bool TryReinstall(string familyName);
}

/// <summary>Decides what may be removed. The protected list is code, not data, so no file can weaken it.</summary>
public sealed class Debloat(AppRules rules, IStoreApps apps, BackupStore backups, JsonState<RemovedApps> removed, ISystemProbe probe, AppLog log)
{
    private static readonly string[] ProtectedNames =
    [
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.Winget.Source",
        "Microsoft.Services.Store.Engagement", "Microsoft.WindowsTerminal", "Microsoft.Win32WebViewHost", "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl",
        "Microsoft.LockApp", "Microsoft.CredDialogHost", "Microsoft.BioEnrollment", "Microsoft.ECApp", "Microsoft.AsyncTextService"
    ];
    private static readonly string[] ProtectedPrefixes =
    [
        "Microsoft.VCLibs", "Microsoft.NET.", "Microsoft.UI.Xaml", "Microsoft.WindowsAppRuntime", "MicrosoftCorporationII.WinAppRuntime", "Microsoft.WinAppRuntime",
        "Microsoft.DirectX", "Microsoft.MicrosoftEdge", "Microsoft.WebView2", "Microsoft.Windows.", "Windows.", "MicrosoftWindows.", "Microsoft.LanguageExperiencePack",
        "Microsoft.HEIFImageExtension", "Microsoft.HEVCVideoExtension", "Microsoft.VP9VideoExtensions", "Microsoft.AV1VideoExtension", "Microsoft.WebMediaExtensions",
        "Microsoft.WebpImageExtension", "Microsoft.RawImageExtension", "Microsoft.MPEG2VideoExtension", "Microsoft.AVCEncoderVideoExtension"
    ];
    // Widgets shares a prefix with Windows itself but is a normal, removable Store app.
    private static readonly string[] Removable = ["MicrosoftWindows.Client.WebExperience", "MicrosoftWindows.CrossDevice", "Microsoft.Windows.DevHome", "Microsoft.Windows.Ai.Copilot.Provider", "Microsoft.Windows.Photos"];

    public static bool IsProtected(string name) =>
        !Removable.Contains(name, StringComparer.OrdinalIgnoreCase) &&
        (ProtectedNames.Contains(name, StringComparer.OrdinalIgnoreCase) || ProtectedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)));

    private AppRule? RuleFor(string name) =>
        rules.Apps.FirstOrDefault(r => r.Match.Equals(name, StringComparison.OrdinalIgnoreCase)) ??
        rules.Apps.FirstOrDefault(r => r.Match.Contains('*') && System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(r.Match, name, ignoreCase: true));

    public List<AppEntry> List() => Candidates().Select(p =>
    {
        var rule = RuleFor(p.Name);
        return new AppEntry(p.FamilyName, rule?.Name ?? p.DisplayName, rule?.Group ?? "optional",
            rule?.About ?? "Installed from the Store. Removing it also deletes the data it keeps on this PC.", p.Version);
    }).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    private List<StorePackage> Candidates() =>
        apps.List().Where(p => !p.Protected && !IsProtected(p.Name)).DistinctBy(p => p.FamilyName, StringComparer.OrdinalIgnoreCase).ToList();

    public object Remove(IReadOnlyCollection<string> ids, bool block, string restorePoint, IProgressSink progress)
    {
        if (probe.Get().Managed) throw new UserException("This PC is managed by a company or school. Ask your administrator.", "blocked");
        var all = Candidates().ToDictionary(p => p.FamilyName, StringComparer.OrdinalIgnoreCase);
        var chosen = ids.Distinct(StringComparer.OrdinalIgnoreCase).Select(id => all.GetValueOrDefault(id) ?? throw new UserException("An app in the selection is protected or no longer installed.", "unknown-app")).ToList();
        if (chosen.Count == 0) throw new UserException("Choose at least one app.", "nothing");
        string Title(StorePackage p) => RuleFor(p.Name)?.Name ?? p.DisplayName;

        var backup = backups.Create(new BackupRequest
        {
            Kind = "apps", RestorePoint = restorePoint,
            Title = chosen.Count == 1 ? "1 app removed" : $"{chosen.Count} apps removed",
            Items = chosen.Select(Title).ToList(),
            Changes = chosen.Select(p => new BackupChange(Title(p), p.Name, "installed", "removed")).ToList()
        }, progress);

        var outcomes = new List<TweakOutcome>();
        for (var i = 0; i < chosen.Count; i++)
        {
            var app = chosen[i];
            progress.Step($"Removing {Title(app)}", 50 + 48.0 * i / chosen.Count);
            try
            {
                apps.Remove(app, block);
                if (apps.List().Any(p => p.FamilyName.Equals(app.FamilyName, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Windows still lists the app as installed.");
                removed.Update(r => { r.Apps.RemoveAll(a => a.Id == app.FamilyName); r.Apps.Add(new(app.FamilyName, Title(app), DateTimeOffset.Now)); });
                outcomes.Add(new(app.FamilyName, Title(app), "remove", true, "Removed and checked"));
                log.Info($"Removed app {app.Name}.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                outcomes.Add(new(app.FamilyName, Title(app), "remove", false, ex.Message));
                log.Error($"Removing {app.Name} failed", ex);
            }
            progress.Note($"{(outcomes[^1].Ok ? "Removed" : "Failed")}: {outcomes[^1].Name}");
        }
        var ok = outcomes.Count(o => o.Ok);
        backups.SetOutcome(backup.Id, ok == outcomes.Count ? "ok" : ok == 0 ? "failed" : "partial");
        backups.Prune();
        return new ApplyResult(backup.Id, outcomes, "none", false);
    }

    /// <summary>Apps this program removed that are still gone.</summary>
    public List<RemovedApp> Removed()
    {
        var here = apps.List().Select(p => p.FamilyName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return removed.Value.Apps.Where(a => !here.Contains(a.Id)).OrderByDescending(a => a.When).ToList();
    }

    /// <summary>Returns "installed", or "store" when the user has to finish in the Microsoft Store.</summary>
    public string Reinstall(string id, IDesktopShell shell)
    {
        var app = removed.Value.Apps.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? throw new UserException("Unknown app.", "unknown-app");
        try { if (apps.TryReinstall(app.Id)) { log.Info($"Reinstalled {app.Id}."); return "installed"; } }
        catch (Exception ex) when (ex is not OutOfMemoryException) { log.Error($"Local reinstall of {app.Id} failed", ex); }
        shell.Open("ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(app.Id));
        return "store";
    }
}

public sealed record RemovedApp(string Id, string Name, DateTimeOffset When);
public sealed class RemovedApps { public List<RemovedApp> Apps { get; init; } = []; }

/// <summary>Things that need the signed-in person's desktop.</summary>
public interface IDesktopShell
{
    /// <summary>Opens a ms-settings, Store or fixed Microsoft address chosen by the app itself, never by the page.</summary>
    void Open(string uri);
    /// <summary>Starts a program as the signed-in person without administrator rights.</summary>
    void RunAsUser(string exe, string arguments);
    string? PickFolder(string title);
    string? PickSaveFile(string title, string suggestedName, string filter);
    string? PickOpenFile(string title, string filter);
}

public sealed record EdgeStatus(bool Installed, bool UninstallSupported, string Reason, bool OtherBrowser);
public sealed record OneDriveStatus(bool Installed, int NotSynced, string[] Examples, bool FoldersRedirected, bool CheckComplete, bool CanReinstall);

public interface IInboxApps
{
    EdgeStatus Edge();
    OneDriveStatus OneDrive();
    void UninstallOneDrive(IProgressSink progress);
    void ReinstallOneDrive();
}
