using System.Runtime.InteropServices;

namespace FotoZoom;

/// <summary>
/// Pindahkan file ke Recycle Bin lewat SHFileOperation (sama seperti tombol Delete di Explorer).
/// Jika file tidak bisa masuk Recycle Bin (mis. di drive jaringan), Windows sendiri menampilkan
/// peringatan "akan dihapus permanen" dan pengguna bisa membatalkan.
/// </summary>
static class RecycleBin
{
    const uint FO_DELETE = 3;
    const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_WANTNUKEWARNING = 0x4000;

    public enum Result { Recycled, Cancelled, Failed }

    public static Result Send(string path, IntPtr owner)
    {
        if (!System.IO.File.Exists(path)) return Result.Failed;
        string from = path + "\0\0"; // daftar file diakhiri dua karakter null
        ushort flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING | FOF_SILENT;
        int rc;
        bool aborted;
        if (IntPtr.Size == 8)
        {
            var op = new SHFILEOPSTRUCT64 { hwnd = owner, wFunc = FO_DELETE, pFrom = from, fFlags = flags };
            rc = SHFileOperation64(ref op);
            aborted = op.fAnyOperationsAborted;
        }
        else
        {
            var op = new SHFILEOPSTRUCT32 { hwnd = owner, wFunc = FO_DELETE, pFrom = from, fFlags = flags };
            rc = SHFileOperation32(ref op);
            aborted = op.fAnyOperationsAborted;
        }
        if (aborted) return Result.Cancelled;
        return rc == 0 && !System.IO.File.Exists(path) ? Result.Recycled : Result.Failed;
    }

    // Tata letak struct berbeda antara proses 64-bit (rata alami) dan 32-bit (pack 1).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT64
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct SHFILEOPSTRUCT32
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 op);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);
}
