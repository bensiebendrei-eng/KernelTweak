using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using KernelTweak.Cleaner;
using KernelTweak.Core;
using Microsoft.AspNetCore.Http;

namespace KernelTweak.Server;

public sealed class AppServices
{
    public required bool Simulated { get; init; }
    public required AppPaths Paths { get; init; }
    public required AppLog Log { get; init; }
    public required Catalog Catalog { get; init; }
    public required ISystemProbe Probe { get; init; }
    public required Planner Planner { get; init; }
    public required ApplyEngine Engine { get; init; }
    public required BackupStore Backups { get; init; }
    public required IBackupSource BackupSource { get; init; }
    public required RecoveryWriter Recovery { get; init; }
    public required JsonState<LedgerData> Ledger { get; init; }
    public required JsonState<AppSettings> Settings { get; init; }
    public required CleanerEngine Cleaner { get; init; }
    public required ICleanerScheduler Scheduler { get; init; }
    public required Debloat Debloat { get; init; }
    public required IInboxApps Inbox { get; init; }
    public required IDesktopShell Shell { get; init; }
    public required JobRunner Jobs { get; init; }
    public required Startup Startup { get; init; }
}

/// <summary>Every request the page can make. Inputs are known IDs and simple options, never paths or commands.</summary>
public sealed class Api(AppServices s)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };
    private readonly Lock _gate = new();
    private Plan? _plan;
    private CleanPlan? _clean;

    // Request bodies. Unknown, missing and empty fields are refused.
    private sealed record PlanRequest(string[] Enable, string[] Disable);
    private sealed record ApplyRequest(string PlanId, string RestorePoint, string[] ConfirmedExtreme, bool SuspendBitLocker, bool RecoveryKeySaved);
    private sealed record IdsRequest(string[] Ids);
    private sealed record RemoveAppsRequest(string[] Ids, bool Block, string RestorePoint);
    private sealed record IdRequest(string Id);
    private sealed record OneDriveRequest(bool Confirmed, string RestorePoint);
    private sealed record ScheduleRequest(bool Enabled, string Frequency, int DelayMinutes, int Hour, int Weekday);
    private sealed record SettingsRequest(bool? WelcomeAccepted = null, bool? ExtremeUnlocked = null, bool? BackgroundMotion = null, bool? FullBackups = null);
    private sealed record Empty;

    public async Task Handle(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "/";
        if (!path.StartsWith("/api/", StringComparison.Ordinal)) { await Asset(ctx, path); return; }
        try
        {
            var result = await Route(ctx, path[5..], HttpMethods.IsPost(ctx.Request.Method));
            if (result is NotFound) { ctx.Response.StatusCode = 404; return; }
            await ctx.Response.WriteAsJsonAsync(result, Json);
        }
        catch (UserException ex) { await Error(ctx, 400, ex.Message, ex.Code); }
        catch (JsonException) { await Error(ctx, 400, "The request was not understood.", "bad-request"); }
        catch (BadHttpRequestException) { await Error(ctx, 400, "The request was not understood.", "bad-request"); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            s.Log.Error($"{path} failed", ex);
            await Error(ctx, 500, ex.Message, "failed");
        }
    }

    private static Task Error(HttpContext ctx, int status, string message, string code)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new { error = message, code }, Json);
    }

    private sealed record NotFound;
    private static readonly object Ok = new { ok = true };

    private static async Task<T> Body<T>(HttpContext ctx)
    {
        var body = await JsonSerializer.DeserializeAsync<T>(ctx.Request.Body, Json, ctx.RequestAborted) ?? throw new JsonException();
        string?[] ids = body switch { PlanRequest p => [.. p.Enable, .. p.Disable], ApplyRequest a => a.ConfirmedExtreme, IdsRequest i => i.Ids, RemoveAppsRequest a => a.Ids, _ => [] };
        return ids.Contains(null) ? throw new JsonException() : body;
    }

    private async Task<object> Route(HttpContext ctx, string path, bool post)
    {
        // Reading can take a moment, so it stays off the server's threads.
        Task<object> Read(Func<object> work) => Task.Run(work);
        if (!post)
            return path switch
            {
                "start" => s.Startup.View(),
                "home" => await Read(Home),
                "tweaks" => await Read(Tweaks),
                "backups" => await Read(() => new { backups = s.Backups.List(), applied = s.Ledger.Value.Applied.Count, folder = s.Paths.Backups, fullBackups = s.Settings.Value.FullBackups, recovery = RecoveryView() }),
                "apps" => await Read(() => new { apps = s.Debloat.List(), removed = s.Debloat.Removed(), protection = s.Backups.RestorePoints, managed = s.Probe.Get().Managed }),
                "inbox" => await Read(() => new { edge = s.Inbox.Edge(), oneDrive = s.Inbox.OneDrive() }),
                "cleaner" => await Read(CleanerView),
                "logs" => await Read(() => new { lines = s.Log.Tail(200) }),
                "disclaimer" => new { text = Document("docs/DISCLAIMER.md") },
                "licenses" => new { text = "# KernelTweak\n\n" + Document("docs/LICENSE.txt") + "\n\n" + Document("docs/THIRD-PARTY-NOTICES.md") },
                _ when path.StartsWith("jobs/", StringComparison.Ordinal) => s.Jobs.Find(path[5..])?.View() ?? new NotFound(),
                _ => new NotFound()
            };

        switch (path)
        {
            case "plan":
            {
                var r = await Body<PlanRequest>(ctx);
                NotBusy();
                var plan = await Task.Run(() => s.Planner.Build(r.Enable, r.Disable));
                lock (_gate) _plan = plan;
                return PlanView(plan);
            }
            case "apply":
            {
                var r = await Body<ApplyRequest>(ctx);
                Plan plan;
                lock (_gate) plan = _plan is { } p && p.Id == r.PlanId && p.Created > DateTimeOffset.UtcNow.AddMinutes(-30) ? p : throw new UserException("This review is out of date. Review the changes again.", "plan-stale");
                var job = s.Jobs.Start("apply", sink => s.Engine.Apply(plan, new(RestoreChoice(r.RestorePoint), r.ConfirmedExtreme, r.SuspendBitLocker, r.RecoveryKeySaved), sink));
                lock (_gate) _plan = null;
                return job.View();
            }
            case "revert-all/preview": { await Body<Empty>(ctx); return new { changes = Changes((await Task.Run(s.Engine.PlanRevertAll)).Changes) }; }
            case "revert-all": { await Body<Empty>(ctx); return s.Jobs.Start("restore", s.Engine.RevertAll).View(); }
            case "backups/preview": { var r = await Body<IdRequest>(ctx); return new { changes = Changes((await Task.Run(() => s.Engine.PreviewRestore(r.Id))).Changes) }; }
            case "backups/restore": { var r = await Body<IdRequest>(ctx); return s.Jobs.Start("restore", sink => s.Engine.Restore(r.Id, sink)).View(); }
            case "backups/delete": { var r = await Body<IdRequest>(ctx); NotBusy(); s.Backups.Delete(r.Id); return Ok; }
            case "backups/export":
            {
                var r = await Body<IdRequest>(ctx);
                s.Backups.Load(r.Id);
                var folder = await Task.Run(() => s.Shell.PickFolder("Choose where to copy the backup"));
                if (folder is null) return new { ok = false };
                return new { ok = true, path = await Task.Run(() => s.Backups.CopyTo(r.Id, folder)) };
            }
            case "recovery/export":
            {
                await Body<Empty>(ctx);
                if (!File.Exists(s.Recovery.ScriptPath)) throw new UserException("There is no recovery script yet. It is created before Extreme or boot changes.", "nothing");
                var folder = await Task.Run(() => s.Shell.PickFolder("Choose where to copy the recovery files"));
                if (folder is null) return new { ok = false };
                var target = Directory.CreateDirectory(Path.Combine(folder, "KernelTweak recovery")).FullName;
                foreach (var f in Directory.EnumerateFiles(s.Paths.Recovery)) File.Copy(f, Path.Combine(target, Path.GetFileName(f)), overwrite: true);
                return new { ok = true, path = target };
            }
            case "protection/enable": { await Body<Empty>(ctx); NotBusy(); await Task.Run(s.BackupSource.EnableSystemProtection); return Ok; }
            case "presets/export":
            {
                var r = await Body<IdsRequest>(ctx);
                if (r.Ids.Length == 0) throw new UserException("Turn on at least one tweak first.", "nothing");
                var text = Presets.Export(r.Ids, s.Catalog);
                var file = await Task.Run(() => s.Shell.PickSaveFile("Save preset", "kerneltweak-preset.json", "Preset (*.json)|*.json"));
                if (file is null) return new { ok = false };
                await File.WriteAllTextAsync(file, text);
                return new { ok = true };
            }
            case "presets/import":
            {
                await Body<Empty>(ctx);
                var file = await Task.Run(() => s.Shell.PickOpenFile("Open preset", "Preset (*.json)|*.json"));
                if (file is null) return new { ok = false };
                if (new FileInfo(file).Length > Presets.MaxBytes) throw new UserException("That file is too large to be a preset.", "bad-preset");
                var import = Presets.Import(await File.ReadAllBytesAsync(file), s.Catalog, t => Compatibility.Blocked(t, s.Probe.Get()), s.Settings.Value.ExtremeUnlocked);
                return new { ok = true, accepted = import.Accepted, unavailable = import.Unavailable, unknown = import.Unknown, extreme = import.Extreme };
            }
            case "apps/remove": { var r = await Body<RemoveAppsRequest>(ctx); return s.Jobs.Start("apps", sink => s.Debloat.Remove(r.Ids, r.Block, RestoreChoice(r.RestorePoint), sink)).View(); }
            case "apps/reinstall": { var r = await Body<IdRequest>(ctx); NotBusy(); return new { how = await Task.Run(() => s.Debloat.Reinstall(r.Id, s.Shell)) }; }
            case "edge/uninstall":
            {
                await Body<Empty>(ctx);
                var edge = s.Inbox.Edge();
                if (!edge.UninstallSupported) throw new UserException(edge.Reason, "blocked");
                s.Shell.Open("ms-settings:appsfeatures");
                return Ok;
            }
            case "edge/reinstall": { await Body<Empty>(ctx); s.Shell.Open("https://www.microsoft.com/edge/download"); return Ok; }
            case "onedrive/uninstall": { var r = await Body<OneDriveRequest>(ctx); return s.Jobs.Start("apps", sink => RemoveOneDrive(r, sink)).View(); }
            case "onedrive/reinstall": { await Body<Empty>(ctx); s.Inbox.ReinstallOneDrive(); return Ok; }
            case "bitlocker/key": { await Body<Empty>(ctx); s.Shell.Open("https://account.microsoft.com/devices/recoverykey"); return Ok; }
            case "cleaner/preview":
            {
                var r = await Body<IdsRequest>(ctx);
                s.Settings.Save(s.Settings.Value with { CleanerTargets = KnownTargets(r.Ids) });
                return s.Jobs.Start("preview", sink =>
                {
                    var plan = s.Cleaner.Preview(r.Ids, sink);
                    lock (_gate) _clean = plan;
                    return CleanView(plan);
                }).View();
            }
            case "cleaner/run":
            {
                var r = await Body<IdRequest>(ctx);
                CleanPlan plan;
                lock (_gate) plan = _clean is { } c && c.Id == r.Id && c.Created > DateTimeOffset.UtcNow.AddMinutes(-30) ? c : throw new UserException("This preview is out of date. Look again before cleaning.", "plan-stale");
                var job = s.Jobs.Start("clean", sink => s.Cleaner.Run(plan, sink));
                lock (_gate) _clean = null;
                return job.View();
            }
            case "cleaner/schedule":
            {
                var r = await Body<ScheduleRequest>(ctx);
                NotBusy();
                await Task.Run(() =>
                {
                    if (r.Enabled) s.Scheduler.Enable(new ScheduleOptions(r.Frequency, r.DelayMinutes, r.Hour, r.Weekday).Checked());
                    else s.Scheduler.Disable();
                });
                return await Task.Run(CleanerView);
            }
            case "settings":
            {
                var r = await Body<SettingsRequest>(ctx);
                var v = s.Settings.Value;
                s.Settings.Save(v with { WelcomeAccepted = r.WelcomeAccepted ?? v.WelcomeAccepted, ExtremeUnlocked = r.ExtremeUnlocked ?? v.ExtremeUnlocked, BackgroundMotion = r.BackgroundMotion ?? v.BackgroundMotion, FullBackups = r.FullBackups ?? v.FullBackups });
                if (r.ExtremeUnlocked is { } e) s.Log.Info($"Extreme tweaks {(e ? "unlocked" : "locked")}.");
                if (r.FullBackups is { } b) s.Log.Info($"Full backups turned {(b ? "on" : "off")}.");
                return SettingsView();
            }
            case "logs/export":
            {
                await Body<Empty>(ctx);
                var file = await Task.Run(() => s.Shell.PickSaveFile("Save log", "kerneltweak-log.txt", "Text (*.txt)|*.txt"));
                if (file is null) return new { ok = false };
                await File.WriteAllTextAsync(file, s.Log.Export());
                return new { ok = true };
            }
            default: return new NotFound();
        }
    }

    private void NotBusy()
    {
        if (s.Jobs.Busy) throw new UserException("Something is still running. Wait until it finishes.", "busy");
    }

    private static string RestoreChoice(string value) => value is "create" or "skip" ? value : throw new JsonException();
    private string[] KnownTargets(string[] ids) => s.Cleaner.Targets.Select(t => t.Id).Where(ids.Contains).ToArray();
    private object SettingsView() { var v = s.Settings.Value; return new { v.WelcomeAccepted, v.ExtremeUnlocked, v.BackgroundMotion, v.FullBackups }; }

    private object RemoveOneDrive(OneDriveRequest r, IProgressSink sink)
    {
        if (s.Probe.Get().Managed) throw new UserException("This PC is managed by a company or school. Ask your administrator.", "blocked");
        sink.Step("Looking for files that are not synced", 2);
        var state = s.Inbox.OneDrive();
        if (state.FoldersRedirected) throw new UserException("OneDrive holds your Desktop, Documents or Pictures folder. Turn off folder backup in OneDrive first, so those files stay on this PC.", "redirected");
        if ((state.NotSynced > 0 || !state.CheckComplete) && !r.Confirmed) throw new UserException("Some files are not in the cloud yet.", "not-synced");
        var backup = s.Backups.Create(new BackupRequest { Kind = "apps", Title = "OneDrive removed", Items = ["OneDrive"], Changes = [new("OneDrive", "OneDrive", "installed", "removed")], RestorePoint = RestoreChoice(r.RestorePoint) }, sink);
        try { s.Inbox.UninstallOneDrive(sink); s.Backups.SetOutcome(backup.Id, "ok"); }
        catch { s.Backups.SetOutcome(backup.Id, "failed"); throw; }
        s.Backups.Prune();
        return new ApplyResult(backup.Id, [new("onedrive", "OneDrive", "remove", true, "Removed and checked")], "none", false);
    }

    private object Home()
    {
        var i = s.Probe.Get();
        var ledger = s.Ledger.Value;
        var last = s.Backups.List().FirstOrDefault();
        return new
        {
            version = AppInfo.Version,
            simulated = s.Simulated,
            system = new
            {
                windows = i.WindowsName, i.DisplayVersion, i.Build, i.Revision, i.Edition, cpu = i.CpuName, i.Gpus, i.RamGb, i.Laptop, i.Managed, i.ManagedReason,
                i.BitLocker, i.SecureBoot, i.MemoryIntegrityRunning
            },
            lastBackup = last is null ? null : new { last.Id, last.CreatedAt, last.Title },
            applied = ledger.Applied.Count,
            restartNeeded = ledger.RestartNeededSince > i.BootTime,
            signOutNeeded = ledger.SignOutNeededSince > SignedInSince(i.BootTime),
            settings = SettingsView(),
            protection = s.Backups.RestorePoints,
            busy = s.Jobs.Busy
        };
    }

    /// <summary>Explorer starts again with every sign-in, so its start time tells when the last one was.</summary>
    private static DateTimeOffset SignedInSince(DateTimeOffset fallback)
    {
        var session = Process.GetCurrentProcess().SessionId;
        var start = fallback;
        foreach (var p in Process.GetProcessesByName("explorer"))
            using (p)
                try { if (p.SessionId == session && p.StartTime > start) start = p.StartTime; }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return start;
    }

    private object Tweaks()
    {
        if (!s.Jobs.Busy) s.Engine.Tidy();
        return new
        {
            categories = s.Catalog.Categories,
            presets = s.Catalog.Presets.Select(p => new { p.Id, p.Name, p.Description, tweaks = s.Catalog.InPreset(p.Id).Select(t => t.Id) }),
            tweaks = s.Catalog.Tweaks.Select(t =>
            {
                var state = s.Planner.StateOf(t);
                return new
                {
                    t.Id, t.Category, t.Name, t.Risk, t.Evidence, t.Description, t.Benefit, t.Breaks, t.Restart, t.Warnings,
                    state.Status, blocked = state.BlockedReason, state.Applied, canTurnOff = state.Applied || t.Actions.All(a => a.Default is not null)
                };
            }).ToList(),
            extremeUnlocked = s.Settings.Value.ExtremeUnlocked
        };
    }

    private object PlanView(Plan p) => new
    {
        p.Id, changes = Changes(p.Changes), p.Extreme, p.Restart, touchesBoot = p.TouchesBoot, needsRecovery = p.TouchesBoot || p.Extreme.Count > 0,
        bitLocker = s.Probe.Get().BitLocker, protection = s.Backups.RestorePoints, recovery = RecoveryView()
    };

    private static object Changes(List<PlannedChange> changes) => changes.Select(c => new
    {
        c.TweakId, tweak = c.TweakName, c.Risk, c.Direction, setting = c.Address.Display, from = c.Before.Display, to = c.After.Display, c.ChangedElsewhere
    }).ToList();

    private object RecoveryView() => new { exists = File.Exists(s.Recovery.ScriptPath), path = s.Recovery.ScriptPath };

    private object CleanerView()
    {
        var saved = s.Settings.Value.CleanerTargets;
        var schedule = s.Scheduler.State;
        return new
        {
            targets = s.Cleaner.Targets.Select(t => new { t.Id, t.Name, t.About, t.Group, selected = saved.Length > 0 ? saved.Contains(t.Id) : t.Default, services = t.StopServices }),
            schedule = new { schedule.Enabled, schedule.Options }
        };
    }

    private static object CleanView(CleanPlan plan) => new
    {
        plan.Id,
        bytes = plan.Targets.Sum(t => t.Bytes), size = CleanerEngine.Size(plan.Targets.Sum(t => t.Bytes)), count = plan.Targets.Sum(t => t.Count),
        targets = plan.Targets.Select(t => new
        {
            t.Id, t.Name, size = CleanerEngine.Size(t.Bytes), t.Count, t.Skipped, t.Services,
            folders = t.Roots.Select(r => new { path = r.Folder, count = r.Files.Count, size = CleanerEngine.Size(r.Files.Sum(f => f.Size)) }),
            files = t.Roots.SelectMany(r => r.Files).OrderByDescending(f => f.Size).Take(200).Select(f => new { path = f.Path, size = CleanerEngine.Size(f.Size) })
        })
    };

    // ---- Embedded files ----

    private static readonly Assembly Self = typeof(Api).Assembly;
    private static readonly Dictionary<string, string> Files = Self.GetManifestResourceNames().Where(n => n.StartsWith("www/", StringComparison.Ordinal)).ToDictionary(n => "/" + n[4..], n => n, StringComparer.Ordinal);

    private static string Document(string name)
    {
        using var r = new StreamReader(Self.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing {name}"));
        return r.ReadToEnd();
    }

    private static async Task Asset(HttpContext ctx, string path)
    {
        if (path == "/") path = "/index.html";
        if (!HttpMethods.IsGet(ctx.Request.Method) || !Files.TryGetValue(path, out var resource)) { ctx.Response.StatusCode = 404; return; }
        ctx.Response.ContentType = Path.GetExtension(path) switch
        {
            ".html" => "text/html; charset=utf-8", ".css" => "text/css; charset=utf-8", ".js" => "text/javascript; charset=utf-8",
            ".woff2" => "font/woff2", ".svg" => "image/svg+xml", _ => "text/plain; charset=utf-8"
        };
        await using var stream = Self.GetManifestResourceStream(resource)!;
        ctx.Response.ContentLength = stream.Length;
        await stream.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
    }
}
