using System.Text.RegularExpressions;

namespace KernelTweak.Core;

/// <summary>Removes the user name, PC name and account ID from anything that is logged or exported.</summary>
public sealed partial class Redactor
{
    private readonly List<(Regex Pattern, string With)> _rules = [];

    public Redactor(IEnumerable<string?> userNames, IEnumerable<string?> machineNames)
    {
        Add(userNames, "<user>");
        Add(machineNames, "<pc>");
    }

    private void Add(IEnumerable<string?> names, string with)
    {
        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim())
                     .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length))
            _rules.Add((new Regex($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), with));
    }

    [GeneratedRegex(@"(?<=[\\/]Users[\\/])[^\\/:*?""<>|\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfileFolder();

    [GeneratedRegex(@"S-1-(5-21|12-1)(-\d+)+(_Classes)?", RegexOptions.CultureInvariant)]
    private static partial Regex AccountSid();

    public string Clean(string text)
    {
        text = ProfileFolder().Replace(text, m => m.Value is "Public" or "Default" ? m.Value : "<user>");
        text = AccountSid().Replace(text, "<account>");
        foreach (var (pattern, with) in _rules) text = pattern.Replace(text, with);
        return text;
    }
}

/// <summary>Plain text log. Everything is redacted before it reaches the disk.</summary>
public sealed class AppLog(string folder, Redactor redactor)
{
    private const int KeepDays = 14;
    private readonly Lock _gate = new();

    public void Info(string message) => Write("INFO ", message);
    public void Warn(string message) => Write("WARN ", message);
    public void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    private static string FileName(DateTime day) => $"kerneltweak-{day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)}.log";

    private void Write(string level, string message)
    {
        var now = DateTime.Now;
        var line = $"{now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)} {level} {redactor.Clean(message).ReplaceLineEndings(" ")}";
        lock (_gate)
        {
            try { File.AppendAllText(Path.Combine(folder, FileName(now)), line + Environment.NewLine); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public void Prune()
    {
        foreach (var f in Files().Skip(KeepDays))
            try { File.Delete(f); } catch (IOException) { }
    }

    private IEnumerable<string> Files() =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "kerneltweak-*.log").OrderDescending(StringComparer.Ordinal) : [];

    public string[] Tail(int lines)
    {
        lock (_gate)
            return Files().Take(3).Reverse().SelectMany(File.ReadLines).TakeLast(lines).ToArray();
    }

    /// <summary>The whole log, redacted a second time in case names changed since it was written.</summary>
    public string Export()
    {
        lock (_gate)
            return string.Join(Environment.NewLine, Files().Reverse().SelectMany(File.ReadLines).Select(redactor.Clean));
    }
}
