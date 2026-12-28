using System.Diagnostics;
using KernelTweak.Core;
using KernelTweak.Windows;

namespace KernelTweak.Cleaner;

public sealed class CleanFolder
{
    /// <summary>One of the names in <see cref="CleanerFolders"/>, never a free path.</summary>
    public required string Root { get; init; }
    /// <summary>Folder below the root. A single * matches one folder level.</summary>
    public string Path { get; init; } = "";
    public string Files { get; init; } = "*";
    public bool Recurse { get; init; } = true;
}

public sealed class CleanTarget
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string About { get; init; }
    /// <summary>"windows" or "browsers", for the page only.</summary>
    public string Group { get; init; } = "windows";
    public bool Default { get; init; }
    public int MinAgeHours { get; init; } = 24;
    /// <summary>Skip this target while one of these programs is running.</summary>
    public string[] NotWhileRunning { get; init; } = [];
    public CleanFolder[] Folders { get; init; } = [];
    /// <summary>Services to stop once. Windows starts them again when it needs them.</summary>
    public string[] StopServices { get; init; } = [];
}

public sealed class CleanTargets { public CleanTarget[] Targets { get; init; } = []; }

public sealed record CleanerFolders(string LocalAppData, string ProgramData, string Windows)
{
    public string Resolve(string root) => root switch
    {
        "LocalAppData" => LocalAppData, "ProgramData" => ProgramData, "Windows" => Windows,
        _ => throw new InvalidOperationException($"Unknown cleaner root {root}")
    };
}

public sealed record CleanFile(string Path, long Size, long WrittenTicks);
public sealed record CleanRoot(string Folder, string RealFolder, List<CleanFile> Files);
public sealed record CleanPlanTarget(string Id, string Name, long Bytes, int Count, string? Skipped, List<CleanRoot> Roots, string[] Services);

public sealed class CleanPlan
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset Created { get; } = DateTimeOffset.UtcNow;
    public required List<CleanPlanTarget> Targets { get; init; }
}

public sealed record CleanTargetResult(string Id, string Name, long Freed, int Deleted, int InUse, int Kept, string? Note);
public sealed record CleanResult(long Freed, int Deleted, int InUse, int Kept, List<CleanTargetResult> Targets);

public sealed class CleanerEngine
{
    private readonly CleanTargets _targets;
    private readonly CleanerFolders _folders;
    private readonly IServiceControl _services;
    private readonly Func<string, bool> _isRunning;
    private readonly AppLog _log;

    public CleanerEngine(CleanTargets targets, CleanerFolders folders, IServiceControl services, AppLog log, Func<string, bool>? isRunning = null)
    {
        (_targets, _folders, _services, _log) = (targets, folders, services, log);
        _isRunning = isRunning ?? (name =>
        {
            var found = Process.GetProcessesByName(name);
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        });
        foreach (var t in targets.Targets) Validate(t);
    }

    public IReadOnlyList<CleanTarget> Targets => _targets.Targets;

    // Definitions are part of the app, but a mistake in one must still not be able to reach personal files.
    private static readonly string[] Off =
        ["Login Data", "Cookies", "Web Data", "History", "Bookmarks", "Local State", "Preferences", "key4.db", "logins.json", "places.sqlite", "Credentials", "Protect", "Vault",
         "Documents", "Desktop", "Downloads", "Pictures", "Videos", "Music", "System32", "SysWOW64", "WinSxS", "Installer", "Prefetch", "SoftwareDistribution", "Backups"];

    private static void Validate(CleanTarget t)
    {
        foreach (var f in t.Folders)
        {
            var parts = f.Path.Split('\\');
            if (f.Path.Length == 0 || parts.Any(p => p is "" or "." or ".." || p.Contains(':')) || Path.IsPathRooted(f.Path) || f.Files.AsSpan().ContainsAny('\\', '/', ':'))
                throw new InvalidOperationException($"Cleaner target {t.Id} has an unsafe path");
            if (parts.Append(f.Files).Any(p => Off.Contains(p, StringComparer.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Cleaner target {t.Id} points at protected data");
        }
    }

    public CleanPlan Preview(IReadOnlyCollection<string> ids, IProgressSink progress)
    {
        var chosen = Choose(ids);
        var result = new List<CleanPlanTarget>();
        for (var i = 0; i < chosen.Count; i++)
        {
            progress.Step($"Looking at: {chosen[i].Name}", 100.0 * i / chosen.Count);
            result.Add(Scan(chosen[i]));
        }
        return new CleanPlan { Targets = result };
    }

    private List<CleanTarget> Choose(IReadOnlyCollection<string> ids)
    {
        var chosen = ids.Distinct().Select(id => _targets.Targets.FirstOrDefault(t => t.Id == id) ?? throw new UserException("Unknown cleaner item.", "unknown-target")).ToList();
        return chosen.Count > 0 ? chosen : throw new UserException("Choose at least one item to clean.", "nothing");
    }

    private CleanPlanTarget Scan(CleanTarget t)
    {
        if (t.NotWhileRunning.FirstOrDefault(_isRunning) is { } running)
            return new(t.Id, t.Name, 0, 0, $"Close {Friendly(running)} first", [], []);

        var newest = DateTime.UtcNow.AddHours(-t.MinAgeHours);
        var roots = new List<CleanRoot>();
        foreach (var f in t.Folders)
        {
            var baseFolder = _folders.Resolve(f.Root);
            foreach (var folder in Expand(baseFolder, f.Path.Split('\\')))
            {
                // Null means missing or a link. The real path must match, so a linked parent folder is skipped too.
                var real = SafeDelete.RealFolder(folder);
                var realBase = SafeDelete.RealFolder(baseFolder);
                if (real is null || realBase is null || !real.Equals(realBase + folder[baseFolder.Length..], StringComparison.OrdinalIgnoreCase)) continue;
                var files = new List<CleanFile>();
                var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = f.Recurse, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System, MatchType = MatchType.Simple };
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles(f.Files, options))
                {
                    try
                    {
                        if (file.LastWriteTimeUtc < newest && file.CreationTimeUtc < newest) files.Add(new(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks));
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                roots.Add(new(folder, real, files));
            }
        }
        return new(t.Id, t.Name, roots.Sum(r => r.Files.Sum(f => f.Size)), roots.Sum(r => r.Files.Count), null, roots, t.StopServices);
    }

    private static IEnumerable<string> Expand(string folder, ReadOnlyMemory<string> parts)
    {
        if (parts.Length == 0) return Directory.Exists(folder) ? [folder] : [];
        var rest = parts[1..];
        if (parts.Span[0] != "*") return Expand(Path.Combine(folder, parts.Span[0]), rest);
        if (!Directory.Exists(folder)) return [];
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Directory.EnumerateDirectories(folder, "*", options).SelectMany(d => Expand(d, rest));
    }

    private static string Friendly(string process) => process.ToLowerInvariant() switch
    {
        "msedge" => "Microsoft Edge", "chrome" => "Google Chrome", "firefox" => "Firefox", "brave" => "Brave", "vivaldi" => "Vivaldi", _ => process
    };

    /// <summary>Deletes exactly what the preview listed. Files that changed since then, or are in use, are kept.</summary>
    public CleanResult Run(CleanPlan plan, IProgressSink progress)
    {
        var total = Math.Max(1, plan.Targets.Sum(t => t.Count));
        var seen = 0;
        long freedAll = 0;
        var results = new List<CleanTargetResult>();
        foreach (var t in plan.Targets)
        {
            var definition = Choose([t.Id])[0];
            var skipped = t.Skipped ?? (definition.NotWhileRunning.FirstOrDefault(_isRunning) is { } running ? $"Close {Friendly(running)} first" : null);
            if (skipped is not null) { results.Add(new(t.Id, t.Name, 0, 0, 0, t.Count, skipped)); seen += t.Count; continue; }

            long freed = 0;
            int deleted = 0, inUse = 0, kept = 0;
            foreach (var root in t.Roots)
            {
                var stillThere = SafeDelete.RealFolder(root.Folder) == root.RealFolder;
                foreach (var file in root.Files)
                {
                    if (seen++ % 25 == 0) progress.Step($"{t.Name}: {Size(freedAll + freed)} freed", 100.0 * seen / total);
                    if (!stillThere || !Unchanged(file)) { kept++; continue; }
                    switch (SafeDelete.File(file.Path, root.RealFolder, file.Size))
                    {
                        case DeleteResult.Deleted: deleted++; freed += file.Size; break;
                        case DeleteResult.InUse: inUse++; break;
                        case DeleteResult.Gone: break;
                        default: kept++; break;
                    }
                }
                if (stillThere) RemoveEmptyFolders(root, definition.MinAgeHours);
            }
            string? note = null;
            if (t.Services.Length > 0) note = string.Join(", ", t.Services.Select(s => $"{s}: {_services.TryStop(s)}"));
            freedAll += freed;
            results.Add(new(t.Id, t.Name, freed, deleted, inUse, kept, note));
            progress.Note(t.Services.Length > 0 ? $"{t.Name}: {note}" : $"{t.Name}: {Size(freed)} freed, {deleted} files deleted" + (inUse > 0 ? $", {inUse} in use" : ""));
        }
        var result = new CleanResult(freedAll, results.Sum(r => r.Deleted), results.Sum(r => r.InUse), results.Sum(r => r.Kept), results);
        _log.Info($"Cleaner: {Size(result.Freed)} freed, {result.Deleted} files deleted, {result.InUse} in use, {result.Kept} kept.");
        return result;
    }

    private static bool Unchanged(CleanFile f)
    {
        try { return File.GetLastWriteTimeUtc(f.Path).Ticks == f.WrittenTicks; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static void RemoveEmptyFolders(CleanRoot root, int minAgeHours)
    {
        var newest = DateTime.UtcNow.AddHours(-minAgeHours);
        // Only folders that held a deleted file, plus their parents below the root.
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in root.Files)
            for (var d = Path.GetDirectoryName(file.Path); d is not null && SafeDelete.IsInside(d, root.Folder) && candidates.Add(d); d = Path.GetDirectoryName(d)) { }
        foreach (var d in candidates.OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.GetCreationTimeUtc(d) < newest && !Directory.EnumerateFileSystemEntries(d).Any()) SafeDelete.EmptyFolder(d, root.RealFolder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        var u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return v.ToString(u == 0 ? "0" : v < 10 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + " " + units[u];
    }
}
