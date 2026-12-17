using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FotoZoom;

/// <summary>Jendela "Tentang FotoZoom": logo Sandy Mind, versi + cek versi terbaru di GitHub, website, Saweria.</summary>
sealed class AboutWindow : Window
{
    const string Repo = "https://github.com/sandymind/fotozoom/";
    const string ReleasesApi = "https://api.github.com/repos/sandymind/fotozoom/releases/latest";
    const string Website = "http://sandymind.my.id/";
    const string Donate = "https://saweria.co/sandymind";

    static readonly Brush Bg = Rgb(0x20, 0x22, 0x26), Card = Rgb(0x18, 0x1A, 0x1D), CardHover = Rgb(0x26, 0x29, 0x2E);
    static readonly Brush Line = Rgb(0x34, 0x37, 0x3D), Muted = Rgb(0xA0, 0xA5, 0xAC), Green = Rgb(0x3F, 0xB9, 0x50);
    static readonly Brush Blue = Rgb(0x58, 0xA6, 0xFF), Amber = Rgb(0xF7, 0xA9, 0x26), AmberHover = Rgb(0xFF, 0xB9, 0x45);

    static readonly string Version = typeof(AboutWindow).Assembly.GetName().Version.ToString(3);

    readonly TextBlock _status = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _action = new() { FontSize = 12.5, Foreground = Blue, Cursor = Cursors.Hand, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
    bool _newer, _ok;
    string _download = Repo + "releases/latest";

    public AboutWindow()
    {
        Title = "Tentang FotoZoom";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Bg;
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13.5;
        UseLayoutRounding = true;

        var col = new StackPanel { Margin = new Thickness(26, 22, 26, 20) };

        col.Children.Add(new Image
        {
            Source = Load("assets/sandymind-logo.png"), Width = 230, Margin = new Thickness(0, 0, 0, 14),
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        var title = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        title.Children.Add(new Image { Source = Load("assets/FotoZoom.ico"), Width = 32, Height = 32, Margin = new Thickness(0, 0, 8, 0) });
        title.Children.Add(new TextBlock { Text = "FotoZoom", FontSize = 21, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        col.Children.Add(title);
        col.Children.Add(new TextBlock { Text = "Versi " + Version, Foreground = Muted, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });

        var upd = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 14) };
        upd.Children.Add(_status);
        upd.Children.Add(_action);
        _action.MouseEnter += (_, _) => _action.TextDecorations = TextDecorations.Underline;
        _action.MouseLeave += (_, _) => _action.TextDecorations = null;
        _action.MouseLeftButtonUp += (_, _) => { if (_ok && _newer) Open(_download); else StartCheck(); };
        col.Children.Add(upd);

        col.Children.Add(new TextBlock
        {
            Text = "Penampil foto cepat tanpa bingkai jendela, seperti Picasa. Foto terbuka dengan animasi zoom, " +
                   "di-zoom tepat di posisi pointer, lengkap dengan filmstrip, putar & bintang tanpa mengubah file, " +
                   "serta slideshow Ken Burns, Bingkai Foto, Meja Foto, dan Irama Musik.",
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, LineHeight = 21, Margin = new Thickness(0, 0, 0, 16),
        });

        var web = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        web.Children.Add(new TextBlock { Text = "🌐", FontFamily = new FontFamily("Segoe UI Emoji"), Margin = new Thickness(0, 0, 8, 0) });
        web.Children.Add(new TextBlock { Text = "Website Sandy Mind", FontWeight = FontWeights.SemiBold });
        web.Children.Add(new TextBlock { Text = "sandymind.my.id", Foreground = Muted, Margin = new Thickness(10, 0, 0, 0) });
        col.Children.Add(MakeButton(web, Card, CardHover, Line, () => Open(Website)));

        var donate = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        donate.Children.Add(new TextBlock { Text = "☕", FontFamily = new FontFamily("Segoe UI Emoji"), Margin = new Thickness(0, 0, 8, 0) });
        donate.Children.Add(new TextBlock { Text = "Dukung via Saweria", FontWeight = FontWeights.SemiBold, Foreground = Rgb(0x14, 0x14, 0x14) });
        col.Children.Add(MakeButton(donate, Amber, AmberHover, null, () => Open(Donate)));

        var qris = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        qris.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, Foreground = QrisRed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        qris.Children.Add(new TextBlock { Text = "Dukung via QRIS", FontWeight = FontWeights.SemiBold, Foreground = Rgb(0x14, 0x14, 0x14) });
        col.Children.Add(MakeButton(qris, Brushes.White, Rgb(0xEC, 0xEE, 0xF1), null, ShowQris));

        col.Children.Add(new TextBlock { Text = "© 2026 Sandy Mind · Dibuat di Palu", Foreground = Muted, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 14) });

        var close = MakeButton(new TextBlock { Text = "Tutup" }, Card, CardHover, Line, Close);
        close.Width = 84;
        close.HorizontalAlignment = HorizontalAlignment.Center;
        close.Margin = new Thickness(0);
        col.Children.Add(close);

        Content = col;
        KeyDown += (_, e) => { if (e.Key == Key.Escape || e.Key == Key.Enter) Close(); };
        SourceInitialized += (_, _) => DarkTitleBar(this);
        Loaded += (_, _) => StartCheck();
    }

    static Border MakeButton(UIElement content, Brush back, Brush hover, Brush? border, Action click)
    {
        var b = new Border
        {
            Child = content, Background = back, CornerRadius = new CornerRadius(8), Height = 44, Cursor = Cursors.Hand,
            BorderBrush = border, BorderThickness = new Thickness(border != null ? 1 : 0), Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(14, 0, 14, 0),
        };
        if (content is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        if (content is TextBlock tb) tb.HorizontalAlignment = HorizontalAlignment.Center;
        b.MouseEnter += (_, _) => b.Background = hover;
        b.MouseLeave += (_, _) => b.Background = back;
        b.MouseLeftButtonUp += (_, _) => click();
        return b;
    }

    // ---------- QRIS ----------

    static readonly Brush QrisRed = Rgb(0xE3, 0x1E, 0x2D);

    /// <summary>Jendela kode QRIS Sandy Mind untuk dipindai dengan aplikasi bank / e-wallet.</summary>
    internal void OpenQris() => ShowQris();

    void ShowQris()
    {
        var w = new Window
        {
            Title = "Dukung via QRIS", Owner = this, Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Bg, Foreground = Brushes.White,
            FontFamily = new FontFamily("Segoe UI"), FontSize = 13.5, UseLayoutRounding = true,
        };
        var p = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        p.Children.Add(new TextBlock
        {
            Text = "Pindai dengan aplikasi bank atau e-wallet apa pun yang mendukung QRIS (GoPay, OVO, DANA, ShopeePay, mobile banking). Nominal bebas. Terima kasih!",
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Muted, FontSize = 12.5, LineHeight = 19, Margin = new Thickness(0, 0, 0, 12),
        });
        p.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = Brushes.White,
            Child = new Image { Source = Load("assets/qris.jpg"), Stretch = Stretch.Uniform },
        });
        RenderOptions.SetBitmapScalingMode(p.Children[1], BitmapScalingMode.HighQuality);

        var row = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var save = MakeButton(new TextBlock { Text = "Simpan gambar…" }, Card, CardHover, Line, () => SaveQris(w));
        var close = MakeButton(new TextBlock { Text = "Tutup" }, Card, CardHover, Line, w.Close);
        save.Margin = close.Margin = new Thickness(0);
        Grid.SetColumn(close, 2);
        row.Children.Add(save);
        row.Children.Add(close);
        p.Children.Add(row);

        w.Content = p;
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape || e.Key == Key.Enter) w.Close(); };
        w.SourceInitialized += (_, _) => DarkTitleBar(w);
        w.ShowDialog();
    }

    static void SaveQris(Window owner)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = "QRIS-Sandy-Mind.jpg", Filter = "Gambar JPEG|*.jpg", DefaultExt = ".jpg",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dlg.ShowDialog(owner) != true) return;
        try
        {
            using var s = Application.GetResourceStream(new Uri("pack://application:,,,/assets/qris.jpg")).Stream;
            using var f = File.Create(dlg.FileName);
            s.CopyTo(f);
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            MessageBox.Show(owner, "Gagal menyimpan gambar:\n" + ex.Message, "FotoZoom", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- Cek versi terbaru (GitHub Releases) ----------

    void StartCheck()
    {
        _status.Text = "Mengecek versi terbaru…";
        _status.Foreground = Muted;
        _action.Visibility = Visibility.Collapsed;
        Task.Run(Check).ContinueWith(t => ShowResult(t.Result), TaskScheduler.FromCurrentSynchronizationContext());
    }

    (bool ok, string latest, string? download) Check()
    {
        try
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(ReleasesApi);
            req.UserAgent = "FotoZoom/" + Version;
            req.Accept = "application/vnd.github+json";
            req.Timeout = 8000;
            string body;
            using (var resp = req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream())) body = sr.ReadToEnd();
            var tag = Regex.Match(body, "\"tag_name\"\\s*:\\s*\"([^\"]*)\"").Groups[1].Value;
            var url = Regex.Matches(body, "\"browser_download_url\"\\s*:\\s*\"([^\"]*)\"").Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .FirstOrDefault(u => u.StartsWith(Repo, StringComparison.OrdinalIgnoreCase) && u.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            return (tag.Length > 0, tag.TrimStart('v', 'V'), url);
        }
        catch { return (false, "", null); }
    }

    void ShowResult((bool ok, string latest, string? download) r)
    {
        _ok = r.ok;
        _newer = r.ok && Greater(r.latest, Version);
        if (r.download != null) _download = r.download;
        if (!r.ok)
        {
            _status.Text = "Gagal mengecek versi terbaru.";
            _status.Foreground = Muted;
            _action.Text = "Coba lagi";
        }
        else if (_newer)
        {
            _status.Text = $"Versi {r.latest} sudah tersedia.";
            _status.Foreground = Amber;
            _action.Text = "Unduh";
        }
        else
        {
            _status.Text = "✓ Ini versi terbaru";
            _status.Foreground = Green;
            _action.Text = "Cek lagi";
        }
        _action.Visibility = Visibility.Visible;
    }

    static bool Greater(string a, string b)
    {
        static int[] Parse(string s)
        {
            var p = Regex.Matches(s, @"\d+").Cast<Match>().Take(3).Select(m => int.Parse(m.Value)).ToList();
            while (p.Count < 3) p.Add(0);
            return p.ToArray();
        }
        int[] x = Parse(a), y = Parse(b);
        for (int i = 0; i < 3; i++) if (x[i] != y[i]) return x[i] > y[i];
        return false;
    }

    // ---------- Util ----------

    static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { App.LogError(ex); }
    }

    static BitmapSource Load(string path)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.UriSource = new Uri("pack://application:,,,/" + path);
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    static SolidColorBrush Rgb(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    static void DarkTitleBar(Window w)
    {
        int on = 1; // title bar gelap (Windows 10 20H1+ / 11)
        var h = new WindowInteropHelper(w).Handle;
        try { if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4); } catch { }
    }
}
