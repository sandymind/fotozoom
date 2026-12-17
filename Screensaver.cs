using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FotoZoom;

/// <summary>
/// FotoZoom sebagai screensaver Windows. File FotoZoom.scr adalah salinan FotoZoom.exe; Windows memanggilnya dengan:
///   /s          tampil layar penuh
///   /p HWND     preview kecil di dialog Screen Saver Settings
///   /c[:HWND]   dialog pengaturan (juga bila .scr dibuka tanpa argumen)
/// </summary>
static class Screensaver
{
    public static string ExePath => Process.GetCurrentProcess().MainModule!.FileName;
    public static string ScrPath => Path.Combine(Path.GetDirectoryName(ExePath)!, "FotoZoom.scr");

    /// <summary>Menangani argumen screensaver. False bila ini bukan pemanggilan screensaver (buka foto seperti biasa).</summary>
    public static bool TryRun(App app, string[] args)
    {
        bool isScr = ExePath.EndsWith(".scr", StringComparison.OrdinalIgnoreCase);
        string all = string.Join(" ", args).Trim();
        if (all.Length == 0)
        {
            if (!isScr) return false;
            all = "/c";
        }
        var m = Regex.Match(all, @"^[/-]([scpSCP])(?:[:\s]+(\d+))?\s*$");
        if (!m.Success) return false;

        Store.Load();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        IntPtr hwnd = m.Groups[2].Success ? new IntPtr(long.Parse(m.Groups[2].Value)) : IntPtr.Zero;
        switch (char.ToLowerInvariant(m.Groups[1].Value[0]))
        {
            case 's': RunFull(app); break;
            case 'p': if (hwnd != IntPtr.Zero) RunPreview(app, hwnd); else app.Shutdown(); break;
            default:
                var w = new ScreensaverSettingsWindow();
                if (hwnd != IntPtr.Zero) new WindowInteropHelper(w).Owner = hwnd;
                w.Closed += (_, _) => app.Shutdown();
                w.Show();
                break;
        }
        return true;
    }

    // ---------- Daftar foto ----------

    public static string Folder =>
        Store.SaverFolder.Length > 0 ? Store.SaverFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    /// <summary>Foto di folder screensaver (opsional dengan subfolder). Folder yang tak bisa dibaca dilewati.</summary>
    public static string[] ListPhotos(int max = 20000)
    {
        var list = new List<string>();
        var stack = new Stack<string>();
        stack.Push(Folder);
        while (stack.Count > 0 && list.Count < max)
        {
            string dir = stack.Pop();
            try
            {
                var files = Directory.EnumerateFiles(dir).Where(f => MainWindow.Exts.Contains(Path.GetExtension(f)) &&
                                                                     !Path.GetExtension(f).Equals(".ico", StringComparison.OrdinalIgnoreCase)).ToList();
                files.Sort(StrCmpLogicalW);
                list.AddRange(files);
                if (Store.SaverSubfolders)
                {
                    var subs = Directory.EnumerateDirectories(dir)
                        .Where(d => (new DirectoryInfo(d).Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).ToList();
                    subs.Sort(StrCmpLogicalW);
                    for (int i = subs.Count - 1; i >= 0; i--) stack.Push(subs[i]);
                }
            }
            catch { /* tidak ada akses / folder hilang */ }
        }
        if (Store.SaverShuffle)
        {
            var rng = new Random();
            for (int i = list.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (list[i], list[j]) = (list[j], list[i]); }
        }
        return list.ToArray();
    }

    // ---------- /s: layar penuh ----------

    static void RunFull(App app)
    {
        // Uji otomatis: FOTOZOOM_SAVERTEST=detik → input diabaikan, keluar sendiri setelah N detik.
        if (double.TryParse(Environment.GetEnvironmentVariable("FOTOZOOM_SAVERTEST"), out var testSec))
        {
            SlideshowWindow.IgnoreMouse = true;
            var stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(testSec) };
            stop.Tick += (_, _) => app.Shutdown();
            stop.Start();
        }

        // Monitor lain: hitam polos, ikut keluar bila ada input.
        var blacks = new List<Window>();
        // Windows menjalankan screensaver di desktop terpisah yang kosong; "transparan" di sana hanya hitam,
        // jadi pakai wallpaper desktop sebagai latar. Dari "Coba sekarang" (desktop biasa) tetap benar-benar transparan.
        string desk = DesktopName();
        bool isolated = !desk.Equals("Default", StringComparison.OrdinalIgnoreCase) || Environment.GetEnvironmentVariable("FOTOZOOM_FORCE_ISOLATED") == "1";
        var bg = Store.SaverBackground;
        Brush? wallpaper = null;
        string how = bg.ToString();
        if (bg == SaverBg.Wallpaper) wallpaper = Wallpaper();
        else if (bg == SaverBg.Desktop && isolated)
        {
            // Desktop biasa tidak terlihat dari sini: gambar ulang jendelanya; gagal → wallpaper.
            how += " capture: " + CaptureDesktop();
            if (_deskShot == null) wallpaper = Wallpaper();
        }
        else if (bg == SaverBg.Desktop) how += " live";
        Log($"start desktop={desk} isolated={isolated} bg={how}");
        Brush? BackFor(RECT r) => _deskShot != null ? DesktopBrush(r) : wallpaper;
        bool live = bg == SaverBg.Desktop && !isolated; // desktop biasa: benar-benar transparan

        foreach (var r in Monitors().Where(r => !(r.left <= 0 && r.top <= 0 && r.right > 0 && r.bottom > 0)))
        {
            var b = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
                Background = BackFor(r) ?? Brushes.Black, Cursor = Cursors.None, WindowStartupLocation = WindowStartupLocation.Manual,
            };
            if (live) { b.AllowsTransparency = true; b.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); }
            var rect = r;
            b.SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(b).Handle, IntPtr.Zero, rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top, 0x0014);
            b.KeyDown += (_, _) => { if (!SlideshowWindow.IgnoreMouse) app.Shutdown(); };
            b.MouseDown += (_, _) => { if (!SlideshowWindow.IgnoreMouse) app.Shutdown(); };
            blacks.Add(b);
            b.Show();
        }

        var files = ListPhotos();
        if (files.Length == 0)
        {
            var empty = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
                Background = Brushes.Black, WindowState = WindowState.Maximized, Cursor = Cursors.None,
                Content = new TextBlock
                {
                    Text = "FotoZoom: tidak ada foto di\n" + Folder + "\n\nPilih folder lewat pengaturan screensaver.",
                    Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)), FontFamily = new FontFamily("Segoe UI"), FontSize = 18,
                    TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            empty.KeyDown += (_, _) => app.Shutdown();
            empty.MouseDown += (_, _) => app.Shutdown();
            var start = default(POINT); GetCursorPos(out start);
            var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            poll.Tick += (_, _) => { if (GetCursorPos(out var p) && Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y) > 12) app.Shutdown(); };
            poll.Start();
            empty.Show();
            return;
        }

        var show = new SlideshowWindow(files, 0, Store.SaverStyle, music: false, saver: true, interval: Store.SaverSeconds, clear: bg != SaverBg.Black, backdrop: live ? null : BackFor(PrimaryRect()));
        show.Closed += (_, _) => app.Shutdown();
        show.Show();
        show.Activate();
    }

    // ---------- /p: preview kecil di dialog Windows ----------

    static void RunPreview(App app, IntPtr parent)
    {
        GetClientRect(parent, out var rc);
        var prm = new HwndSourceParameters("FotoZoomPreview", Math.Max(1, rc.right), Math.Max(1, rc.bottom))
        {
            ParentWindow = parent, WindowStyle = 0x40000000 | 0x10000000, // WS_CHILD | WS_VISIBLE
            PositionX = 0, PositionY = 0,
        };
        var src = new HwndSource(prm);
        var grid = new Grid { Background = Brushes.Black, ClipToBounds = true };
        var img = new Image { Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(0.5, 0.5), Opacity = 0 };
        var scale = new ScaleTransform();
        img.RenderTransform = scale;
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        grid.Children.Add(img);
        src.RootVisual = grid;

        string[] files = [];
        int idx = -1;
        var clock = Stopwatch.StartNew();
        double shownAt = 0;
        Task.Run(() => ListPhotos(400)).ContinueWith(t => { files = t.Result; Next(); }, TaskScheduler.FromCurrentSynchronizationContext());

        void Next()
        {
            if (files.Length == 0) return;
            idx = (idx + 1) % files.Length;
            string path = files[idx];
            Task.Run(() =>
            {
                try
                {
                    var bi = new BitmapImage();
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = fs; bi.DecodePixelWidth = 320; bi.EndInit();
                    bi.Freeze();
                    return (BitmapSource?)bi;
                }
                catch { return null; }
            }).ContinueWith(t =>
            {
                if (t.Result == null) { Next(); return; }
                img.Source = t.Result;
                shownAt = clock.Elapsed.TotalSeconds;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        timer.Tick += (_, _) =>
        {
            if (!IsWindow(parent)) { timer.Stop(); src.Dispose(); app.Shutdown(); return; }
            if (img.Source == null) return;
            double age = clock.Elapsed.TotalSeconds - shownAt, dur = 4;
            double fade = Math.Min(1, Math.Min(age / 0.6, (dur - age) / 0.6));
            img.Opacity = Math.Max(0, fade);
            scale.ScaleX = scale.ScaleY = 1 + 0.12 * Math.Min(1, age / dur);
            if (age >= dur) { img.Source = null; Next(); }
        };
        timer.Start();
    }

    // ---------- Pasang sebagai screensaver Windows ----------

    // Dialog "Screen Saver Settings" Windows hanya mendaftar .scr di C:\Windows\System32. Screensaver di folder lain
    // tetap jalan, tapi dialog menampilkan "(None)" dan menekan OK di sana menghapusnya. Karena itu FotoZoom.scr
    // disalin ke System32 (sekali izin admin). Tanpa izin admin: dipasang dari folder pengguna tanpa spasi.

    static string WinDir => Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows";
    /// <summary>System32 yang asli (proses 32-bit di Windows 64-bit dialihkan ke SysWOW64, jadi pakai Sysnative).</summary>
    static string NativeSys => Path.Combine(WinDir, Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32");
    static string SysScrForRegistry => Path.Combine(WinDir, "system32", "FotoZoom.scr");
    static string SysScrFile => Path.Combine(NativeSys, "FotoZoom.scr");
    static string UserScr => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FotoZoomSaver", "FotoZoom.scr");

    public enum State { Off, Active, ActiveUser, Outdated, Other }

    /// <summary>Status screensaver Windows saat ini dari sudut pandang FotoZoom.</summary>
    public static State GetState()
    {
        string cur = (Registry("SCRNSAVE.EXE") ?? "").Trim('"');
        if (cur.Length == 0) return State.Off;
        if (!Path.GetFileName(cur).Equals("FotoZoom.scr", StringComparison.OrdinalIgnoreCase)) return State.Other;
        bool sys = cur.Equals(SysScrForRegistry, StringComparison.OrdinalIgnoreCase);
        string file = sys ? SysScrFile : cur;
        if (!File.Exists(file)) return State.Off;
        if (!SameVersion(ExePath, file)) return State.Outdated;
        return sys ? State.Active : State.ActiveUser;
    }

    /// <summary>Pasang/perbarui FotoZoom sebagai screensaver Windows yang aktif.</summary>
    public static bool Install(Window owner)
    {
        try
        {
            bool sys = (File.Exists(SysScrFile) && SameVersion(ExePath, SysScrFile)) || CopyToSystem32();
            string value;
            if (sys) value = SysScrForRegistry;
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(UserScr)!);
                if (!File.Exists(UserScr) || !SameVersion(ExePath, UserScr))
                {
                    File.Copy(ExePath, UserScr, overwrite: true);
                    if (File.Exists(ExePath + ".config")) File.Copy(ExePath + ".config", UserScr + ".config", overwrite: true);
                }
                value = UserScr.Contains(' ') ? "\"" + UserScr + "\"" : UserScr;
            }

            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true)!)
            {
                k.SetValue("SCRNSAVE.EXE", value);
                k.SetValue("ScreenSaveActive", "1");
            }
            SystemParametersInfo(0x0011 /*SPI_SETSCREENSAVEACTIVE*/, 1, IntPtr.Zero, 3 /*UPDATEINIFILE|SENDCHANGE*/);

            if (sys)
                Process.Start(new ProcessStartInfo("control.exe", "desk.cpl,,@screensaver") { UseShellExecute = false });
            else
                MessageBox.Show(owner,
                    "FotoZoom sudah aktif sebagai screensaver.\n\nKarena izin admin tidak diberikan, dialog Screen Saver Windows akan " +
                    "menampilkan \"(None)\". Jangan klik OK/Apply di dialog itu, karena pengaturannya akan terhapus. " +
                    "Atur waktu tunggu langsung di jendela ini.",
                    "FotoZoom", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            MessageBox.Show(owner, "Tidak bisa memasang screensaver:\n" + ex.Message, "FotoZoom", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>Matikan screensaver bila yang aktif adalah FotoZoom.</summary>
    public static void Uninstall()
    {
        string cur = (Registry("SCRNSAVE.EXE") ?? "").Trim('"');
        if (!Path.GetFileName(cur).Equals("FotoZoom.scr", StringComparison.OrdinalIgnoreCase)) return;
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true)!)
            k.DeleteValue("SCRNSAVE.EXE", throwOnMissingValue: false);
        SystemParametersInfo(0x0011, 0, IntPtr.Zero, 3);
    }

    /// <summary>Waktu tunggu screensaver Windows (menit).</summary>
    public static int TimeoutMinutes
    {
        get { int s = 0; SystemParametersInfo(0x000E /*SPI_GETSCREENSAVETIMEOUT*/, 0, ref s, 0); return Math.Max(1, s / 60); }
        set { SystemParametersInfo(0x000F /*SPI_SETSCREENSAVETIMEOUT*/, (uint)(value * 60), IntPtr.Zero, 3); }
    }

    /// <summary>Salin FotoZoom.scr ke System32 lewat satu prompt UAC. False bila ditolak/gagal.</summary>
    static bool CopyToSystem32()
    {
        try
        {
            string cmd = Path.Combine(NativeSys, "cmd.exe");
            string dst = Path.Combine(WinDir, "System32", "FotoZoom.scr"); // dilihat dari cmd 64-bit
            string args = $"/c copy /y \"{ExePath}\" \"{dst}\" >nul";
            if (File.Exists(ExePath + ".config")) args += $" && copy /y \"{ExePath}.config\" \"{dst}.config\" >nul";
            var p = Process.Start(new ProcessStartInfo(cmd, args) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
            p!.WaitForExit(30000);
            return p.ExitCode == 0 && File.Exists(SysScrFile) && SameVersion(ExePath, SysScrFile);
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // UAC dibatalkan
        catch (Exception ex) { App.LogError(ex); return false; }
    }

    static bool SameVersion(string a, string b)
    {
        try
        {
            var fa = new FileInfo(a); var fb = new FileInfo(b);
            return fa.Length == fb.Length && FileVersionInfo.GetVersionInfo(a).FileVersion == FileVersionInfo.GetVersionInfo(b).FileVersion;
        }
        catch { return false; }
    }

    static string? Registry(string name)
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        return k?.GetValue(name) as string;
    }

    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint flags);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref int pv, uint flags);

    /// <summary>Coba screensaver sekarang (jalankan /s sebagai proses terpisah).</summary>
    public static void Preview()
    {
        try { Process.Start(new ProcessStartInfo(ExePath, "/s") { UseShellExecute = false }); }
        catch (Exception ex) { App.LogError(ex); }
    }

    // ---------- Desktop & wallpaper ----------

    /// <summary>Nama desktop tempat proses ini berjalan ("Default" = desktop biasa pengguna).</summary>
    static string DesktopName()
    {
        try
        {
            IntPtr d = GetThreadDesktop(GetCurrentThreadId());
            var buf = new byte[512];
            if (GetUserObjectInformation(d, 2 /*UOI_NAME*/, buf, buf.Length, out int needed))
                return System.Text.Encoding.Unicode.GetString(buf, 0, Math.Max(0, needed - 2)).TrimEnd('\0');
        }
        catch { }
        return "?";
    }

    static string? WallpaperPath()
    {
        var sb = new System.Text.StringBuilder(520);
        if (SystemParametersInfo(0x0073 /*SPI_GETDESKWALLPAPER*/, (uint)sb.Capacity, sb, 0) && File.Exists(sb.ToString())) return sb.ToString();
        string transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        return File.Exists(transcoded) ? transcoded : null;
    }

    /// <summary>Wallpaper desktop sebagai brush (mengikuti gaya Fill/Fit/Stretch/Center/Tile), di atas warna latar desktop.</summary>
    static Brush? Wallpaper()
    {
        try
        {
            string? path = WallpaperPath();
            if (path == null) return SolidDesktopColor();
            var bi = new BitmapImage();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = fs; bi.EndInit();
            }
            bi.Freeze();
            string style = Registry("WallpaperStyle") ?? "10", tile = Registry("TileWallpaper") ?? "0";
            var brush = new ImageBrush(bi) { AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
            switch (style)
            {
                case "6": brush.Stretch = Stretch.Uniform; break;          // Fit
                case "2": brush.Stretch = Stretch.Fill; break;             // Stretch
                case "0" when tile == "1":                                  // Tile
                    brush.Stretch = Stretch.None; brush.TileMode = TileMode.Tile;
                    brush.ViewportUnits = BrushMappingMode.Absolute; brush.Viewport = new Rect(0, 0, bi.Width, bi.Height); break;
                case "0": brush.Stretch = Stretch.None; break;             // Center
                default: brush.Stretch = Stretch.UniformToFill; break;    // Fill (10) / Span (22)
            }
            return brush; // Fit/Center: tepi sisanya hitam
        }
        catch (Exception ex) { App.LogError(ex); return SolidDesktopColor(); }
    }

    static SolidColorBrush SolidDesktopColor()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
            var p = (k?.GetValue("Background") as string ?? "0 0 0").Split(' ').Select(byte.Parse).ToArray();
            return new SolidColorBrush(Color.FromRgb(p[0], p[1], p[2]));
        }
        catch { return new SolidColorBrush(Colors.Black); }
    }

    /// <summary>Catatan kecil screensaver (desktop, latar) untuk memeriksa perilaku saat dijalankan Windows.</summary>
    static void Log(string text)
    {
        // Saat dijalankan Windows, proses screensaver bisa punya hak tulis terbatas: coba beberapa lokasi.
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}";
        string err = "";
        foreach (var dir in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sandy Mind", "FotoZoom"),
            Path.Combine(Path.GetTempPath(), "FotoZoom"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Sandy Mind", "FotoZoom"),
        })
        {
            try
            {
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "screensaver.log");
                if (File.Exists(file) && new FileInfo(file).Length > 64 * 1024) File.Delete(file);
                File.AppendAllText(file, line + err + "\r\n");
                return;
            }
            catch (Exception ex) { err += $" [tulis {dir} gagal: {ex.GetType().Name}]"; }
        }
    }

    // ---------- Tangkapan desktop aktif ----------

    static BitmapSource? _deskShot;
    static int _vx, _vy;

    /// <summary>Latar per monitor dari tangkapan desktop (koordinat layar fisik).</summary>
    static Brush? DesktopBrush(RECT r) => _deskShot == null ? null : new ImageBrush(_deskShot)
    {
        ViewboxUnits = BrushMappingMode.Absolute,
        Viewbox = new Rect(r.left - _vx, r.top - _vy, r.right - r.left, r.bottom - r.top),
        Stretch = Stretch.Fill,
    };

    /// <summary>
    /// Windows menjalankan screensaver di desktop terpisah, jadi layar tidak bisa difoto langsung. Sebagai gantinya
    /// jendela-jendela di desktop "Default" digambar satu per satu (PrintWindow, dari bawah ke atas) di atas wallpaper.
    /// </summary>
    static string CaptureDesktop()
    {
        var sw = Stopwatch.StartNew();
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        if (vw <= 0 || vh <= 0) return "capture: ukuran layar 0";
        string diag = "";
        System.Drawing.Bitmap? shot = null;
        var t = new Thread(() =>
        {
            IntPtr def = IntPtr.Zero;
            try
            {
                def = OpenDesktop("Default", 0, false, 0x02000000 /*MAXIMUM_ALLOWED*/);
                if (def == IntPtr.Zero) { diag = "OpenDesktop gagal " + Marshal.GetLastWin32Error(); return; }
                bool onDefault = SetThreadDesktop(def);
                var wins = new List<IntPtr>();
                EnumDesktopWindows(def, (h, _) => { wins.Add(h); return true; }, IntPtr.Zero);

                var bmp = new System.Drawing.Bitmap(vw, vh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                int drawn = 0, failed = 0;
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.Clear(System.Drawing.Color.Black);
                    DrawWallpaper(g, vx, vy);
                    var cls = new System.Text.StringBuilder(64);
                    for (int i = wins.Count - 1; i >= 0; i--) // EnumDesktopWindows: atas → bawah
                    {
                        IntPtr h = wins[i];
                        if (!IsWindowVisible(h) || IsIconic(h)) continue;
                        if (DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out int cloaked, 4) == 0 && cloaked != 0) continue;
                        GetClassName(h, cls, cls.Capacity);
                        string c = cls.ToString();
                        if (c is "Progman" or "WorkerW") continue; // latar desktop: sudah digambar dari wallpaper
                        if (!GetWindowRect(h, out var wr)) continue;
                        int w = wr.right - wr.left, hh = wr.bottom - wr.top;
                        if (w <= 0 || hh <= 0 || (long)w * hh > 64L * 1024 * 1024) continue;
                        if (DwmGetWindowAttribute(h, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, out RECT fb, Marshal.SizeOf<RECT>()) != 0) fb = wr;
                        int fw = fb.right - fb.left, fh = fb.bottom - fb.top;
                        if (fw <= 0 || fh <= 0) continue;
                        using var wb = new System.Drawing.Bitmap(w, hh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                        bool ok;
                        using (var wg = System.Drawing.Graphics.FromImage(wb))
                        {
                            IntPtr dc = wg.GetHdc();
                            ok = PrintWindow(h, dc, 2 /*PW_RENDERFULLCONTENT*/);
                            wg.ReleaseHdc(dc);
                        }
                        if (!ok) { failed++; continue; }
                        bool layered = (GetWindowLong(h, -20) & 0x00080000) != 0;
                        FixAlpha(wb, layered);
                        g.DrawImage(wb, new System.Drawing.Rectangle(fb.left - vx, fb.top - vy, fw, fh),
                            fb.left - wr.left, fb.top - wr.top, fw, fh, System.Drawing.GraphicsUnit.Pixel);
                        drawn++;
                    }
                }
                shot = bmp;
                diag = $"windows={wins.Count} drawn={drawn} failed={failed} setDesk={onDefault}";
            }
            catch (Exception ex) { diag = "capture error " + ex.GetType().Name + ": " + ex.Message; }
            finally { if (def != IntPtr.Zero) CloseDesktop(def); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        if (!t.Join(8000)) return "capture timeout";
        if (shot == null) return diag;

        using (shot)
        {
            string? test = Environment.GetEnvironmentVariable("FOTOZOOM_CAPTURETEST");
            if (!string.IsNullOrEmpty(test)) try { shot.Save(test, System.Drawing.Imaging.ImageFormat.Png); } catch { }
            var data = shot.LockBits(new System.Drawing.Rectangle(0, 0, vw, vh), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                var src = BitmapSource.Create(vw, vh, 96, 96, PixelFormats.Pbgra32, null, data.Scan0, data.Stride * vh, data.Stride);
                src.Freeze();
                _deskShot = src; _vx = vx; _vy = vy;
            }
            finally { shot.UnlockBits(data); }
        }
        return diag + $" {sw.ElapsedMilliseconds}ms";
    }

    /// <summary>
    /// GDI tidak mengisi alfa: jendela biasa dibuat penuh (opak). Jendela berlapis (overlay transparan) memakai alfa
    /// bila PrintWindow mengisinya; bila semuanya nol, jendela itu tidak bisa digambar dengan benar dan dilewati.
    /// </summary>
    static void FixAlpha(System.Drawing.Bitmap b, bool layered)
    {
        var rect = new System.Drawing.Rectangle(0, 0, b.Width, b.Height);
        var d = b.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            int n = d.Stride * b.Height;
            var px = new byte[n];
            Marshal.Copy(d.Scan0, px, 0, n);
            bool anyAlpha = false;
            for (int i = 3; i < n; i += 4) if (px[i] != 0) { anyAlpha = true; break; }
            if (layered && anyAlpha) return;          // alfa asli overlay dipakai apa adanya
            if (layered) { Array.Clear(px, 0, n); }  // overlay tanpa alfa: jangan tutupi desktop dengan kotak hitam
            else for (int i = 3; i < n; i += 4) px[i] = 255;
            Marshal.Copy(px, 0, d.Scan0, n);
        }
        finally { b.UnlockBits(d); }
    }

    /// <summary>Wallpaper ke tiap monitor (gaya Fill/Fit/Stretch/Center; Tile dianggap Fill).</summary>
    static void DrawWallpaper(System.Drawing.Graphics g, int vx, int vy)
    {
        try
        {
            var bg = SolidDesktopColor().Color;
            g.Clear(System.Drawing.Color.FromArgb(bg.R, bg.G, bg.B));
            string? path = WallpaperPath();
            if (path == null) return;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var img = System.Drawing.Image.FromStream(fs);
            string style = Registry("WallpaperStyle") ?? "10";
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            foreach (var m in Monitors())
            {
                double mw = m.right - m.left, mh = m.bottom - m.top, iw = img.Width, ih = img.Height;
                double s = style switch { "6" => Math.Min(mw / iw, mh / ih), "0" => 1, "2" => double.NaN, _ => Math.Max(mw / iw, mh / ih) };
                System.Drawing.RectangleF dst = double.IsNaN(s)
                    ? new System.Drawing.RectangleF(m.left - vx, m.top - vy, (float)mw, (float)mh)
                    : new System.Drawing.RectangleF((float)(m.left - vx + (mw - iw * s) / 2), (float)(m.top - vy + (mh - ih * s) / 2), (float)(iw * s), (float)(ih * s));
                var clip = g.Clip;
                g.SetClip(new System.Drawing.Rectangle(m.left - vx, m.top - vy, (int)mw, (int)mh));
                g.DrawImage(img, dst);
                g.Clip = clip;
            }
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    delegate bool EnumWinProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr OpenDesktop(string name, uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetThreadDesktop(IntPtr h);
    [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desk, EnumWinProc proc, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int max);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT value, int size);

    // ---------- Win32 ----------

    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint threadId);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW")] static extern bool GetUserObjectInformation(IntPtr obj, int index, byte[] info, int length, out int needed);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(uint action, uint param, System.Text.StringBuilder pv, uint flags);

    static RECT PrimaryRect() => Monitors().FirstOrDefault(r => r.left <= 0 && r.top <= 0 && r.right > 0 && r.bottom > 0);

    static List<RECT> Monitors()
    {
        var list = new List<RECT>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) => { list.Add(r); return true; }, IntPtr.Zero);
        return list;
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rc);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
}
