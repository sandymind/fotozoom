using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FotoZoom;

/// <summary>
/// Penampil foto ala Picasa: jendela tanpa bingkai & transparan selebar monitor,
/// foto muncul dengan animasi zoom-in, scroll = zoom ke arah pointer, drag = geser,
/// toolbar muncul saat kursor ke bawah layar.
///
/// Model gerak: setiap frame foto digambar dengan  posisi = M - U * skala + koreksi
///   M = titik jangkar di layar (biasanya posisi pointer)
///   U = titik di "kotak foto" (koordinat 100%, setelah rotasi) yang "ditempel" ke M
/// Karena M dan U tetap selama animasi, titik di bawah pointer tidak bergeser sama sekali
/// saat skala beranimasi. "koreksi" dihaluskan terpisah untuk memusatkan / membatasi tepi.
/// </summary>
public partial class MainWindow : Window
{
    internal static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif", ".ico" };

    const double Smooth = 16;        // kecepatan pelembutan zoom/geser (lebih besar = lebih cepat)
    const double OpenSpeed = 9;      // animasi buka/tutup sedikit lebih santai (~0.35 dtk)
    const double RotateSpeed = 11;   // animasi putar foto
    const double WheelStep = 1.0018; // faktor zoom per unit delta roda (120 = ~1.24x)
    const double FitMargin = 0.92;   // foto "pas layar" menyisakan sedikit tepi
    const double DimLevel = 0.55;    // kegelapan latar tombol D bila pengaturan = transparan

    string _path;
    BitmapSource _bmp;
    GifPlayer? _gif;  // aktif jika foto yang tampil adalah GIF beranimasi
    string[]? _files;
    int _loadVersion;

    double _ow, _oh;   // ukuran asli foto 100% dalam DIP (1 piksel foto = 1 piksel layar)
    double _iw, _ih;   // ukuran "kotak" foto setelah rotasi (sama dengan _ow/_oh atau tertukar)
    double _vw, _vh;   // ukuran viewport (DIP)
    double _fit;       // skala pas layar

    // Keadaan animasi
    double _s = 1, _ts = 1;                 // skala sekarang / target
    double _speed = OpenSpeed;
    Point _m, _u;                           // jangkar layar / titik foto
    double _cx, _cy;                        // koreksi (pemusatan/batas tepi) yang dihaluskan
    double _op, _top;                       // opacity foto
    double _dim, _tdim;                     // kegelapan latar
    int _rot;                               // rotasi target (derajat, kelipatan 90, kumulatif)
    double _ang;                            // rotasi yang sedang tampil (beranimasi menuju _rot)
    bool _closing, _looping, _started;
    TimeSpan _lastFrame;

    // Drag
    bool _down, _dragMoved, _downOnPhoto;
    Point _downPos;

    // Toolbar & slideshow
    bool _barShown, _playing;
    readonly DispatcherTimer _barHide = new() { Interval = TimeSpan.FromMilliseconds(700) };
    readonly DispatcherTimer _slide = new();

    public MainWindow(string path)
    {
        InitializeComponent();
        Store.Load();
        _path = path;
        _bmp = SetImage(LoadImage(path), path); // sinkron agar jendela langsung tampil bersama fotonya
        _tdim = Store.Dim;
        Closed += (_, _) => { _gif?.Stop(); _slide.Stop(); };

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => BeginOpen();
        SizeChanged += (_, _) => OnViewportChanged();
        MouseWheel += OnWheel;
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonUp += (_, e) => { if (!OverBar()) BeginClose(); };
        MouseLeave += (_, _) => ShowBar(false);
        KeyDown += OnKey;
        Deactivated += (_, _) => _down = false;

        _barHide.Tick += (_, _) => { _barHide.Stop(); if (!OverBar() && !MoreMenu.IsOpen && !PlayMenu.IsOpen) ShowBar(false); };
        _slide.Tick += (_, _) => _ = Step(+1, fromSlideshow: true);
        WireToolbar();
        if (Environment.GetEnvironmentVariable("FOTOZOOM_SELFTEST") is { Length: > 0 } st) Loaded += (_, _) => _ = SelfTest(st);
    }

    /// <summary>
    /// Uji otomatis tanpa mouse (dipakai saat pengembangan): FOTOZOOM_SELFTEST="folder_output;aksi1,aksi2,..."
    /// Setiap aksi dijalankan lalu layar direkam ke folder_output\NN-aksi.png.
    /// </summary>
    async Task SelfTest(string spec)
    {
        _selfTesting = true; // klik pengguna selama uji tidak menutup penampil
        var parts = spec.Split(';');
        string outDir = parts[0];
        Directory.CreateDirectory(outDir);
        await Task.Delay(1500);
        int n = 0;
        foreach (var a in parts.Length > 1 ? parts[1].Split(',') : [])
        {
            try {
            switch (a)
            {
                case "bar": ShowBar(true); break;
                case "rotr": Rotate(+1); break;
                case "rotl": Rotate(-1); break;
                case "star": ToggleStar(); break;
                case "zoomin": ZoomTo(_ts * 1.25, Center); break;
                case "ratio": ToggleRatio(Center); break;
                case "next": await Step(+1); break;
                case "play": ToggleSlideshow(); break;
                case "more": BtnMore.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); break;
                case "esc": MoreMenu.IsOpen = false; break;
                case "settings": Dispatcher.BeginInvoke(new Action(OpenSettings)); break;
                case "about": Dispatcher.BeginInvoke(new Action(() => new AboutWindow { Owner = this }.ShowDialog())); break;
                case "qris": Dispatcher.BeginInvoke(new Action(() => { var a = new AboutWindow { Owner = this }; a.ContentRendered += (_, _) => a.Dispatcher.BeginInvoke(new Action(a.OpenQris)); a.ShowDialog(); })); break;
                case "wait": break;
                case "delask": Dispatcher.BeginInvoke(new Action(() => _ = DeleteCurrent())); break;
                case "cancel": foreach (Window w in OwnedWindows) w.Close(); break;
                case "del": await DeleteCurrent(skipConfirm: true); break;
                case var s when s.StartsWith("pick"): await GoTo(int.Parse(s.Substring(4))); break;
                case var s when s.StartsWith("show:"): SlideshowWindow.IgnoreMouse = true; StartStyledSlideshow((SlideStyle)Enum.Parse(typeof(SlideStyle), s.Substring(5)), music: false); break;
                case "playmenu": BtnPlayMode.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); break;
                case "closemenu": PlayMenu.IsOpen = false; break;
                case "endshow": _show?.Finish(); break;
                case var s when s.StartsWith("wait") && s.Length > 4: await Task.Delay(int.Parse(s.Substring(4)) * 1000 - 900); break;
            }
            } catch (Exception ex) { App.LogError(ex); }
            await Task.Delay(a == "play" ? 5200 : 900);
            try
            {
                using var bmp = new System.Drawing.Bitmap(1920, 1080);
                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(0, 0, 0, 0, bmp.Size);
                bmp.Save(Path.Combine(outDir, $"{++n:00}-{a.Replace(':', '_')}.png"));
            }
            catch (Exception ex) { App.LogError(ex); }
        }
        foreach (Window w in OwnedWindows) w.Close();
        SlideshowWindow.IgnoreMouse = false;
        _selfTesting = false;
        BeginClose();
    }

    // ---------- Jendela: tutupi seluruh monitor tempat pointer berada ----------

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        GetCursorPos(out var p);
        var mon = MonitorFromPoint(p, 2 /*MONITOR_DEFAULTTONEAREST*/);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(mon, ref mi);
        var r = mi.rcMonitor;
        SetWindowPos(hwnd, IntPtr.Zero, r.left, r.top, r.right - r.left, r.bottom - r.top, 0x0014 /*NOZORDER|NOACTIVATE*/);
        WindowState = WindowState.Maximized; // maksimal di monitor itu, termasuk menutupi taskbar
    }

    void BeginOpen()
    {
        _vw = ActualWidth; _vh = ActualHeight;
        UpdateImageSize();
        _fit = FitScale();

        // Mulai kecil di posisi pointer (biasanya tempat file di-double-click), lalu membesar ke tengah.
        Point c = CursorLocal() ?? new Point(_vw / 2, _vh / 2);
        _m = c;
        _u = new Point(_iw / 2, _ih / 2);
        _s = _fit * 0.05;
        _ts = _fit;
        _cx = _cy = 0;
        _op = 0; _top = 1;
        _started = true;
        Activate();
        Focus();
        Render();
        StartLoop();
        _ = InitFilmstrip();
    }

    void OnViewportChanged()
    {
        if (!_started) return;
        bool wasFit = Math.Abs(_ts - _fit) < 1e-6;
        _vw = ActualWidth; _vh = ActualHeight;
        _fit = FitScale();
        if (wasFit) _ts = _fit;
        SizeStrip();
        StartLoop();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        double rel = _iw > 0 ? _s * _iw : 0;
        UpdateImageSize();
        if (rel > 0) { _s = rel / _iw; _ts = _s; }
        OnViewportChanged();
    }

    void UpdateImageSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _ow = _bmp.PixelWidth / dpi.DpiScaleX;
        _oh = _bmp.PixelHeight / dpi.DpiScaleY;
        Photo.Width = _ow;
        Photo.Height = _oh;
        UpdateBox();
    }

    void UpdateBox()
    {
        bool sideways = Store.Mod360(_rot) % 180 != 0;
        _iw = sideways ? _oh : _ow;
        _ih = sideways ? _ow : _oh;
    }

    double FitScale() => Math.Min(1.0, Math.Min(_vw * FitMargin / _iw, _vh * FitMargin / _ih));
    double MinScale => _fit * 0.2;
    double MaxScale => Math.Max(_fit * 2, 20.0);

    // ---------- Loop animasi per frame ----------

    void StartLoop()
    {
        if (_looping) return;
        _looping = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    void StopLoop()
    {
        if (!_looping) return;
        _looping = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return; // event bisa terpanggil >1x per frame
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min((now - _lastFrame).TotalSeconds, 0.05);
        _lastFrame = now;
        double k = 1 - Math.Exp(-_speed * dt);

        // Skala dihaluskan di ruang log agar zoom terasa rata (tiap langkah = persentase sama).
        _s = Math.Exp(Math.Log(_s) + (Math.Log(_ts) - Math.Log(_s)) * k);
        _ang += (_rot - _ang) * (1 - Math.Exp(-RotateSpeed * dt));

        // Koreksi pemusatan/batas tepi dihaluskan terpisah (memberi efek pegas saat drag melewati tepi).
        double fx = _m.X - _u.X * _s, fy = _m.Y - _u.Y * _s;
        double wx = ConstrainX(fx, _s) - fx, wy = ConstrainY(fy, _s) - fy;
        double kc = _down && _dragMoved ? k * 0.35 : k;
        _cx += (wx - _cx) * kc;
        _cy += (wy - _cy) * kc;

        _op += (_top - _op) * k;
        _dim += (_tdim - _dim) * k;

        Render();

        if (_closing && _op < 0.015)
        {
            StopLoop();
            Close();
            return;
        }

        bool settled = Math.Abs(Math.Log(_s / _ts)) < 1e-4
                       && Math.Abs(wx - _cx) < 0.05 && Math.Abs(wy - _cy) < 0.05
                       && Math.Abs(_top - _op) < 0.002 && Math.Abs(_tdim - _dim) < 0.002
                       && Math.Abs(_rot - _ang) < 0.05
                       && !_down;
        if (settled)
        {
            _s = _ts; _op = _top; _dim = _tdim; _ang = _rot;
            Render();
            StopLoop();
        }
    }

    void Render()
    {
        double x = _m.X - _u.X * _s + _cx;
        double y = _m.Y - _u.Y * _s + _cy;
        double w = _iw * _s, h = _ih * _s;

        // Putar foto di sekitar titik tengahnya, lalu tempatkan kotak hasil putaran di layar.
        var m = Matrix.Identity;
        m.Translate(-_ow / 2, -_oh / 2);
        m.Rotate(_ang);
        m.Translate(_iw / 2, _ih / 2);
        m.Scale(_s, _s);
        m.Translate(x, y);
        Xf.Matrix = m;
        Photo.Opacity = _op;
        Backdrop.Opacity = Math.Max(1.6 / 255, _dim * Math.Min(1, _op * 1.2));

        if (Shadow.Visibility == Visibility.Visible)
        {
            // Bayangan dipotong ke area layar (+tepi) supaya efek blur tidak menggambar tekstur raksasa saat zoom besar.
            const double pad = 80;
            double l = Math.Max(x, -pad), t = Math.Max(y, -pad);
            double r = Math.Min(x + w, _vw + pad), b = Math.Min(y + h, _vh + pad);
            bool rotating = Math.Abs(_rot - _ang) > 0.5;
            if (r > l && b > t && !rotating)
            {
                Canvas.SetLeft(Shadow, l); Canvas.SetTop(Shadow, t);
                Shadow.Width = r - l; Shadow.Height = b - t;
                Shadow.Opacity = Math.Pow(_op, 6); // muncul belakangan agar tidak terlihat kotak hitam saat fade
            }
            else Shadow.Opacity = 0;
        }
    }

    double ConstrainX(double x, double s) => Constrain(x, _iw * s, _vw, s);
    double ConstrainY(double y, double s) => Constrain(y, _ih * s, _vh, s);

    double Constrain(double pos, double size, double view, double s)
    {
        if (s <= _fit * 1.001) return (view - size) / 2;     // pas layar atau lebih kecil: pusatkan
        if (size <= view) return Clamp(pos, 0, view - size); // masih muat: bebas, asal tetap di dalam layar
        return Clamp(pos, view - size, 0);              // lebih besar dari layar: jangan ada celah di tepi
    }

    /// <summary>Tetapkan jangkar baru di titik layar p tanpa membuat foto melompat.</summary>
    void Anchor(Point p)
    {
        double x = _m.X - _u.X * _s + _cx;
        double y = _m.Y - _u.Y * _s + _cy;
        _m = p;
        _u = new Point((p.X - x) / _s, (p.Y - y) / _s);
        _cx = _cy = 0;
    }

    void ZoomTo(double target, Point at)
    {
        if (_closing) return;
        // Scroll beruntun di titik yang sama: pertahankan titik foto yang sama, jangan pasang ulang jangkar.
        // (Memasang ulang saat koreksi tepi sedang aktif akan membuat titik di bawah pointer pelan-pelan bergeser.)
        if ((at - _m).Length > 1.5 || !_looping) Anchor(at);
        _speed = Smooth;
        _ts = Clamp(target, MinScale, MaxScale);
        ShowHud($"{Math.Round(_ts * 100)}%"); // skala 1.0 = 1 piksel foto per 1 piksel layar
        StartLoop();
    }

    Point Center => new(_vw / 2, _vh / 2);

    /// <summary>Pas layar &lt;-&gt; ukuran asli (atau 2x pas layar jika foto kecil).</summary>
    void ToggleRatio(Point at)
    {
        double zoomIn = _fit < 0.95 ? 1.0 : _fit * 2;
        ZoomTo(Math.Abs(_ts - _fit) < 1e-3 ? zoomIn : _fit, at);
    }

    // ---------- Rotasi & bintang (disimpan oleh FotoZoom, file asli tidak diubah) ----------

    void Rotate(int dir)
    {
        if (_closing) return;
        bool atFit = Math.Abs(_ts - _fit) < 1e-3;
        double x = _m.X - _u.X * _s + _cx, y = _m.Y - _u.Y * _s + _cy;
        var center = new Point(x + _iw * _s / 2, y + _ih * _s / 2);

        _rot += dir * 90;
        UpdateBox();
        _m = center;
        _u = new Point(_iw / 2, _ih / 2); // putaran di sekitar titik tengah foto
        _cx = _cy = 0;
        _fit = FitScale();
        _ts = atFit ? _fit : Clamp(_ts, MinScale, MaxScale);
        _speed = RotateSpeed;
        Store.SetRotation(_path, _rot);
        int ci = CurrentIndex();
        if (ci >= 0 && ci < _thumbs.Length) _thumbs[ci].Angle = Store.Mod360(_rot);
        StartLoop();
    }

    void ToggleStar()
    {
        bool star = !Store.IsStarred(_path);
        Store.SetStar(_path, star);
        UpdateStarButton();
        ShowHud(star ? "★  Diberi bintang" : "Bintang dihapus");
    }

    void UpdateStarButton()
    {
        bool star = Store.IsStarred(_path);
        BtnStar.Content = star ? "" : "";
        BtnStar.Foreground = star ? new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3D)) : null;
        if (!star) BtnStar.ClearValue(ForegroundProperty);
        BtnStar.ToolTip = star ? "Hapus bintang (S)" : "Beri bintang (S)";
    }

    // ---------- Slideshow ----------

    void ToggleSlideshow()
    {
        if (_playing) { StopSlideshow(); return; }
        if (Store.Style != SlideStyle.Normal) { StartStyledSlideshow(Store.Style); return; }
        {
            _files ??= ListFolder(_path);
            if (_files.Length < 2) { ShowHud("Hanya ada satu foto di folder ini"); return; }
            _playing = true;
            _slide.Interval = TimeSpan.FromSeconds(Store.SlideSeconds);
            _slide.Start();
            BtnPlay.Content = "";
            BtnPlay.ToolTip = "Jeda slideshow (F5)";
            ShowHud($"Slideshow · tiap {Store.SlideSeconds:0} detik");
            ShowBar(false);
        }
    }

    SlideshowWindow? _show;

    /// <summary>Slideshow bergaya (Ken Burns / Bingkai / Meja / Irama) di jendela layar penuh sendiri.</summary>
    void StartStyledSlideshow(SlideStyle style, bool? music = null)
    {
        if (_closing || _show != null) return;
        _files ??= ListFolder(_path);
        if (_files.Length == 0) return;
        ShowBar(false);
        var w = new SlideshowWindow(_files, Math.Max(0, CurrentIndex()), style, music ?? Store.Music) { Owner = this };
        _show = w;
        // Viewer di belakang disembunyikan (penting untuk latar transparan: yang terlihat harus desktop).
        w.ContentRendered += (_, _) => Opacity = 0;
        w.Closed += (_, _) =>
        {
            Opacity = 1;
            _show = null;
            _ = GoTo(w.CurrentIndex); // kembali ke foto terakhir yang tampil
            Activate();
        };
        w.Show();
    }

    void UpdatePlayMenu()
    {
        var items = new (MenuItem mi, SlideStyle st)[]
        {
            (MiStyleNormal, SlideStyle.Normal), (MiStyleKenBurns, SlideStyle.KenBurns), (MiStyleFrame, SlideStyle.Frame),
            (MiStyleTable, SlideStyle.Table), (MiStyleRhythm, SlideStyle.Rhythm),
        };
        foreach (var (mi, st) in items) mi.Tag = Store.Style == st ? "\uE73E" : "";
        MiMusic.Tag = Store.Music ? "\uE73E" : "";
        MiMusic.Header = Store.Music ? "Musik latar (YouTube / Spotify): nyala" : "Musik latar (YouTube / Spotify): mati";
    }

    void PickStyle(SlideStyle st)
    {
        Store.Style = st;
        Store.SaveSettings();
        UpdatePlayMenu();
        if (_playing) StopSlideshow();
        if (st == SlideStyle.Normal) ToggleSlideshow();
        else StartStyledSlideshow(st);
    }

    void StopSlideshow()
    {
        if (!_playing) return;
        _playing = false;
        _slide.Stop();
        BtnPlay.Content = "";
        BtnPlay.ToolTip = "Putar slideshow (F5)";
        ShowHud("Slideshow dijeda");
    }

    // ---------- Toolbar ----------

    void WireToolbar()
    {
        BtnRatio.Click += (_, _) => ToggleRatio(Center);
        BtnZoomIn.Click += (_, _) => ZoomTo(_ts * 1.25, Center);
        BtnZoomOut.Click += (_, _) => ZoomTo(_ts / 1.25, Center);
        BtnPrev.Click += (_, _) => _ = Step(-1);
        BtnNext.Click += (_, _) => _ = Step(+1);
        BtnPlay.Click += (_, _) => ToggleSlideshow();
        BtnRotL.Click += (_, _) => Rotate(-1);
        BtnRotR.Click += (_, _) => Rotate(+1);
        BtnStar.Click += (_, _) => ToggleStar();
        BtnDelete.Click += (_, _) => _ = DeleteCurrent();
        BtnMore.Click += (_, _) =>
        {
            MoreMenu.PlacementTarget = BtnMore;
            MoreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            MoreMenu.VerticalOffset = -8;
            MoreMenu.IsOpen = true;
        };
        MoreMenu.Closed += (_, _) => { if (!OverBar()) _barHide.Start(); };
        BtnPlayMode.Click += (_, _) =>
        {
            UpdatePlayMenu();
            PlayMenu.PlacementTarget = BtnPlayMode;
            PlayMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            PlayMenu.VerticalOffset = -8;
            PlayMenu.IsOpen = true;
        };
        PlayMenu.Closed += (_, _) => { if (!OverBar()) _barHide.Start(); };
        MiStyleNormal.Click += (_, _) => PickStyle(SlideStyle.Normal);
        MiStyleKenBurns.Click += (_, _) => PickStyle(SlideStyle.KenBurns);
        MiStyleFrame.Click += (_, _) => PickStyle(SlideStyle.Frame);
        MiStyleTable.Click += (_, _) => PickStyle(SlideStyle.Table);
        MiStyleRhythm.Click += (_, _) => PickStyle(SlideStyle.Rhythm);
        MiMusic.Click += (_, _) => { Store.Music = !Store.Music; Store.SaveSettings(); UpdatePlayMenu(); ShowHud(Store.Music ? "Musik latar nyala" : "Slideshow tanpa musik"); };
        MiPrint.Click += (_, _) => PrintPhoto();
        MiOpenWith.Click += (_, _) => OpenWith();
        MiEmail.Click += async (_, _) => await EmailPhoto();
        MiFolder.Click += (_, _) => ShowInFolder();
        MiSettings.Click += (_, _) => OpenSettings();
        MiAbout.Click += (_, _) => new AboutWindow { Owner = this }.ShowDialog();
    }

    bool OverBar() => _barShown && Dock.IsMouseOver;

    // ---------- Filmstrip ----------

    ThumbItem[] _thumbs = [];
    ScrollViewer? _stripScroll;
    double _stripTarget;
    bool _stripAnimating;
    const double SlotWidth = 76;

    /// <summary>Daftar foto di folder dibaca di latar, lalu filmstrip diisi (thumbnail dimuat saat terlihat).</summary>
    async Task InitFilmstrip()
    {
        string dir0 = _path;
        string[] files;
        try { files = await Task.Run(() => ListFolder(dir0)); }
        catch { return; }
        if (_closing) return;
        _files = files;
        _thumbs = files.Select((f, i) => new ThumbItem(f, i)).ToArray();
        Strip.ItemsSource = _thumbs;
        StripBox.Visibility = _thumbs.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        Strip.PreviewMouseWheel += (_, e) =>
        {
            // Roda mouse di atas filmstrip = geser daftar, bukan zoom foto.
            ScrollStripTo(_stripTarget - e.Delta * 0.9, animate: true);
            e.Handled = true;
        };
        Strip.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is ThumbItem t) _ = GoTo(t.Index);
        };
        SizeStrip();
        Strip.UpdateLayout();
        MarkCurrentThumb(animate: false);
    }

    void SizeStrip()
    {
        if (_thumbs.Length == 0) return;
        Strip.Width = Math.Max(SlotWidth, Math.Min(_thumbs.Length * SlotWidth, Math.Floor(_vw * 0.72 / SlotWidth) * SlotWidth));
    }

    void MarkCurrentThumb(bool animate = true)
    {
        int idx = CurrentIndex();
        foreach (var t in _thumbs) t.IsCurrent = t.Index == idx;
        if (idx >= 0) ScrollStripTo(idx * SlotWidth + SlotWidth / 2 - Strip.Width / 2, animate);
    }

    void ScrollStripTo(double offset, bool animate)
    {
        _stripScroll ??= FindChild<ScrollViewer>(Strip);
        if (_stripScroll == null) return;
        double max = Math.Max(0, _thumbs.Length * SlotWidth - Strip.Width);
        _stripTarget = Clamp(offset, 0, max);
        if (!animate) { _stripScroll.ScrollToHorizontalOffset(_stripTarget); return; }
        if (_stripAnimating) return;
        _stripAnimating = true;
        CompositionTarget.Rendering += AnimateStrip;
    }

    void AnimateStrip(object? sender, EventArgs e)
    {
        if (_stripScroll == null) return;
        double cur = _stripScroll.HorizontalOffset;
        double next = cur + (_stripTarget - cur) * 0.2;
        if (Math.Abs(_stripTarget - next) < 0.5) next = _stripTarget;
        _stripScroll.ScrollToHorizontalOffset(next);
        if (next == _stripTarget)
        {
            _stripAnimating = false;
            CompositionTarget.Rendering -= AnimateStrip;
        }
    }

    static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }

    void ShowBar(bool show)
    {
        if (show == _barShown) { if (show) _barHide.Stop(); return; }
        if (!show && (MoreMenu.IsOpen || PlayMenu.IsOpen)) return;
        _barShown = show;
        _barHide.Stop();
        Dock.IsHitTestVisible = show;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(show ? 170 : 220);
        Dock.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, dur) { EasingFunction = ease });
        BarShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(show ? 0 : 18, dur) { EasingFunction = ease });
    }

    void UpdateBarHover(Point p)
    {
        if (_selfTesting) return; // mouse pengguna sungguhan tidak mengganggu uji otomatis
        if (_closing || (_down && _dragMoved)) { ShowBar(false); return; }
        bool near = p.Y >= _vh - (Dock.ActualHeight + 60) || OverBar();
        if (near) ShowBar(true);
        else if (_barShown && !_barHide.IsEnabled) _barHide.Start();
    }

    // ---------- Menu "lainnya" ----------

    void PrintPhoto()
    {
        var pd = new PrintDialog();
        if (pd.ShowDialog() != true) return;
        double pw = pd.PrintableAreaWidth, ph = pd.PrintableAreaHeight;
        var img = new Image
        {
            Source = _bmp,
            Stretch = Stretch.Uniform,
            LayoutTransform = new RotateTransform(Store.Mod360(_rot)),
            Margin = new Thickness(36),
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var page = new Grid { Width = pw, Height = ph, Background = Brushes.White };
        page.Children.Add(img);
        page.Measure(new Size(pw, ph));
        page.Arrange(new Rect(0, 0, pw, ph));
        page.UpdateLayout();
        pd.PrintVisual(page, "FotoZoom - " + Path.GetFileName(_path));
        ShowHud("Dikirim ke printer");
    }

    void OpenWith()
    {
        try
        {
            // Dialog "Buka dengan" bawaan Windows.
            Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + _path) { UseShellExecute = false });
        }
        catch (Exception ex) { ShowHud("Gagal: " + ex.Message); }
    }

    async Task EmailPhoto()
    {
        ShowHud("Membuka aplikasi email…");
        var hwnd = new WindowInteropHelper(this).Handle;
        bool ok = await Mail.SendAsync(_path, hwnd);
        if (!ok)
        {
            // Tidak ada aplikasi email desktop: tunjukkan filenya agar bisa dilampirkan manual.
            ShowInFolder();
            ShowHud("Aplikasi email tidak ditemukan · lampirkan file ini secara manual");
        }
    }

    void ShowInFolder()
    {
        try { Process.Start("explorer.exe", $"/select,\"{_path}\""); }
        catch (Exception ex) { ShowHud("Gagal: " + ex.Message); }
    }

    void OpenSettings()
    {
        var w = new SettingsWindow { Owner = this };
        w.Changed += () =>
        {
            _tdim = Store.Dim;
            Shadow.Visibility = Store.Shadow && !HasAlpha(_path) ? Visibility.Visible : Visibility.Collapsed;
            if (_playing) _slide.Interval = TimeSpan.FromSeconds(Store.SlideSeconds);
            StartLoop();
        };
        w.ShowDialog();
    }

    // ---------- Input ----------

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        ZoomTo(_ts * Math.Pow(WheelStep, e.Delta), e.GetPosition(this));
        e.Handled = true;
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_closing || OverBar()) return;
        var p = e.GetPosition(this);
        if (e.ClickCount == 2 && IsOnPhoto(p))
        {
            // Double-click: pas layar <-> 100%, berjangkar di pointer.
            ToggleRatio(p);
            _down = false;
            return;
        }
        _down = true;
        _dragMoved = false;
        _downPos = p;
        _downOnPhoto = IsOnPhoto(p);
        if (_downOnPhoto)
        {
            Anchor(p);
            CaptureMouse();
        }
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        UpdateBarHover(p);
        if (!_down || !_downOnPhoto) return;
        if (!_dragMoved && (p - _downPos).Length < 3) return;
        _dragMoved = true;
        _speed = Smooth;
        _m = p; // titik foto U tetap menempel di pointer
        Cursor = Cursors.SizeAll;
        StartLoop();
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_down) return;
        _down = false;
        ReleaseMouseCapture();
        Cursor = null;
        if (!_downOnPhoto && !_dragMoved && !IsOnPhoto(e.GetPosition(this)) && !OverBar())
            BeginClose(); // klik di area transparan = tutup, seperti Picasa
        else
            StartLoop(); // biarkan pegas mengembalikan foto bila digeser melewati tepi
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                if (_playing) StopSlideshow(); else BeginClose();
                break;
            case Key.Right: case Key.Down: case Key.PageDown: case Key.Space: _ = Step(+1); break;
            case Key.Left: case Key.Up: case Key.PageUp: case Key.Back: _ = Step(-1); break;
            case Key.Add: case Key.OemPlus: ZoomTo(_ts * 1.25, Center); break;
            case Key.Subtract: case Key.OemMinus: ZoomTo(_ts / 1.25, Center); break;
            case Key.D0: case Key.NumPad0: ZoomTo(_fit, Center); break;
            case Key.D1: case Key.NumPad1: ZoomTo(1.0, Center); break;
            case Key.R when ctrl: Rotate(shift ? -1 : +1); break;
            case Key.P when ctrl: PrintPhoto(); break;
            case Key.S when !ctrl: ToggleStar(); break;
            case Key.F5: ToggleSlideshow(); break;
            case Key.Delete: _ = DeleteCurrent(); break;
            case Key.D:
                _tdim = _tdim > 0 ? 0 : (Store.Dim > 0 ? Store.Dim : DimLevel);
                StartLoop();
                break;
            default: return;
        }
        e.Handled = true;
    }

    bool IsOnPhoto(Point p)
    {
        double x = _m.X - _u.X * _s + _cx, y = _m.Y - _u.Y * _s + _cy;
        return p.X >= x && p.Y >= y && p.X <= x + _iw * _s && p.Y <= y + _ih * _s;
    }

    bool _selfTesting;

    void BeginClose()
    {
        if (_closing || _selfTesting) return;
        _slide.Stop();
        ShowBar(false);
        Anchor(Center);
        _closing = true;
        _speed = OpenSpeed;
        _ts = _s * 0.75;
        _top = 0;
        _tdim = 0;
        StartLoop();
    }

    // ---------- Hapus ke Recycle Bin ----------

    bool _deleting;

    async Task DeleteCurrent(bool skipConfirm = false)
    {
        if (_closing || _deleting) return;
        string path = _path;
        string name = Path.GetFileName(path);
        _files ??= ListFolder(path);
        int idx = CurrentIndex();

        if (Store.ConfirmDelete && !skipConfirm)
        {
            var thumb = idx >= 0 && idx < _thumbs.Length ? _thumbs[idx].Image : null;
            var dlg = new ConfirmDeleteWindow(name, thumb) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            if (dlg.DontAskAgain) { Store.ConfirmDelete = false; Store.SaveSettings(); }
        }

        _deleting = true;
        try
        {
            _gif?.Stop();
            var result = RecycleBin.Send(path, new WindowInteropHelper(this).Handle);
            if (result != RecycleBin.Result.Recycled)
            {
                _gif?.Start();
                if (result == RecycleBin.Result.Failed) ShowHud("Gagal menghapus " + name);
                return;
            }
            Store.Forget(path);

            // Foto lama mengecil dan memudar, lalu foto berikutnya masuk.
            Anchor(Center);
            _speed = OpenSpeed;
            _ts = _s * 0.6;
            _top = 0;
            StartLoop();

            // Keluarkan dari daftar folder dan filmstrip.
            if (idx >= 0)
            {
                _files = _files.Where((_, i) => i != idx).ToArray();
                if (_thumbs.Length > idx)
                {
                    _thumbs = _thumbs.Where(t => t.Index != idx).ToArray();
                    for (int i = 0; i < _thumbs.Length; i++) _thumbs[i].Index = i;
                    Strip.ItemsSource = _thumbs;
                    StripBox.Visibility = _thumbs.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
                    SizeStrip();
                }
            }

            await Task.Delay(260);
            if (_files.Length == 0)
            {
                ShowHud("Dipindahkan ke Recycle Bin · folder kosong");
                BeginClose();
                return;
            }
            await GoTo(Math.Max(0, Math.Min(idx, _files.Length - 1)));
            ShowHud("Dipindahkan ke Recycle Bin");
        }
        finally { _deleting = false; }
    }

    // ---------- Foto sebelumnya / berikutnya di folder yang sama ----------
    async Task Step(int dir, bool fromSlideshow = false)
    {
        if (_closing) return;
        _files ??= ListFolder(_path);
        if (_files.Length < 2) return;
        int idx = CurrentIndex();
        await GoTo(((idx < 0 ? 0 : idx) + dir + _files.Length) % _files.Length, fromSlideshow);
    }

    int CurrentIndex() =>
        _files == null ? -1 : Array.FindIndex(_files, f => string.Equals(f, _path, StringComparison.OrdinalIgnoreCase));

    async Task GoTo(int idx, bool fromSlideshow = false)
    {
        if (_closing || _files == null || idx < 0 || idx >= _files.Length) return;
        if (idx == CurrentIndex()) return;
        if (_playing && !fromSlideshow) { _slide.Stop(); _slide.Start(); } // navigasi manual: mulai hitung ulang
        string next = _files[idx];
        _path = next;
        MarkCurrentThumb(); // filmstrip langsung pindah, tanpa menunggu foto selesai dimuat
        int ver = ++_loadVersion;

        LoadedImage img;
        try { img = await Task.Run(() => LoadImage(next)); }
        catch { ShowHud("Tidak bisa membuka " + Path.GetFileName(next)); return; }
        if (ver != _loadVersion || _closing) return;

        _bmp = SetImage(img, next);
        UpdateImageSize();
        _fit = FitScale();
        _m = Center;
        _u = new Point(_iw / 2, _ih / 2);
        _cx = _cy = 0;
        _s = _fit * 0.9; _ts = _fit;
        _speed = OpenSpeed;
        _op = 0; _top = 1;
        if (!fromSlideshow) ShowHud($"{idx + 1} / {_files.Length}   {Path.GetFileName(next)}");
        Render();
        StartLoop();
    }

    static string[] ListFolder(string path)
    {
        var dir = Path.GetDirectoryName(path)!;
        var files = Directory.EnumerateFiles(dir).Where(f => Exts.Contains(Path.GetExtension(f))).ToList();
        files.Sort(StrCmpLogicalW); // urutan seperti Explorer (foto2 sebelum foto10)
        return files.ToArray();
    }

    // ---------- Util ----------

    void ShowHud(string text)
    {
        HudText.Text = text;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1300))));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1700))));
        Hud.BeginAnimation(OpacityProperty, a);
    }

    Point? CursorLocal()
    {
        if (!GetCursorPos(out var p)) return null;
        try { return PointFromScreen(new Point(p.X, p.Y)); } catch { return null; }
    }

    static bool HasAlpha(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".gif" or ".ico" or ".webp" or ".tif" or ".tiff";

    sealed class LoadedImage(BitmapSource still, GifData? gif)
    {
        public BitmapSource Still { get; } = still;
        public GifData? Gif { get; } = gif;
    }

    /// <summary>Pasang foto ke layar (thread UI). GIF beranimasi diputar lewat GifPlayer.</summary>
    BitmapSource SetImage(LoadedImage img, string path)
    {
        _gif?.Stop();
        _gif = null;
        BitmapSource shown = img.Still;
        if (img.Gif != null)
        {
            _gif = new GifPlayer(img.Gif);
            shown = _gif.Bitmap;
            _gif.Start();
        }
        Photo.Source = shown;
        Shadow.Visibility = Store.Shadow && !HasAlpha(path) ? Visibility.Visible : Visibility.Collapsed;
        _rot = Store.GetRotation(path);
        _ang = _rot;
        _path = path;
        UpdateStarButton();
        return shown;
    }

    static LoadedImage LoadImage(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = dec.Frames[0];

        var gif = GifData.TryDecode(dec);
        if (gif != null) return new LoadedImage(frame, gif);

        // Rotasi EXIF (foto HP sering disimpan miring dengan tanda orientasi).
        int orient = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata md && md.GetQuery("System.Photo.Orientation") is ushort o) orient = o;
        }
        catch { /* format tanpa metadata */ }

        BitmapSource result = orient switch
        {
            3 => new TransformedBitmap(frame, new RotateTransform(180)),
            6 => new TransformedBitmap(frame, new RotateTransform(90)),
            8 => new TransformedBitmap(frame, new RotateTransform(270)),
            _ => frame,
        };
        if (!result.IsFrozen) result.Freeze();
        return new LoadedImage(result, null);
    }

    static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

    // ---------- Win32 ----------

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
}
