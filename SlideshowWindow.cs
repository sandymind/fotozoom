using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FotoZoom;

enum SlideStyle { Normal, KenBurns, Frame, Table, Rhythm }
enum SaverBg { Black, Desktop, Wallpaper }

/// <summary>
/// Slideshow layar penuh bergaya. Satu jam animasi (_t) menggerakkan semua efek tiap frame,
/// jadi jeda (Spasi) benar-benar membekukan gerakan.
///   KenBurns : foto memenuhi layar, zoom + geser perlahan, crossfade.
///   Frame    : foto utuh berbingkai putih di atas latar warna foto yang diburamkan, crossfade lembut.
///   Table    : foto cetak berjatuhan dan menumpuk di atas meja.
///   Rhythm   : seperti Ken Burns, tapi pergantian & denyut mengikuti ketukan musik yang sedang diputar.
/// </summary>
sealed class SlideshowWindow : Window
{
    public static bool IgnoreMouse; // dipakai uji otomatis

    public int CurrentIndex => _shownIndex;

    readonly string[] _files;
    readonly SlideStyle _style;
    readonly bool _music;
    readonly double _interval;
    readonly bool _clear; // latar transparan: desktop terlihat di belakang foto
    readonly Random _rng = new();

    readonly Grid _root = new();
    readonly Canvas _stage = new() { ClipToBounds = true };
    readonly ScaleTransform _pulseXf = new();
    readonly Border _titleBox, _hintBox;
    readonly TextBlock _title = new(), _hint = new();

    double _w, _h, _dpi = 1;
    double _t, _slideStart = -100;
    TimeSpan _last;
    bool _paused, _closing, _started;
    int _shownIndex, _loadingIndex = -1;
    Task<Picture?>? _loading;
    Picture? _ready;
    int _readyIndex = -1;

    /// <summary>Foto yang sudah diturunkan resolusinya untuk layar, plus ukuran asli (setelah diputar) untuk batas zoom.</summary>
    sealed class Picture
    {
        public BitmapSource Bmp = null!;
        public int Ow, Oh;
        public BitmapSource? Backdrop; // latar buram halus; null untuk gambar transparan
        public bool Transparent;
    }

    BeatMeter? _beat;
    bool _weStartedMusic;
    double _pulse, _titleCheckAt, _hintUntil, _titleUntil, _cursorIdle;
    string? _lastTitle;

    sealed class Slide
    {
        public FrameworkElement El = null!;
        public double Start, Dur, Fade;
        public double Iw, Ih, Z0, Z1, Fx0, Fy0, Fx1, Fy1; // Ken Burns (Z dalam satuan piksel hasil decode)
        public Image? Img;                                // foto utama (Ken Burns / Irama)
        public Point From, To; public double R0, R1;       // Meja foto
        public double LeaveAt = -1, LeaveDur = 0.9;
        public bool Covers; // menutupi seluruh layar secara pekat: foto lama di bawahnya boleh dibuang tanpa fade
    }
    readonly List<Slide> _slides = new();

    readonly bool _saver;     // mode screensaver: gerakan mouse / tombol apa pun = keluar
    POINT? _cursor0;

    public SlideshowWindow(string[] files, int startIndex, SlideStyle style, bool music, bool saver = false, double? interval = null, bool? clear = null, Brush? backdrop = null)
    {
        _saver = saver;
        _clear = clear ?? Store.SlideClear;
        _files = files;
        _style = style;
        _music = music;
        _shownIndex = startIndex;
        _interval = Math.Max(2, interval ?? Store.SlideSeconds);

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Title = "FotoZoom Slideshow";

        if (_clear && backdrop != null)
        {
            // Screensaver di desktop khusus Windows (kosong): "transparan" = wallpaper desktop di belakang foto.
            Background = backdrop;
        }
        else if (_clear)
        {
            // Alfa 1/255: tak terlihat, tapi klik tetap ditangkap jendela ini (tidak tembus ke desktop).
            AllowsTransparency = true;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        }
        else if (style == SlideStyle.Table)
        {
            // Meja kayu gelap dengan cahaya lampu di tengah.
            Background = new RadialGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromRgb(0x6B, 0x47, 0x2C), 0),
                    new(Color.FromRgb(0x3A, 0x25, 0x16), 0.55),
                    new(Color.FromRgb(0x10, 0x0A, 0x06), 1),
                }) { Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42), RadiusX = 0.75, RadiusY = 0.85 };
        }

        _stage.RenderTransform = _pulseXf;
        _root.Children.Add(_stage);

        _title.Foreground = Brushes.White;
        _title.FontFamily = new FontFamily("Segoe UI Semibold");
        _title.FontSize = 18;
        _titleBox = new Border
        {
            Child = _title, Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 8, 16, 8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(36, 0, 0, 36), Opacity = 0, IsHitTestVisible = false,
        };
        _root.Children.Add(_titleBox);

        _hint.Foreground = Brushes.White;
        _hint.FontFamily = new FontFamily("Segoe UI");
        _hint.FontSize = 13;
        _hintBox = new Border
        {
            Child = _hint, Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 6, 14, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 28, 0, 0), Opacity = 0, IsHitTestVisible = false,
        };
        _root.Children.Add(_hintBox);

        _root.Opacity = 0;
        Content = _root;

        SourceInitialized += (_, _) => CoverOwnerMonitor();
        Loaded += (_, _) => Begin();
        KeyDown += OnKey;
        MouseMove += (_, _) => { if (IgnoreMouse) return; Cursor = null; _cursorIdle = _t; };
        MouseLeftButtonUp += (_, _) => { if (!IgnoreMouse) Finish(); };
        MouseRightButtonUp += (_, _) => { if (!IgnoreMouse) Finish(); };
        Closed += (_, _) => { CompositionTarget.Rendering -= OnFrame; StopMusicIfOurs(); };
    }

    // ---------- Jendela ----------

    void CoverOwnerMonitor()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        IntPtr ownerHwnd = Owner != null ? new WindowInteropHelper(Owner).Handle : hwnd;
        var mon = _saver ? MonitorFromPoint(new POINT(), 1 /*PRIMARY*/) : MonitorFromWindow(ownerHwnd, 2);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(mon, ref mi);
        var r = mi.rcMonitor;
        SetWindowPos(hwnd, IntPtr.Zero, r.left, r.top, r.right - r.left, r.bottom - r.top, 0x0014);
        WindowState = WindowState.Maximized;
    }

    void Begin()
    {
        _w = ActualWidth; _h = ActualHeight;
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _pulseXf.CenterX = _w / 2; _pulseXf.CenterY = _h / 2;
        if (_style == SlideStyle.Rhythm || _music) _beat = new BeatMeter();
        Activate(); Focus();
        if (_saver) Cursor = Cursors.None;
        else ShowHint("Esc atau klik untuk keluar  ·  ← → ganti foto  ·  Spasi jeda", 3.5);
        StartLoad(_shownIndex);
        CompositionTarget.Rendering += OnFrame;
    }

    // ---------- Pemuatan foto (di latar, ukuran disesuaikan layar) ----------

    void StartLoad(int idx)
    {
        idx = Wrap(idx);
        if (_loadingIndex == idx || _readyIndex == idx) return;
        _loadingIndex = idx;
        _ready = null; _readyIndex = -1;
        string path = _files[idx];
        int rot = Store.GetRotation(path);
        // Ken Burns butuh foto sedikit lebih besar dari layar karena di-zoom; meja foto cukup kecil.
        double factor = _style == SlideStyle.Table ? 0.55 : _style == SlideStyle.Frame ? 1.0 : 1.45;
        int longSide = (int)(Math.Max(_w, _h) * _dpi * factor);
        var task = Task.Run(() => LoadScaled(path, longSide, rot));
        _loading = task;
        task.ContinueWith(t =>
        {
            if (_loading != task) return;
            _loading = null;
            _loadingIndex = -1;
            if (t.Status == TaskStatus.RanToCompletion && t.Result != null)
            {
                _ready = t.Result;
                _readyIndex = idx;
            }
            else if (_files.Length > 1) StartLoad(idx + 1); // file rusak/tidak bisa dibuka: lewati
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    static Picture? LoadScaled(string path, int longSide, int extraRotation)
    {
        int exif = 0, pw, ph;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var f = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            pw = f.PixelWidth; ph = f.PixelHeight;
            try
            {
                if (f.Metadata is BitmapMetadata md && md.GetQuery("System.Photo.Orientation") is ushort o)
                    exif = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
            }
            catch { }
        }
        var bi = new BitmapImage();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = fs;
            if (pw >= ph) { if (pw > longSide) bi.DecodePixelWidth = longSide; }
            else if (ph > longSide) bi.DecodePixelHeight = longSide;
            bi.Rotation = Store.Mod360(exif + extraRotation) switch
            {
                90 => Rotation.Rotate90, 180 => Rotation.Rotate180, 270 => Rotation.Rotate270, _ => Rotation.Rotate0,
            };
            bi.EndInit();
        }
        bi.Freeze();
        bool turned = Store.Mod360(exif + extraRotation) is 90 or 270;
        BitmapSource? backdrop = null; bool transparent = false;
        try { backdrop = MakeBackdrop(bi, out transparent); } catch (Exception ex) { App.LogError(ex); }
        return new Picture { Bmp = bi, Ow = turned ? ph : pw, Oh = turned ? pw : ph, Backdrop = backdrop, Transparent = transparent };
    }

    int Wrap(int i) => ((i % _files.Length) + _files.Length) % _files.Length;

    // ---------- Loop ----------

    void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        double dt = _last == TimeSpan.Zero ? 1 / 60.0 : Math.Min((now - _last).TotalSeconds, 0.05);
        _last = now;

        // Pembukaan / penutupan: fade seluruh layar.
        double targetOp = _closing ? 0 : 1;
        _root.Opacity += (targetOp - _root.Opacity) * Math.Min(1, dt * (_closing ? (_saver ? 14 : 5) : 4));
        if (_closing && _root.Opacity < 0.02) { Close(); return; }

        if (_saver && !IgnoreMouse && !_closing && GetCursorPos(out var cp))
        {
            // Screensaver: keluar begitu mouse benar-benar digeser (abaikan getaran kecil).
            _cursor0 ??= cp;
            if (Math.Abs(cp.X - _cursor0.Value.X) + Math.Abs(cp.Y - _cursor0.Value.Y) > 12) Finish();
        }

        if (!_paused) _t += dt;

        double beat = _beat != null ? _beat.Update(_t, dt) : 0;
        if (_style == SlideStyle.Rhythm)
        {
            if (beat > 0) _pulse = Math.Max(_pulse, 0.01 + 0.028 * beat);
            _pulse *= Math.Exp(-dt * 7);
            _pulseXf.ScaleX = _pulseXf.ScaleY = 1 + _pulse;
        }

        if (!_paused && !_closing && ShouldAdvance(beat)) TryShowReady();
        if (!_started && _ready != null) TryShowReady();

        foreach (var s in _slides.ToArray()) UpdateSlide(s);
        Cleanup();

        // Overlay: petunjuk, judul lagu, kursor.
        _hintBox.Opacity += ((_t < _hintUntil ? 1 : 0) - _hintBox.Opacity) * Math.Min(1, dt * 6);
        if (_music) UpdateMusic();
        _titleBox.Opacity += ((_t < _titleUntil ? 1 : 0) - _titleBox.Opacity) * Math.Min(1, dt * 4);
        if (_t - _cursorIdle > 1.5 && Cursor != Cursors.None) Cursor = Cursors.None;
    }

    bool ShouldAdvance(double beat)
    {
        if (!_started) return false;
        double since = _t - _slideStart;
        double interval = _style == SlideStyle.Table ? _interval * 0.8 : _interval;
        if (_style != SlideStyle.Rhythm) return since >= interval;

        bool hearing = _beat != null && _beat.Level > 0.02;
        if (!hearing) return since >= interval;
        if (since >= interval * 1.6) return true;                     // lagu pelan: jangan terlalu lama
        return beat > 0 && since >= 1.2 && (since >= 2.4 || beat > 0.6); // ganti foto tepat di ketukan
    }

    void TryShowReady()
    {
        if (_ready == null)
        {
            if (_loading == null && _readyIndex < 0) StartLoad(_started ? _shownIndex + 1 : _shownIndex);
            return;
        }
        var loaded = _ready;
        _shownIndex = _readyIndex;
        _ready = null; _readyIndex = -1;
        AddSlide(loaded);
        _slideStart = _t;
        _started = true;
        StartLoad(_shownIndex + 1); // siapkan foto berikutnya
    }

    void Jump(int dir)
    {
        int target = Wrap(_shownIndex + dir);
        if (_readyIndex != target)
        {
            _ready = null; _readyIndex = -1; _loading = null; _loadingIndex = -1;
            StartLoad(target);
        }
        _slideStart = -100; // tampilkan begitu siap
        if (_paused) { _paused = false; ShowHint("Lanjut", 1); }
    }

    // ---------- Membuat & menggerakkan slide ----------

    /// <summary>
    /// Skala maksimum (per piksel hasil decode) agar foto tidak diperbesar melebihi Store.ZoomLimit % dari ukuran aslinya
    /// di layar fisik (memperhitungkan skala DPI). ZoomLimit 0 = tanpa batas.
    /// </summary>
    double MaxZoom(double iw, int originalWidth) =>
        Store.ZoomLimit <= 0 || originalWidth <= 0 ? double.PositiveInfinity : Store.ZoomLimit / 100.0 * originalWidth / (iw * _dpi);

    void AddSlide(Picture loaded)
    {
        var bmp = loaded.Bmp;
        double iw = bmp.PixelWidth, ih = bmp.PixelHeight;
        double zMax = MaxZoom(iw, loaded.Ow);
        var s = new Slide { Start = _t, Iw = iw, Ih = ih };
        switch (_style)
        {
            case SlideStyle.KenBurns:
            case SlideStyle.Rhythm:
            {
                var img = new Image { Source = bmp, Stretch = Stretch.Fill, Width = iw, Height = ih, RenderTransform = new MatrixTransform() };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                var box = new Canvas { Width = _w, Height = _h, ClipToBounds = true, Background = _clear ? null : Brushes.Black };
                double cover = Math.Max(_w / iw, _h / ih);
                double lo, hi;
                if (zMax >= cover)
                {
                    // Cukup besar untuk memenuhi layar: zoom secukupnya, tidak melewati batas ketajaman.
                    lo = cover * (1.0 + _rng.NextDouble() * 0.04);
                    hi = Math.Min(cover * (1.12 + _rng.NextDouble() * 0.14), zMax);
                    lo = Math.Min(lo, hi);
                    s.Covers = !_clear || !loaded.Transparent;
                }
                else
                {
                    // Terlalu kecil: tampil di ukuran tajam maksimum, di tengah, di atas latar buram warnanya sendiri.
                    box.Children.Add(Ambient(loaded.Backdrop));
                    hi = zMax;
                    lo = zMax * 0.9;
                    s.Covers = !_clear;
                }
                box.Children.Add(img);
                s.El = box;
                s.Img = img;
                bool zoomIn = _rng.NextDouble() < 0.6;
                s.Z0 = zoomIn ? lo : hi; s.Z1 = zoomIn ? hi : lo;
                s.Fx0 = _rng.NextDouble(); s.Fy0 = _rng.NextDouble();
                s.Fx1 = _rng.NextDouble(); s.Fy1 = _rng.NextDouble();
                s.Fade = _style == SlideStyle.Rhythm ? 0.7 : 2.2;
                s.Dur = (_style == SlideStyle.Rhythm ? _interval * 1.7 : _interval) + s.Fade + 1;
                break;
            }
            case SlideStyle.Frame:
                s.El = BuildFrame(bmp, loaded.Transparent ? null : loaded.Backdrop, iw, ih, zMax);
                s.Covers = !_clear;
                s.Fade = 1.8;
                s.Dur = _interval + s.Fade + 1;
                break;
            case SlideStyle.Table:
                s.El = BuildPrint(bmp, iw, ih, zMax, loaded.Transparent, out var size);
                double side = _rng.Next(4) switch { 0 => -1, 1 => 1, 2 => -2, _ => 2 };
                s.To = new Point(_w * (0.2 + _rng.NextDouble() * 0.6), _h * (0.22 + _rng.NextDouble() * 0.56));
                s.From = Math.Abs(side) == 1
                    ? new Point(side < 0 ? -size.Width : _w + size.Width, s.To.Y + (_rng.NextDouble() - 0.5) * _h * 0.4)
                    : new Point(s.To.X + (_rng.NextDouble() - 0.5) * _w * 0.4, side < 0 ? -size.Height : _h + size.Height);
                s.R1 = (_rng.NextDouble() - 0.5) * 20;
                s.R0 = s.R1 + (_rng.NextDouble() - 0.5) * 50;
                Canvas.SetLeft(s.El, s.To.X - size.Width / 2);
                Canvas.SetTop(s.El, s.To.Y - size.Height / 2);
                s.Fade = 1.15;
                s.Dur = s.Fade;
                break;
        }
        if (_style != SlideStyle.Table)
        {
            // Foto baru menutupi layar: foto lama cukup diam di bawah (crossfade sempurna, tanpa redup di tengah).
            // Kalau tidak menutupi (transparan / latar transparan): foto lama memudar bersamaan, kurva sama.
            foreach (var old in _slides)
                if (old.LeaveAt < 0 && !s.Covers) { old.LeaveAt = _t; old.LeaveDur = s.Fade; }
        }
        _stage.Children.Add(s.El);
        _slides.Add(s);
        UpdateSlide(s);
    }

    /// <summary>
    /// Latar seukuran layar dari versi foto yang sudah diburamkan (dibuat di latar, lihat MakeBackdrop).
    /// Gambar transparan tidak punya backdrop: latarnya gelap polos, bukan "bayangan" karakternya.
    /// </summary>
    Grid Ambient(BitmapSource? backdrop)
    {
        var grid = new Grid { Width = _w, Height = _h, ClipToBounds = true };
        if (_clear) return grid; // latar transparan: tanpa latar sama sekali
        grid.Background = Brushes.Black; // dasar pekat: foto lama tidak tembus lalu hilang mendadak
        if (backdrop != null)
        {
            var amb = new Image { Source = backdrop, Stretch = Stretch.UniformToFill, Opacity = 0.5 };
            RenderOptions.SetBitmapScalingMode(amb, BitmapScalingMode.Linear); // sudah buram: bilinear = halus, tanpa kotak-kotak
            grid.Children.Add(amb);
            grid.Children.Add(new Border { Background = new RadialGradientBrush(Color.FromArgb(0x30, 0, 0, 0), Color.FromArgb(0xC0, 0, 0, 0)) });
        }
        else
        {
            grid.Children.Add(new Border { Background = new RadialGradientBrush(Color.FromRgb(0x1C, 0x1D, 0x21), Colors.Black) { RadiusX = 0.7, RadiusY = 0.8 } });
        }
        return grid;
    }

    /// <summary>
    /// Versi foto 96 px yang diburamkan (box blur 3×, ≈ gaussian) untuk latar. Null bila gambar punya bagian transparan
    /// (PNG/WebP tanpa latar), karena latar dari gambar seperti itu hanya jadi bayangan buram karakternya.
    /// </summary>
    static BitmapSource? MakeBackdrop(BitmapSource src, out bool transparent)
    {
        double k = 96.0 / Math.Max(src.PixelWidth, src.PixelHeight);
        var small = new FormatConvertedBitmap(new TransformedBitmap(src, new ScaleTransform(k, k)), PixelFormats.Pbgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        small.CopyPixels(px, stride, 0);

        int clear = 0;
        for (int i = 3; i < px.Length; i += 4) if (px[i] < 240) clear++;
        transparent = clear > w * h * 0.02;
        if (transparent) return null;

        var tmp = new byte[px.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            Blur(px, tmp, w, h, horizontal: true, r: 4);
            Blur(tmp, px, w, h, horizontal: false, r: 4);
        }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, stride);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Box blur satu arah (piksel 4 byte), tepi di-clamp.</summary>
    static void Blur(byte[] src, byte[] dst, int w, int h, bool horizontal, int r)
    {
        int lines = horizontal ? h : w, len = horizontal ? w : h;
        int n = 2 * r + 1;
        var sum = new int[4];
        for (int line = 0; line < lines; line++)
        {
            int At(int i) => horizontal ? (line * w + i) * 4 : (i * w + line) * 4;
            for (int c = 0; c < 4; c++) sum[c] = 0;
            for (int i = -r; i <= r; i++)
            {
                int p = At(Math.Min(Math.Max(i, 0), len - 1));
                for (int c = 0; c < 4; c++) sum[c] += src[p + c];
            }
            for (int i = 0; i < len; i++)
            {
                int o = At(i);
                for (int c = 0; c < 4; c++) dst[o + c] = (byte)(sum[c] / n);
                int add = At(Math.Min(i + r + 1, len - 1)), sub = At(Math.Max(i - r, 0));
                for (int c = 0; c < 4; c++) sum[c] += src[add + c] - src[sub + c];
            }
        }
    }

    FrameworkElement BuildFrame(BitmapSource bmp, BitmapSource? backdrop, double iw, double ih, double zMax)
    {
        var grid = Ambient(backdrop);
        // 0.8 layar, tapi jangan melewati batas ketajaman (animasi membesar sampai 1.03×).
        double s = Math.Min(Math.Min(_w * 0.8 / iw, _h * 0.8 / ih), zMax / 1.03);
        double pad = Math.Round(_h * 0.016);
        var img = new Image { Source = bmp, Width = iw * s, Height = ih * s, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var frame = new Border
        {
            // Gambar transparan: tanpa kertas putih, bayangan mengikuti bentuk gambarnya.
            Child = img, Background = backdrop != null ? Brushes.White : null, Padding = new Thickness(backdrop != null ? pad : 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Opacity = 0.6, RenderingBias = RenderingBias.Performance },
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(),
        };
        grid.Children.Add(frame);
        grid.Tag = frame;
        return grid;
    }

    /// <summary>Foto cetak di meja. Gambar transparan (tanpa latar) tidak diberi kertas: potongannya langsung, bayangan mengikuti bentuknya.</summary>
    FrameworkElement BuildPrint(BitmapSource bmp, double iw, double ih, double zMax, bool transparent, out Size size)
    {
        double s = Math.Min(Math.Min(_w * 0.28 / iw, _h * 0.34 / ih), zMax);
        double pad = Math.Round(_h * 0.012);
        var img = new Image { Source = bmp, Width = iw * s, Height = ih * s, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var print = new Border
        {
            Child = img, Background = transparent ? null : new SolidColorBrush(Color.FromRgb(0xFA, 0xF8, 0xF2)),
            Padding = transparent ? new Thickness(0) : new Thickness(pad, pad, pad, pad * 3.4), CornerRadius = new CornerRadius(2),
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 7, Opacity = 0.55, Direction = 300, RenderingBias = RenderingBias.Performance },
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        var g = new TransformGroup();
        g.Children.Add(new ScaleTransform());
        g.Children.Add(new RotateTransform());
        g.Children.Add(new TranslateTransform());
        print.RenderTransform = g;
        size = transparent ? new Size(iw * s, ih * s) : new Size(iw * s + pad * 2, ih * s + pad * 4.4);
        return print;
    }

    void UpdateSlide(Slide s)
    {
        double age = _t - s.Start;
        double fadeIn = Smoother(age / s.Fade);
        double leave = s.LeaveAt >= 0 ? 1 - Smoother((_t - s.LeaveAt) / s.LeaveDur) : 1;
        double p = Clamp01(age / s.Dur);

        switch (_style)
        {
            case SlideStyle.KenBurns:
            case SlideStyle.Rhythm:
            {
                double e = _style == SlideStyle.Rhythm ? p : EaseInOut(p);
                double z = Lerp(s.Z0, s.Z1, e);
                double sw = s.Iw * z, sh = s.Ih * z;
                // Sisi yang lebih besar dari layar digeser perlahan; sisi yang lebih kecil diletakkan di tengah.
                double x = sw > _w ? (_w - sw) * Lerp(s.Fx0, s.Fx1, e) : (_w - sw) / 2;
                double y = sh > _h ? (_h - sh) * Lerp(s.Fy0, s.Fy1, e) : (_h - sh) / 2;
                ((MatrixTransform)s.Img!.RenderTransform).Matrix = new Matrix(z, 0, 0, z, x, y);
                s.El.Opacity = fadeIn * leave;
                break;
            }
            case SlideStyle.Frame:
            {
                var frame = (Border)s.El.Tag;
                var sc = (ScaleTransform)frame.RenderTransform;
                sc.ScaleX = sc.ScaleY = 0.985 + 0.045 * EaseInOut(p);
                s.El.Opacity = fadeIn * leave;
                break;
            }
            case SlideStyle.Table:
            {
                var g = (TransformGroup)s.El.RenderTransform;
                double k = Clamp01(age / s.Fade);
                double m = EaseOutBack(k);
                var sc = (ScaleTransform)g.Children[0];
                var rt = (RotateTransform)g.Children[1];
                var tr = (TranslateTransform)g.Children[2];
                sc.ScaleX = sc.ScaleY = Lerp(1.22, 1.0, EaseOutCubic(k)); // "jatuh" dari atas ke meja
                rt.Angle = Lerp(s.R0, s.R1, m);
                tr.X = (s.From.X - s.To.X) * (1 - m);
                tr.Y = (s.From.Y - s.To.Y) * (1 - m);
                s.El.Opacity = leave;
                break;
            }
        }
    }

    void Cleanup()
    {
        if (_slides.Count == 0) return;
        var newest = _slides[_slides.Count - 1];
        if (_style == SlideStyle.Table)
        {
            // Simpan paling banyak 12 foto di meja; yang paling lama memudar.
            int keep = 12;
            for (int i = 0; i < _slides.Count - keep; i++)
                if (_slides[i].LeaveAt < 0) _slides[i].LeaveAt = _t;
        }
        else if (newest.Covers && _t - newest.Start >= newest.Fade)
        {
            // Foto baru sudah pekat menutupi layar: foto lama tidak terlihat lagi, buang.
            for (int i = 0; i < _slides.Count - 1; i++) { _slides[i].LeaveAt = _t - 100; _slides[i].LeaveDur = 0.01; }
        }
        foreach (var s in _slides.Where(s => s.LeaveAt >= 0 && _t - s.LeaveAt >= s.LeaveDur).ToArray())
        {
            _stage.Children.Remove(s.El);
            _slides.Remove(s);
        }
    }

    // ---------- Musik ----------

    void UpdateMusic()
    {
        if (_t >= _titleCheckAt)
        {
            _titleCheckAt = _t + 3;
            // Mulai musik sekali di awal bila belum ada suara (memutar/lanjutkan YouTube/Spotify terakhir).
            if (!_weStartedMusic && _t > 0.6 && _t < 4 && _beat is { Available: true } && _beat.Level < 0.005 && _beat.Peak() < 0.005)
            {
                MediaControl.PlayPause();
                _weStartedMusic = true;
                _titleCheckAt = _t + 1.5;
            }
            string? title = MediaControl.NowPlaying();
            if (title != null && title != _lastTitle)
            {
                _lastTitle = title;
                _title.Text = "♪  " + title;
                _titleUntil = _t + 6;
            }
        }
    }

    void StopMusicIfOurs()
    {
        if (!_weStartedMusic) return;
        _weStartedMusic = false;
        // Hanya jeda bila memang masih berbunyi (kalau pengguna sudah menjedanya, jangan diputar lagi).
        if (_beat != null && _beat.Peak() > 0.003) MediaControl.PlayPause();
    }

    // ---------- Input ----------

    void OnKey(object sender, KeyEventArgs e)
    {
        if (_saver) { if (!IgnoreMouse) Finish(); e.Handled = true; return; }
        switch (e.Key)
        {
            case Key.Escape: Finish(); break;
            case Key.Right: case Key.PageDown: case Key.Down: Jump(+1); break;
            case Key.Left: case Key.PageUp: case Key.Up: Jump(-1); break;
            case Key.Space:
                _paused = !_paused;
                ShowHint(_paused ? "Dijeda · Spasi untuk lanjut" : "Lanjut", _paused ? 1e6 : 1);
                break;
            default: return;
        }
        e.Handled = true;
    }

    public void Finish()
    {
        if (_closing) return;
        _closing = true;
        StopMusicIfOurs();
    }

    void ShowHint(string text, double seconds)
    {
        _hint.Text = text;
        _hintUntil = _t + seconds;
    }

    // ---------- Util ----------

    static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    static double Lerp(double a, double b, double t) => a + (b - a) * t;
    static double Smooth(double t) { t = Clamp01(t); return t * t * (3 - 2 * t); }
    /// <summary>Smootherstep: awal dan akhir lebih landai dari smoothstep, transisi terasa lebih lembut.</summary>
    static double Smoother(double t) { t = Clamp01(t); return t * t * t * (t * (t * 6 - 15) + 10); }
    static double EaseInOut(double t) => 0.5 - 0.5 * Math.Cos(Math.PI * Clamp01(t));
    static double EaseOutCubic(double t) { t = 1 - Clamp01(t); return 1 - t * t * t; }
    static double EaseOutBack(double t)
    {
        t = Clamp01(t);
        const double c1 = 1.25, c3 = c1 + 1;
        return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
