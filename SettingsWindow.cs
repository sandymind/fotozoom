using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FotoZoom;

/// <summary>Jendela pengaturan kecil bergaya gelap. Perubahan langsung berlaku dan disimpan.</summary>
sealed class SettingsWindow : Window
{
    public event Action? Changed;

    static readonly Brush Fg = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE));
    static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A));

    public SettingsWindow()
    {
        Title = "Pengaturan FotoZoom";
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x22));
        Foreground = Fg;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

        panel.Children.Add(new TextBlock { Text = "Pengaturan", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });

        // Slideshow
        var slideLabel = new TextBlock();
        var slide = new Slider { Minimum = 2, Maximum = 15, TickFrequency = 1, IsSnapToTickEnabled = true, Value = Store.SlideSeconds };
        void SlideText() => slideLabel.Text = $"Jeda slideshow: {slide.Value:0} detik";
        SlideText();
        slide.ValueChanged += (_, _) => { Store.SlideSeconds = slide.Value; SlideText(); Apply(); };
        panel.Children.Add(slideLabel);
        panel.Children.Add(slide);

        // Gaya slideshow
        panel.Children.Add(new TextBlock { Text = "Gaya slideshow", Margin = new Thickness(0, 14, 0, 4) });
        var styles = new (SlideStyle st, string name, string desc)[]
        {
            (SlideStyle.Normal, "Biasa", "Di jendela ini, ganti foto dengan zoom singkat"),
            (SlideStyle.KenBurns, "Ken Burns", "Layar penuh, zoom & geser perlahan"),
            (SlideStyle.Frame, "Bingkai Foto", "Foto berbingkai, transisi lembut"),
            (SlideStyle.Table, "Meja Foto", "Foto cetak berjatuhan & menumpuk di meja"),
            (SlideStyle.Rhythm, "Irama Musik", "Ganti foto mengikuti ketukan lagu"),
        };
        foreach (var (st, name, desc) in styles)
        {
            var text = new TextBlock { Foreground = Fg, TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run(name));
            text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + desc) { Foreground = Muted, FontSize = 11.5 });
            var rb = new RadioButton
            {
                Content = text, GroupName = "slideStyle", IsChecked = Store.Style == st,
                Margin = new Thickness(0, 3, 0, 3), VerticalContentAlignment = VerticalAlignment.Center,
            };
            rb.Checked += (_, _) => { Store.Style = st; Apply(); };
            panel.Children.Add(rb);
        }

        var music = new CheckBox
        {
            Content = new TextBlock { Text = "Putar musik latar (YouTube / Spotify) saat slideshow", Foreground = Fg, TextWrapping = TextWrapping.Wrap },
            IsChecked = Store.Music, Margin = new Thickness(0, 10, 0, 0),
        };
        music.Checked += (_, _) => { Store.Music = true; Apply(); };
        music.Unchecked += (_, _) => { Store.Music = false; Apply(); };
        panel.Children.Add(music);
        panel.Children.Add(new TextBlock
        {
            Text = "Melanjutkan lagu terakhir yang dibuka di YouTube atau Spotify, lalu menjedanya lagi saat slideshow selesai. Matikan untuk slideshow tanpa musik.",
            Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 2, 0, 0),
        });

        // Ketajaman zoom slideshow
        panel.Children.Add(new TextBlock { Text = "Ketajaman zoom slideshow", Margin = new Thickness(0, 14, 0, 4) });
        var limits = new (int pct, string name, string desc)[]
        {
            (100, "Tajam", "Tidak pernah diperbesar melebihi ukuran asli foto"),
            (125, "Seimbang", "Maks. 125% dari ukuran asli, hampir tak terlihat"),
            (0, "Isi layar", "Selalu penuh layar walau foto kecil jadi pecah"),
        };
        int current = limits.Any(l => l.pct == Store.ZoomLimit) ? Store.ZoomLimit : 125;
        foreach (var (pct, name, desc) in limits)
        {
            var text = new TextBlock { Foreground = Fg, TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run(name));
            text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + desc) { Foreground = Muted, FontSize = 11.5 });
            var rb = new RadioButton
            {
                Content = text, GroupName = "zoomLimit", IsChecked = current == pct,
                Margin = new Thickness(0, 3, 0, 3), VerticalContentAlignment = VerticalAlignment.Center,
            };
            rb.Checked += (_, _) => { Store.ZoomLimit = pct; Apply(); };
            panel.Children.Add(rb);
        }
        panel.Children.Add(new TextBlock
        {
            Text = "Foto yang terlalu kecil untuk memenuhi layar ditampilkan di tengah dengan latar buram dari warnanya sendiri.",
            Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 2, 0, 0),
        });

        // Latar slideshow
        panel.Children.Add(new TextBlock { Text = "Latar slideshow", Margin = new Thickness(0, 14, 0, 4) });
        foreach (var (clear, name, desc) in new[]
        {
            (false, "Hitam", "Layar gelap penuh di belakang foto"),
            (true, "Transparan", "Desktop tetap terlihat, foto melayang di atasnya"),
        })
        {
            var text = new TextBlock { Foreground = Fg, TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run(name));
            text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + desc) { Foreground = Muted, FontSize = 11.5 });
            var rb = new RadioButton
            {
                Content = text, GroupName = "slideClear", IsChecked = Store.SlideClear == clear,
                Margin = new Thickness(0, 3, 0, 3), VerticalContentAlignment = VerticalAlignment.Center,
            };
            rb.Checked += (_, _) => { Store.SlideClear = clear; Apply(); };
            panel.Children.Add(rb);
        }
        panel.Children.Add(new TextBlock
        {
            Text = "Gaya Meja Foto dengan latar transparan menebar foto di atas desktop.",
            Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 2, 0, 0),
        });

        // Latar
        var dimLabel = new TextBlock { Margin = new Thickness(0, 14, 0, 0) };
        var dim = new Slider { Minimum = 0, Maximum = 85, TickFrequency = 5, IsSnapToTickEnabled = true, Value = Math.Round(Store.Dim * 100) };
        void DimText() => dimLabel.Text = dim.Value < 1 ? "Latar belakang: transparan" : $"Latar belakang: redup {dim.Value:0}%";
        DimText();
        dim.ValueChanged += (_, _) => { Store.Dim = dim.Value / 100; DimText(); Apply(); };
        panel.Children.Add(dimLabel);
        panel.Children.Add(dim);
        panel.Children.Add(new TextBlock
        {
            Text = "Tombol D di keyboard tetap bisa menyalakan/mematikan latar redup.",
            Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap,
        });

        // Bayangan
        var shadow = new CheckBox
        {
            Content = new TextBlock { Text = "Bayangan lembut di belakang foto", Foreground = Fg },
            IsChecked = Store.Shadow, Margin = new Thickness(0, 16, 0, 0),
        };
        shadow.Checked += (_, _) => { Store.Shadow = true; Apply(); };
        shadow.Unchecked += (_, _) => { Store.Shadow = false; Apply(); };
        panel.Children.Add(shadow);

        var confirm = new CheckBox
        {
            Content = new TextBlock { Text = "Tanya dulu sebelum menghapus foto", Foreground = Fg },
            IsChecked = Store.ConfirmDelete, Margin = new Thickness(0, 10, 0, 0),
        };
        confirm.Checked += (_, _) => { Store.ConfirmDelete = true; Apply(); };
        confirm.Unchecked += (_, _) => { Store.ConfirmDelete = false; Apply(); };
        panel.Children.Add(confirm);

        var saver = new Button { Content = "Screensaver…", Height = 32, Margin = new Thickness(0, 18, 0, 0) };
        saver.Click += (_, _) => new ScreensaverSettingsWindow { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
        panel.Children.Add(saver);

        var close = new Button
        {
            Content = "Tutup", IsDefault = true, IsCancel = true, Width = 96, Height = 32,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0),
        };
        close.Click += (_, _) => Close();
        panel.Children.Add(close);

        panel.Children.Add(new TextBlock
        {
            Text = $"FotoZoom {typeof(SettingsWindow).Assembly.GetName().Version.ToString(3)} · © 2026 Sandy Mind", Foreground = Muted, FontSize = 11, Margin = new Thickness(0, 14, 0, 0),
        });

        // Layar pendek (mis. 1366×768): jendela tidak melebihi area kerja, isinya bisa di-scroll.
        MaxHeight = SystemParameters.WorkArea.Height - 24;
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    void Apply()
    {
        Store.SaveSettings();
        Changed?.Invoke();
    }
}
