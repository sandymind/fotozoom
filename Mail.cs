using System.IO;
using System.Runtime.InteropServices;

namespace FotoZoom;

/// <summary>
/// Kirim foto lewat aplikasi email default (Simple MAPI: Outlook, Thunderbird, dll.)
/// dengan foto sudah terlampir. Mengembalikan false jika tidak ada klien email MAPI.
/// </summary>
static class Mail
{
    const int MAPI_LOGON_UI = 0x1, MAPI_DIALOG = 0x8;
    const int SUCCESS_SUCCESS = 0, MAPI_USER_ABORT = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    sealed class MapiMessageW
    {
        public int Reserved;
        public string? Subject;
        public string? NoteText;
        public string? MessageType;
        public string? DateReceived;
        public string? ConversationID;
        public int Flags;
        public IntPtr Originator;
        public int RecipCount;
        public IntPtr Recips;
        public int FileCount;
        public IntPtr Files;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MapiFileDescW
    {
        public int Reserved;
        public int Flags;
        public int Position;
        public string PathName;
        public string FileName;
        public IntPtr FileType;
    }

    [DllImport("MAPI32.DLL", CharSet = CharSet.Unicode)]
    static extern int MAPISendMailW(IntPtr session, IntPtr hwnd, MapiMessageW message, int flags, int reserved);

    /// <summary>Berjalan di thread sendiri karena jendela tulis email bisa memblokir sampai ditutup.</summary>
    public static Task<bool> SendAsync(string path, IntPtr owner)
    {
        var tcs = new TaskCompletionSource<bool>();
        var t = new Thread(() =>
        {
            try { tcs.SetResult(Send(path, owner)); }
            catch { tcs.SetResult(false); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        return tcs.Task;
    }

    static bool Send(string path, IntPtr owner)
    {
        var file = new MapiFileDescW { Position = -1, PathName = path, FileName = Path.GetFileName(path) };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<MapiFileDescW>());
        try
        {
            Marshal.StructureToPtr(file, pFile, false);
            var msg = new MapiMessageW
            {
                Subject = Path.GetFileName(path),
                NoteText = "",
                FileCount = 1,
                Files = pFile,
            };
            int r = MAPISendMailW(IntPtr.Zero, owner, msg, MAPI_LOGON_UI | MAPI_DIALOG, 0);
            return r == SUCCESS_SUCCESS || r == MAPI_USER_ABORT;
        }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
        finally
        {
            Marshal.DestroyStructure<MapiFileDescW>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }
}
