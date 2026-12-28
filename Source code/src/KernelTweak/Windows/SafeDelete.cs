using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace KernelTweak.Windows;

public enum DeleteResult { Deleted, InUse, Denied, Gone, Refused }

/// <summary>
/// Deletes through an open handle after checking where that handle really points. A link swapped in
/// at the last moment therefore cannot redirect an elevated delete to another folder.
/// </summary>
public static unsafe partial class SafeDelete
{
    private const uint Delete = 0x00010000, ReadAttributes = 0x80;
    private const uint OpenExisting = 3, OpenReparsePoint = 0x00200000, BackupSemantics = 0x02000000;

    /// <summary>The real path of a folder, or null when it is missing or is a link.</summary>
    public static string? RealFolder(string path)
    {
        using var h = CreateFileW(Long(path), ReadAttributes, 7, 0, OpenExisting, OpenReparsePoint | BackupSemantics, 0);
        if (h.IsInvalid || !GetInfo(h, out var info) || (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0 || (info.Attributes & (uint)FileAttributes.Directory) == 0) return null;
        return FinalPath(h);
    }

    /// <param name="realRoot">From <see cref="RealFolder"/>. The target must be strictly inside it.</param>
    public static DeleteResult File(string path, string realRoot, long? expectedSize = null)
    {
        // Sharing nothing means the open fails while any program is using the file.
        using var h = CreateFileW(Long(path), Delete | ReadAttributes, 0, 0, OpenExisting, OpenReparsePoint, 0);
        if (h.IsInvalid) return Failure();
        if (!GetInfo(h, out var info)) return DeleteResult.Denied;
        if ((info.Attributes & (uint)(FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) return DeleteResult.Refused;
        if (expectedSize is { } size && size != ((long)info.SizeHigh << 32 | info.SizeLow)) return DeleteResult.Refused;
        return Dispose(h, realRoot);
    }

    public static DeleteResult EmptyFolder(string path, string realRoot)
    {
        using var h = CreateFileW(Long(path), Delete | ReadAttributes, 0, 0, OpenExisting, OpenReparsePoint | BackupSemantics, 0);
        if (h.IsInvalid) return Failure();
        if (!GetInfo(h, out var info) || (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0) return DeleteResult.Refused;
        return Dispose(h, realRoot);
    }

    private static DeleteResult Dispose(SafeFileHandle h, string realRoot)
    {
        var real = FinalPath(h);
        if (real is null || !IsInside(real, realRoot)) return DeleteResult.Refused;
        byte delete = 1;
        return SetFileInformationByHandle(h, 4 /* FileDispositionInfo */, &delete, 1) ? DeleteResult.Deleted : Failure();
    }

    internal static bool IsInside(string path, string root) =>
        path.Length > root.Length + 1 && path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && path[root.Length] == '\\';

    private static DeleteResult Failure() => Marshal.GetLastPInvokeError() switch
    {
        2 or 3 => DeleteResult.Gone,
        32 or 33 or 145 => DeleteResult.InUse,
        _ => DeleteResult.Denied
    };

    private static string Long(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path;

    private static string? FinalPath(SafeFileHandle h)
    {
        var buffer = new char[1024];
        uint n;
        fixed (char* p = buffer) n = GetFinalPathNameByHandleW(h, p, (uint)buffer.Length, 0);
        if (n >= buffer.Length)
        {
            buffer = new char[n + 1];
            fixed (char* p = buffer) n = GetFinalPathNameByHandleW(h, p, (uint)buffer.Length, 0);
        }
        return n == 0 ? null : new string(buffer, 0, (int)n).TrimEnd('\\');
    }

    private static bool GetInfo(SafeFileHandle h, out FileInfoData info) => GetFileInformationByHandle(h, out info);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInfoData
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle h, out FileInfoData info);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetFinalPathNameByHandleW(SafeFileHandle h, char* path, uint length, uint flags);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle h, int cls, void* info, uint size);
}
