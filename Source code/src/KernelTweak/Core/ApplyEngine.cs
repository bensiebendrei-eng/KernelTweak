namespace KernelTweak.Core;

public sealed record ApplyOptions(string RestorePoint, IReadOnlyCollection<string> ConfirmedExtreme, bool SuspendBitLocker, bool RecoveryKeySaved);
public sealed record TweakOutcome(string Id, string Name, string Direction, bool Ok, string Message);
public sealed record ApplyResult(string BackupId, List<TweakOutcome> Outcomes, string Restart, bool RecoveryScript);
public sealed record RestorePreview(string Id, List<PlannedChange> Changes);

public interface IBitLocker
{
    /// <summary>"on", "off" or "unknown".</summary>
    string Status { get; }
    void SuspendForOneRestart();
}

/// <summary>The only place that changes tweak settings. Order: check, back up, verify backup, write, read back, record.</summary>
public sealed class ApplyEngine(Catalog catalog, Planner planner, SettingStores stores, BackupStore backups, RecoveryWriter recovery,
    IBitLocker bitLocker, JsonState<LedgerData> ledger, AppLog log)
{
    public ApplyResult Apply(Plan plan, ApplyOptions options, IProgressSink progress)
    {
        if (plan.Changes.Count == 0) throw new UserException("There is nothing to change.", "nothing");
        var missing = plan.Extreme.Except(options.ConfirmedExtreme).ToList();
        if (missing.Count > 0) throw new UserException($"Confirm each extreme tweak first: {string.Join(", ", missing.Select(id => catalog.Get(id).Name))}.", "confirm-extreme");

        if (plan.TouchesBoot && bitLocker.Status != "off" && !options.RecoveryKeySaved)
            throw new UserException("Save your BitLocker recovery key before changing the boot configuration.", "recovery-key");

        progress.Step("Checking that nothing changed since the review", 1);
        foreach (var c in plan.Changes)
            if (!stores.Read(c.Address).SameAs(c.Before))
                throw new UserException("A setting changed after you opened the review. Nothing was applied. Review the changes again.", "plan-stale");

        var backup = backups.Create(new BackupRequest
        {
            Kind = "apply",
            Title = Title(plan),
            Items = plan.Changes.Select(c => $"{c.TweakName}: {(c.Direction == "apply" ? "on" : "off")}").Distinct().ToList(),
            Changes = plan.Changes.Select(c => new BackupChange(c.TweakName, c.Address.Display, c.Before.Display, c.After.Display)).ToList(),
            ChangingKeys = plan.Changes.Select(c => c.Address.Key).ToHashSet(),
            RestorePoint = options.RestorePoint
        }, progress);

        var needsRecovery = plan.Extreme.Count > 0 || plan.TouchesBoot;
        if (needsRecovery)
        {
            progress.Step("Writing the recovery script", 44);
            recovery.Write(RecoveryOriginals(plan));
        }
        if (options.SuspendBitLocker && plan.TouchesBoot && bitLocker.Status != "off")
        {
            progress.Step("Pausing BitLocker for one restart", 47);
            bitLocker.SuspendForOneRestart();
        }

        var outcomes = new List<TweakOutcome>();
        var groups = plan.Changes.GroupBy(c => c.TweakId).ToList();
        for (var i = 0; i < groups.Count; i++)
        {
            var changes = groups[i].ToList();
            progress.Step($"{(changes[0].Direction == "apply" ? "Turning on" : "Turning off")}: {changes[0].TweakName}", 50 + 48.0 * i / groups.Count);
            var outcome = ApplyOne(changes, backup.Id);
            outcomes.Add(outcome);
            progress.Note($"{(outcome.Ok ? "Done" : "Failed")}: {outcome.Name}{(outcome.Ok ? "" : $" ({outcome.Message})")}");
        }

        Finish(backup.Id, outcomes, plan.Restart);
        return new(backup.Id, outcomes, outcomes.Any(o => o.Ok) ? plan.Restart : "none", needsRecovery);
    }

    private TweakOutcome ApplyOne(List<PlannedChange> changes, string backupId)
    {
        var first = changes[0];
        var turningOn = first.Direction == "apply";
        var written = new List<PlannedChange>();
        // Record the originals first. If Windows crashes halfway, they are already on disk.
        ledger.Update(l =>
        {
            foreach (var c in changes) l.Touched.TryAdd(c.Address.Key, new Baseline { Address = c.Address, Value = c.Before });
            if (!turningOn) return;
            l.Applied.TryGetValue(first.TweakId, out var old);
            var settings = changes.Select(c => new LedgerSetting
            {
                Address = c.Address,
                Original = old?.Settings.FirstOrDefault(s => s.Address == c.Address)?.Original ?? c.Before,
                Applied = c.After
            }).ToList();
            if (old is not null) settings.AddRange(old.Settings.Where(s => settings.All(n => n.Address != s.Address)));
            l.Applied[first.TweakId] = new LedgerEntry { TweakId = first.TweakId, AppliedAt = DateTimeOffset.Now, BackupId = backupId, Settings = settings };
        });
        try
        {
            foreach (var c in changes)
            {
                written.Add(c);
                stores.WriteVerified(c.Address, c.After);
                log.Info($"{first.TweakId}: {c.Address.Display}: {c.Before.Display} -> {c.After.Display}");
            }
            if (!turningOn) ledger.Update(l => l.Applied.Remove(first.TweakId));
            return new(first.TweakId, first.TweakName, first.Direction, true, turningOn ? "On and checked" : "Off and checked");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.Error($"{first.TweakId} failed", ex);
            var stuck = new List<string>();
            foreach (var c in Enumerable.Reverse(written))
            {
                try { if (!stores.Read(c.Address).SameAs(c.Before)) stores.WriteVerified(c.Address, c.Before); }
                catch (Exception undo) { log.Error($"Rollback of {c.Address.Display} failed", undo); stuck.Add(c.Address.Display); }
            }
            if (stuck.Count == 0 && turningOn)
                ledger.Update(l =>
                {
                    // Back where it started, so forget this attempt unless an earlier one is still in place.
                    if (l.Applied.TryGetValue(first.TweakId, out var e) && e.BackupId == backupId &&
                        e.Settings.All(s => stores.Read(s.Address).SameAs(s.Original))) l.Applied.Remove(first.TweakId);
                });
            var message = ex is UnauthorizedAccessException ? "Windows denied access to this setting." : ex.Message;
            return new(first.TweakId, first.TweakName, first.Direction, false,
                stuck.Count == 0 ? message + " The tweak was rolled back." : $"{message} Could not roll back: {string.Join(", ", stuck)}. Use Backups to restore.");
        }
    }

    /// <summary>What a restore would change: only settings this app has touched that differ from the backup.</summary>
    public RestorePreview PreviewRestore(string backupId)
    {
        var m = backups.Load(backupId, checkFiles: true);
        var touched = ledger.Value.Touched;
        var changes = new List<PlannedChange>();
        foreach (var s in m.Settings.Where(s => s.Value.Available && touched.ContainsKey(s.Address.Key)))
        {
            var now = stores.Read(s.Address);
            if (!now.Available || now.SameAs(s.Value)) continue;
            var owner = OwnerOf(s.Address);
            changes.Add(new PlannedChange
            {
                TweakId = owner?.Id ?? "", TweakName = owner?.Name ?? "Setting", Risk = owner?.Risk ?? Risk.Safe,
                Direction = "restore", Address = s.Address, Before = now, After = s.Value
            });
        }
        return new(backupId, changes);
    }

    public ApplyResult Restore(string backupId, IProgressSink progress)
    {
        var preview = PreviewRestore(backupId);
        if (preview.Changes.Count == 0) throw new UserException("Everything already matches this backup.", "nothing");
        return WriteBack(preview.Changes, $"Before restoring {backupId}", progress);
    }

    /// <summary>Forgets tweaks whose settings are all back at their original values, for example after a Windows reset of that setting.</summary>
    public void Tidy()
    {
        var done = ledger.Value.Applied.Values.Where(e => e.Settings.All(s => !s.Applied.SameAs(s.Original) && IsAt(s.Address, s.Original))).Select(e => e.TweakId).ToList();
        if (done.Count > 0) ledger.Update(l => done.ForEach(id => l.Applied.Remove(id)));
    }

    private bool IsAt(SettingAddress a, SettingValue v)
    {
        try { return stores.Read(a).SameAs(v); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    public Plan PlanRevertAll() => planner.Build([], ledger.Value.Applied.Keys.Where(k => catalog.Find(k) is not null).ToList());

    /// <summary>Puts back the saved original of everything that is still applied, including tweaks this version no longer knows.</summary>
    public ApplyResult RevertAll(IProgressSink progress)
    {
        var changes = new List<PlannedChange>();
        foreach (var entry in ledger.Value.Applied.Values)
        {
            var t = catalog.Find(entry.TweakId);
            foreach (var s in entry.Settings)
            {
                var now = stores.Read(s.Address);
                if (now.Available && !now.SameAs(s.Original))
                    changes.Add(new PlannedChange { TweakId = entry.TweakId, TweakName = t?.Name ?? entry.TweakId, Risk = t?.Risk ?? Risk.Safe, Direction = "undo", Address = s.Address, Before = now, After = s.Original });
            }
        }
        if (changes.Count == 0)
        {
            ledger.Update(l => l.Applied.Clear());
            throw new UserException("Nothing to revert. Every setting is already at its original value.", "nothing");
        }
        return WriteBack(changes, "Before reverting everything", progress);
    }

    private ApplyResult WriteBack(List<PlannedChange> changes, string title, IProgressSink progress)
    {
        var backup = backups.Create(new BackupRequest
        {
            Kind = "restore", Title = title, Full = false,
            Items = changes.Select(c => c.TweakName).Distinct().ToList(),
            Changes = changes.Select(c => new BackupChange(c.TweakName, c.Address.Display, c.Before.Display, c.After.Display)).ToList(),
            ChangingKeys = changes.Select(c => c.Address.Key).ToHashSet()
        }, progress);

        var outcomes = new List<TweakOutcome>();
        var groups = changes.GroupBy(c => (c.TweakId, c.TweakName)).ToList();
        for (var i = 0; i < groups.Count; i++)
        {
            progress.Step($"Restoring: {groups[i].Key.TweakName}", 45 + 50.0 * i / groups.Count);
            var errors = new List<string>();
            // Keep going after an error: getting most settings back is better than none.
            foreach (var c in groups[i])
            {
                try { stores.WriteVerified(c.Address, c.After); log.Info($"Restored {c.Address.Display}: {c.Before.Display} -> {c.After.Display}"); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { log.Error($"Restoring {c.Address.Display} failed", ex); errors.Add($"{c.Address.Display}: {ex.Message}"); }
            }
            var outcome = new TweakOutcome(groups[i].Key.TweakId, groups[i].Key.TweakName, "restore", errors.Count == 0, errors.Count == 0 ? "Restored and checked" : string.Join(" ", errors));
            outcomes.Add(outcome);
            progress.Note($"{(outcome.Ok ? "Done" : "Failed")}: {outcome.Name}");
        }
        Reconcile(backup.Id);
        var restart = changes.Select(c => catalog.Find(c.TweakId)?.Restart ?? "restart").Aggregate("none", Stronger);
        Finish(backup.Id, outcomes, restart);
        return new(backup.Id, outcomes, restart, false);
    }

    /// <summary>After a restore, makes the list of applied tweaks match what is really set.</summary>
    private void Reconcile(string backupId) => ledger.Update(l =>
    {
        foreach (var (id, e) in l.Applied.ToList())
            if (e.Settings.All(s => stores.Read(s.Address).SameAs(s.Original))) l.Applied.Remove(id);
        foreach (var t in catalog.Tweaks.Where(t => !l.Applied.ContainsKey(t.Id)))
        {
            // A restore can bring back a tweak that was turned off since. Then it needs its originals again.
            if (planner.StateOf(t).Status != "on-elsewhere") continue;
            var settings = planner.Settings(t).Where(s => l.Touched.TryGetValue(s.Address.Key, out var b) && !b.Value.SameAs(s.Value))
                .Select(s => new LedgerSetting { Address = s.Address, Original = l.Touched[s.Address.Key].Value, Applied = s.Value }).ToList();
            if (settings.Count > 0) l.Applied[t.Id] = new LedgerEntry { TweakId = t.Id, AppliedAt = DateTimeOffset.Now, BackupId = backupId, Settings = settings };
        }
    });

    private void Finish(string backupId, List<TweakOutcome> outcomes, string restart)
    {
        var ok = outcomes.Count(o => o.Ok);
        backups.SetOutcome(backupId, ok == outcomes.Count ? "ok" : ok == 0 ? "failed" : "partial");
        if (ok > 0 && restart != "none")
            ledger.Update(l => { if (restart == "restart") l.RestartNeededSince = DateTimeOffset.Now; else l.SignOutNeededSince = DateTimeOffset.Now; });
        backups.Prune();
        log.Info($"Finished: {ok} of {outcomes.Count} succeeded.");
    }

    private List<Baseline> RecoveryOriginals(Plan plan)
    {
        var all = ledger.Value.Applied.Values.SelectMany(e => e.Settings).ToDictionary(s => s.Address.Key, s => new Baseline { Address = s.Address, Value = s.Original });
        foreach (var c in plan.Changes.Where(c => c.Direction == "apply")) all.TryAdd(c.Address.Key, new Baseline { Address = c.Address, Value = c.Before });
        return all.Values.ToList();
    }

    private Tweak? OwnerOf(SettingAddress a) => catalog.Tweaks.FirstOrDefault(t => planner.Settings(t).Any(s => s.Address == a));

    private static string Stronger(string a, string b) => a == "restart" || b == "restart" ? "restart" : a == "signout" || b == "signout" ? "signout" : "none";

    private static string Title(Plan p)
    {
        var on = p.Changes.Where(c => c.Direction == "apply").Select(c => c.TweakId).Distinct().Count();
        var off = p.Changes.Where(c => c.Direction != "apply").Select(c => c.TweakId).Distinct().Count();
        string N(int n) => n == 1 ? "1 tweak" : $"{n} tweaks";
        return on > 0 && off > 0 ? $"{N(on)} on, {N(off)} off" : on > 0 ? $"{N(on)} turned on" : $"{N(off)} turned off";
    }
}
