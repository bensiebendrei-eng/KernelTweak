using System.Globalization;
using System.Security.Cryptography;
using System.Xml.Linq;
using KernelTweak.Core;
using KernelTweak.Windows;

namespace KernelTweak.Cleaner;

/// <summary>When the cleaner runs by itself. Frequency is "login", "daily" or "weekly".</summary>
public sealed record ScheduleOptions(string Frequency, int DelayMinutes, int Hour, int Weekday)
{
    public ScheduleOptions Checked() =>
        Frequency is not ("login" or "daily" or "weekly") || DelayMinutes is < 0 or > 60 || Hour is < 0 or > 23 || Weekday is < 0 or > 6
            ? throw new UserException("That schedule is not valid.", "bad-schedule") : this;
}

public sealed record ScheduleState(bool Enabled, ScheduleOptions? Options);

public interface ICleanerScheduler
{
    ScheduleState State { get; }
    void Enable(ScheduleOptions options);
    void Disable();
}

public static class ScheduleXml
{
    public const string TaskName = "KernelTweak Cleaner";
    public const string Argument = "--clean-scheduled";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <param name="runAsSystem">Used when the signed-in person has no administrator rights of their own.</param>
    public static string Build(ScheduleOptions o, string exe, string userSid, bool runAsSystem, DateTime today)
    {
        o.Checked();
        var start = today.Date.AddHours(o.Hour).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        XElement E(string name, params object[] content) => new(Ns + name, content);
        var trigger = o.Frequency switch
        {
            "login" => o.DelayMinutes > 0
                ? E("LogonTrigger", E("Enabled", "true"), E("UserId", userSid), E("Delay", $"PT{o.DelayMinutes}M"))
                : E("LogonTrigger", E("Enabled", "true"), E("UserId", userSid)),
            "daily" => E("CalendarTrigger", E("StartBoundary", start), E("Enabled", "true"), E("ScheduleByDay", E("DaysInterval", "1"))),
            _ => E("CalendarTrigger", E("StartBoundary", start), E("Enabled", "true"),
                E("ScheduleByWeek", E("DaysOfWeek", E(((DayOfWeek)o.Weekday).ToString())), E("WeeksInterval", "1")))
        };
        var principal = runAsSystem
            ? E("Principal", new XAttribute("id", "Author"), E("UserId", "S-1-5-18"), E("RunLevel", "HighestAvailable"))
            : E("Principal", new XAttribute("id", "Author"), E("UserId", userSid), E("LogonType", "InteractiveToken"), E("RunLevel", "HighestAvailable"));
        var doc = E("Task", new XAttribute("version", "1.3"),
            E("RegistrationInfo", E("Description", "Runs the KernelTweak cleaner. Turn it off on the Cleaner page.")),
            E("Triggers", trigger),
            E("Principals", principal),
            E("Settings",
                E("MultipleInstancesPolicy", "IgnoreNew"), E("DisallowStartIfOnBatteries", "false"), E("StopIfGoingOnBatteries", "false"),
                E("StartWhenAvailable", "true"), E("Enabled", "true"), E("Hidden", "true"), E("ExecutionTimeLimit", "PT30M"), E("Priority", "7")),
            E("Actions", new XAttribute("Context", "Author"),
                E("Exec", E("Command", $"\"{exe}\""), E("Arguments", $"{Argument} {userSid}"))));
        return doc.ToString(SaveOptions.DisableFormatting);
    }

    public static ScheduleOptions? Parse(string xml)
    {
        var t = XDocument.Parse(xml).Root?.Element(Ns + "Triggers")?.Elements().FirstOrDefault();
        if (t is null) return null;
        var hour = DateTime.TryParse(t.Element(Ns + "StartBoundary")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at.Hour : 12;
        if (t.Name.LocalName == "LogonTrigger")
        {
            var delay = t.Element(Ns + "Delay")?.Value is { } d ? (int)System.Xml.XmlConvert.ToTimeSpan(d).TotalMinutes : 0;
            return new("login", delay, 12, 0);
        }
        var day = t.Element(Ns + "ScheduleByWeek")?.Element(Ns + "DaysOfWeek")?.Elements().FirstOrDefault()?.Name.LocalName;
        return day is not null && Enum.TryParse<DayOfWeek>(day, out var w) ? new("weekly", 0, hour, (int)w) : new("daily", 0, hour, 0);
    }
}

/// <summary>Registers the task and keeps a private copy of the program in the admin-only folder for it to run.</summary>
public sealed class CleanerScheduler(AppPaths paths, UserContext user, AppLog log) : ICleanerScheduler
{
    private const int CreateOrUpdate = 6, ValidateOnly = 1, ServiceAccount = 5, InteractiveToken = 3;
    private const string OnlyAdmins = "O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)";
    private string Exe => Path.Combine(paths.Bin, "KernelTweak.exe");

    public ScheduleState State
    {
        get
        {
            try { return new(true, ScheduleXml.Parse((string)TaskStore.Connect().GetFolder("\\").GetTask(ScheduleXml.TaskName).Xml)); }
            catch (Exception ex) when (TaskStore.NotFound(ex)) { return new(false, null); }
        }
    }

    public void Enable(ScheduleOptions options)
    {
        CopyProgram();
        var asSystem = !IsAdministrator(user.Sid);
        var xml = ScheduleXml.Build(options, Exe, user.Sid, asSystem, DateTime.Today);
        var folder = TaskStore.Connect().GetFolder("\\");
        folder.RegisterTask(ScheduleXml.TaskName, xml, CreateOrUpdate, asSystem ? "S-1-5-18" : user.Sid, null, asSystem ? ServiceAccount : InteractiveToken, OnlyAdmins);
        if (State.Options != options with { DelayMinutes = options.Frequency == "login" ? options.DelayMinutes : 0, Hour = options.Frequency == "login" ? 12 : options.Hour, Weekday = options.Frequency == "weekly" ? options.Weekday : 0 })
        {
            Disable();
            throw new UserException("Windows did not keep the schedule, so it was removed again.");
        }
        log.Info($"Cleaner schedule set to {options.Frequency}.");
    }

    public void Disable()
    {
        try { TaskStore.Connect().GetFolder("\\").DeleteTask(ScheduleXml.TaskName, 0); }
        catch (Exception ex) when (TaskStore.NotFound(ex)) { }
        if (State.Enabled) throw new UserException("Windows did not remove the scheduled task.");
        if (Directory.Exists(paths.Bin)) Directory.Delete(paths.Bin, recursive: true);
        log.Info("Cleaner schedule removed.");
    }

    /// <summary>After an update, gives an existing schedule the new program version.</summary>
    public void RefreshProgram()
    {
        if (State.Enabled) CopyProgram();
    }

    private void CopyProgram()
    {
        var source = Environment.ProcessPath ?? throw new InvalidOperationException("The program path is unknown");
        if (source.Equals(Exe, StringComparison.OrdinalIgnoreCase)) return;
        if (File.Exists(Exe) && Hash(Exe) == Hash(source)) return;
        Directory.CreateDirectory(paths.Bin);
        File.Copy(source, Exe, overwrite: true);
        if (Hash(Exe) != Hash(source)) throw new IOException("The program copy does not match the original.");
    }

    private static string Hash(string file)
    {
        using var f = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(f));
    }

    private static bool IsAdministrator(string sid)
    {
        // This process is elevated. If it runs as the same person, that person is an administrator.
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        return me.User?.Value == sid;
    }

    /// <summary>Lets Windows check a definition without saving it.</summary>
    internal static void Validate(string xml, string account) =>
        TaskStore.Connect().GetFolder("\\").RegisterTask("KernelTweak validation", xml, ValidateOnly, account, null, InteractiveToken, null);
}
