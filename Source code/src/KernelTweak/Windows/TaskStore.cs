using System.Runtime.InteropServices;
using KernelTweak.Core;

namespace KernelTweak.Windows;

/// <summary>Scheduled tasks through the Task Scheduler COM API, which is fast and not translated.</summary>
public sealed class TaskStore : ISettingStore
{
    public SettingKind Kind => SettingKind.Task;

    internal static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Task Scheduler is not available");
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }

    internal static bool NotFound(Exception ex) =>
        ex is FileNotFoundException or DirectoryNotFoundException || (uint)ex.HResult is 0x80070002 or 0x80070003;

    private static dynamic? Find(string path)
    {
        try { return Connect().GetFolder("\\").GetTask(path); }
        catch (Exception ex) when (NotFound(ex)) { return null; }
    }

    public SettingValue Read(SettingAddress a)
    {
        var task = Find(a.Path);
        return task is null ? SettingValue.Unavailable : SettingValue.Of("state", (bool)task.Enabled ? "enabled" : "disabled");
    }

    public void Write(SettingAddress a, SettingValue v)
    {
        var task = Find(a.Path) ?? throw new InvalidOperationException("The scheduled task no longer exists");
        task.Enabled = v.Data == "enabled";
    }

    public static IReadOnlyList<TaskRecord> ListAll()
    {
        var list = new List<TaskRecord>();
        Walk(Connect().GetFolder("\\"), list);
        return list;
    }

    private static void Walk(dynamic folder, List<TaskRecord> list)
    {
        foreach (dynamic task in folder.GetTasks(1)) list.Add(new((string)task.Path, (bool)task.Enabled));
        foreach (dynamic sub in folder.GetFolders(0))
        {
            try { Walk(sub, list); }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
