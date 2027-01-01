using System.Runtime.InteropServices;

namespace WinForge.Core.Safety;

public interface IRecycleBin
{
    /// <summary>Moves a file or folder to the Recycle Bin. Throws if it is not recoverable from there.</summary>
    void Recycle(string path);

    (long itemCount, long sizeBytes) Query();

    /// <summary>Permanently removes everything in the Recycle Bin.</summary>
    void Empty();
}

public class WindowsRecycleBin : IRecycleBin
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    private const uint SHERB_NOCONFIRMATION = 0x1;
    private const uint SHERB_NOPROGRESSUI = 0x2;
    private const uint SHERB_NOSOUND = 0x4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT64
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    // 32-bit Windows uses a packed layout for the same structure.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct SHFILEOPSTRUCT32
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO64
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SHQUERYRBINFO32
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 op);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")]
    private static extern int SHQueryRecycleBin64(string? rootPath, ref SHQUERYRBINFO64 info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")]
    private static extern int SHQueryRecycleBin32(string? rootPath, ref SHQUERYRBINFO32 info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? rootPath, uint flags);

    public void Recycle(string path)
    {
        var full = Path.GetFullPath(path);

        // Network shares and removable drives have no Recycle Bin: Windows would delete for good.
        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(root).DriveType != DriveType.Fixed)
        {
            throw new IOException("This drive has no Recycle Bin, so the item was left in place.");
        }

        // WANTNUKEWARNING makes Windows ask before permanently deleting an item too large for the bin.
        const ushort flags = FOF_ALLOWUNDO | FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_WANTNUKEWARNING;
        int code;
        bool aborted;

        if (IntPtr.Size == 8)
        {
            var op = new SHFILEOPSTRUCT64 { wFunc = FO_DELETE, pFrom = full + "\0\0", fFlags = flags };
            code = SHFileOperation64(ref op);
            aborted = op.fAnyOperationsAborted != 0;
        }
        else
        {
            var op = new SHFILEOPSTRUCT32 { wFunc = FO_DELETE, pFrom = full + "\0\0", fFlags = flags };
            code = SHFileOperation32(ref op);
            aborted = op.fAnyOperationsAborted != 0;
        }

        if (code != 0 || aborted || File.Exists(full) || Directory.Exists(full))
        {
            throw new IOException($"Windows could not move the item to the Recycle Bin (code 0x{code:X}).");
        }
    }

    public (long itemCount, long sizeBytes) Query()
    {
        if (!OperatingSystem.IsWindows()) return (0, 0);

        if (IntPtr.Size == 8)
        {
            var info = new SHQUERYRBINFO64 { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO64>() };
            return SHQueryRecycleBin64(null, ref info) == 0 ? (info.i64NumItems, info.i64Size) : (0, 0);
        }

        var info32 = new SHQUERYRBINFO32 { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO32>() };
        return SHQueryRecycleBin32(null, ref info32) == 0 ? (info32.i64NumItems, info32.i64Size) : (0, 0);
    }

    public void Empty()
    {
        var code = SHEmptyRecycleBinW(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        if (code != 0) throw new IOException($"Windows could not empty the Recycle Bin (code 0x{code:X}).");
    }
}
