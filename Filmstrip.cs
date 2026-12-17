using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FotoZoom;

/// <summary>Satu thumbnail di filmstrip. Gambar dimuat saat pertama kali tampil (virtualisasi).</summary>
sealed class ThumbItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; }
    public int Index { get; set; }
    public string Name => System.IO.Path.GetFileName(Path);

    ImageSource? _image;
    bool _requested;
    public ImageSource? Image
    {
        get
        {
            if (!_requested) { _requested = true; ThumbLoader.Request(this); }
            return _image;
        }
        set { _image = value; Notify(nameof(Image)); }
    }

    bool _isCurrent;
    public bool IsCurrent { get => _isCurrent; set { if (_isCurrent != value) { _isCurrent = value; Notify(nameof(IsCurrent)); } } }

    double _angle;
    public double Angle { get => _angle; set { if (_angle != value) { _angle = value; Notify(nameof(Angle)); } } }

    public ThumbItem(string path, int index)
    {
        Path = path;
        Index = index;
        _angle = Store.GetRotation(path);
    }

    void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Memuat thumbnail di satu thread latar. Memakai cache thumbnail Windows (sama dengan Explorer:
/// cepat, orientasi EXIF sudah benar, mendukung HEIC/WebP bila codec ada). Permintaan terbaru
/// dilayani lebih dulu, jadi thumbnail yang sedang terlihat muncul paling cepat.
/// </summary>
static class ThumbLoader
{
    const int Size = 128; // piksel; cukup tajam untuk slot ~56 px di layar 200%

    static readonly List<ThumbItem> Pending = new();
    static readonly object Gate = new();
    static readonly AutoResetEvent Signal = new(false);
    static Thread? _worker;
    static Dispatcher? _ui;

    public static void Request(ThumbItem item)
    {
        lock (Gate)
        {
            _ui ??= Dispatcher.CurrentDispatcher;
            Pending.Add(item);
            if (_worker == null)
            {
                _worker = new Thread(Run) { IsBackground = true, Name = "FotoZoom thumbnails", Priority = ThreadPriority.BelowNormal };
                _worker.SetApartmentState(ApartmentState.STA);
                _worker.Start();
            }
        }
        Signal.Set();
    }

    static void Run()
    {
        while (true)
        {
            ThumbItem? item = null;
            lock (Gate)
            {
                if (Pending.Count > 0)
                {
                    item = Pending[Pending.Count - 1]; // terbaru dulu
                    Pending.RemoveAt(Pending.Count - 1);
                }
            }
            if (item == null) { Signal.WaitOne(); continue; }

            BitmapSource? bmp = null;
            try { bmp = FromShell(item.Path); } catch { }
            if (bmp == null) { try { bmp = FromDecoder(item.Path); } catch { } }
            if (bmp == null) continue;
            var it = item;
            _ui?.BeginInvoke(DispatcherPriority.Background, new Action(() => it.Image = bmp));
        }
    }

    // ---- Cache thumbnail Windows (IShellItemImageFactory) ----

    static BitmapSource? FromShell(string path)
    {
        SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
        try
        {
            if (factory.GetImage(new SIZE { cx = Size, cy = Size }, SIIGBF_RESIZETOFIT, out var hbm) != 0 || hbm == IntPtr.Zero)
                return null;
            try { return FromHBitmap(hbm); }
            finally { DeleteObject(hbm); }
        }
        finally { Marshal.ReleaseComObject(factory); }
    }

    static BitmapSource? FromHBitmap(IntPtr hbm)
    {
        if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), out BITMAP bm) == 0) return null;
        int w = bm.bmWidth, h = bm.bmHeight;
        var bi = new BITMAPINFOHEADER { biSize = 40 /* ukuran header saja, tanpa ruang cadangan */,biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var px = new int[w * h];
        IntPtr dc = GetDC(IntPtr.Zero);
        try { if (GetDIBits(dc, hbm, 0, (uint)h, px, ref bi, 0) == 0) return null; }
        finally { ReleaseDC(IntPtr.Zero, dc); }

        // Thumbnail JPEG biasanya tanpa alpha (semua 0): jadikan buram.
        bool anyAlpha = false;
        foreach (int p in px) if ((p >>> 24) != 0) { anyAlpha = true; break; }
        if (!anyAlpha) for (int i = 0; i < px.Length; i++) px[i] |= unchecked((int)0xFF000000);

        var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        src.Freeze();
        return src;
    }

    // ---- Cadangan: decode langsung dengan ukuran kecil ----

    static BitmapSource FromDecoder(string path)
    {
        var bi = new BitmapImage();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.DecodePixelHeight = Size;
            bi.StreamSource = fs;
            bi.EndInit();
        }
        bi.Freeze();
        return bi;
    }

    // ---- Win32 / COM ----

    const int SIIGBF_RESIZETOFIT = 0x0;

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        // ruang cadangan untuk tabel warna (tidak dipakai pada 32 bpp)
        public int pad0, pad1, pad2;
    }

    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAP bm);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr hbm, uint start, uint lines, [Out] int[] bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
}
