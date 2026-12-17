using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FotoZoom;

/// <summary>Pengaturan screensaver FotoZoom (juga dibuka Windows lewat tombol "Settings" di dialog Screen Saver).</summary>
sealed class ScreensaverSettingsWindow : Window
{
    static readonly Brush Fg = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE));
    static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A));

    readonly TextBlock _folder = new() { TextWrapping = TextWrapping.Wrap, Foreground = Fg };
    readonly TextBlock _count = new() { Foreground = Muted, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) };
    int _countRun;
    readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    readonly Button _install = new() { Height = 34, FontWeight = FontWeights.SemiBold };
    readonly Button _off = new() { Content = "Matikan", Width = 90, Height = 34, Margin = new Thickness(8, 0, 0, 0) };

    void ShowState()
    {
        var st = Screensaver.GetState();
        (_status.Text, _status.Foreground) = st switch
        {
            Screensaver.State.Active => ("✓ FotoZoom adalah screensaver Windows yang aktif.", (Brush)new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50))),
            Screensaver.State.ActiveUser => ("✓ Aktif (tanpa izin admin). Dialog Screen Saver Windows akan menampilkan \"(None)\"; jangan klik OK di sana.", new SolidColorBrush(Color.FromRgb(0xF7, 0xA9, 0x26))),
            Screensaver.State.Outdated => ("Screensaver terpasang dari versi FotoZoom lama. Klik Perbarui.", new SolidColorBrush(Color.FromRgb(0xF7, 0xA9, 0x26))),
            Screensaver.State.Other => ("Screensaver Windows saat ini bukan FotoZoom.", Muted),
            _ => ("Belum dipasang sebagai screensaver Windows.", Muted),
        };
        _install.Content = st switch
        {
            Screensaver.State.Active => "Buka pengaturan Screen Saver Windows",
            Screensaver.State.Outdated or Screensaver.State.ActiveUser => "Perbarui screensaver",
            _ => "Pasang sebagai screensaver Windows",
        };
        _off.Visibility = st is Screensaver.State.Active or Screensaver.State.ActiveUser or Screensaver.State.Outdated ? Visibility.Visible : Visibility.Collapsed;
    }

    public ScreensaverSettingsWindow()
    {
        Title = "Screensaver FotoZoom";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x22));
        Foreground = Fg;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        panel.Children.Add(new TextBlock { Text = "Screensaver", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(new TextBlock
        {
            Text = "Saat komputer menganggur, foto-foto dari folder ini diputar dengan gaya slideshow FotoZoom.",
            Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
        });

        // Folder
        panel.Children.Add(new TextBlock { Text = "Folder foto", Margin = new Thickness(0, 0, 0, 4) });
        var folderRow = new DockPanel();
        var pick = new Button { Content = "Ganti…", Width = 80, Height = 28, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        pick.Click += (_, _) => PickFolder();
        DockPanel.SetDock(pick, Dock.Right);
        folderRow.Children.Add(pick);
        folderRow.Children.Add(_folder);
        panel.Children.Add(folderRow);
        panel.Children.Add(_count);

        panel.Children.Add(Check("Termasuk subfolder", Store.SaverSubfolders, v => { Store.SaverSubfolders = v; Save(); Recount(); }, 10));
        panel.Children.Add(Check("Urutan acak", Store.SaverShuffle, v => { Store.SaverShuffle = v; Save(); }, 6));

        // Gaya
        panel.Children.Add(new TextBlock { Text = "Gaya", Margin = new Thickness(0, 14, 0, 4) });
        foreach (var (st, name, desc) in new[]
        {
            (SlideStyle.KenBurns, "Ken Burns", "Zoom & geser perlahan"),
            (SlideStyle.Frame, "Bingkai Foto", "Foto berbingkai, transisi lembut"),
            (SlideStyle.Table, "Meja Foto", "Foto berjatuhan & menumpuk"),
            (SlideStyle.Rhythm, "Irama Musik", "Ikut ketukan lagu yang sedang diputar"),
        })
        {
            var text = new TextBlock { Foreground = Fg };
            text.Inlines.Add(new System.Windows.Documents.Run(name));
            text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + desc) { Foreground = Muted, FontSize = 11.5 });
            var rb = new RadioButton { Content = text, GroupName = "saverStyle", IsChecked = Store.SaverStyle == st, Margin = new Thickness(0, 3, 0, 3) };
            rb.Checked += (_, _) => { Store.SaverStyle = st; Save(); };
            panel.Children.Add(rb);
        }

        // Jeda
        var secLabel = new TextBlock { Margin = new Thickness(0, 14, 0, 0) };
        var sec = new Slider { Minimum = 2, Maximum = 30, TickFrequency = 1, IsSnapToTickEnabled = true, Value = Store.SaverSeconds };
        void SecText() => secLabel.Text = $"Ganti foto tiap {sec.Value:0} detik";
        SecText();
        sec.ValueChanged += (_, _) => { Store.SaverSeconds = sec.Value; SecText(); Save(); };
        panel.Children.Add(secLabel);
        panel.Children.Add(sec);

        // Latar
        panel.Children.Add(new TextBlock { Text = "Latar", Margin = new Thickness(0, 14, 0, 4) });
        foreach (var (clear, name, desc) in new[]
        {
            (SaverBg.Black, "Hitam", "Layar tertutup penuh"),
            (SaverBg.Desktop, "Desktop aktif", "Desktop dan jendela yang terbuka terlihat di belakang foto"),
            (SaverBg.Wallpaper, "Wallpaper", "Hanya gambar wallpaper desktop, tanpa jendela"),
        })
        {
            var text = new TextBlock { Foreground = Fg };
            text.Inlines.Add(new System.Windows.Documents.Run(name));
            text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + desc) { Foreground = Muted, FontSize = 11.5 });
            var rb = new RadioButton { Content = text, GroupName = "saverBg", IsChecked = Store.SaverBackground == clear, Margin = new Thickness(0, 3, 0, 3) };
            rb.Checked += (_, _) => { Store.SaverBackground = clear; Save(); };
            panel.Children.Add(rb);
        }

        panel.Children.Add(new TextBlock
        {
            Text = "Ketajaman zoom mengikuti Pengaturan FotoZoom. Gerakkan mouse atau tekan tombol apa pun untuk keluar.",
            Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        });

        // Screensaver Windows: status, waktu tunggu, pasang/matikan
        panel.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 16, 0, 12) });
        panel.Children.Add(new TextBlock { Text = "Screensaver Windows", FontWeight = FontWeights.SemiBold });
        panel.Children.Add(_status);

        var waitLabel = new TextBlock { Margin = new Thickness(0, 10, 0, 0) };
        var wait = new Slider { Minimum = 1, Maximum = 60, TickFrequency = 1, IsSnapToTickEnabled = true, Value = Math.Min(60, Screensaver.TimeoutMinutes) };
        void WaitText() => waitLabel.Text = $"Mulai setelah komputer menganggur {wait.Value:0} menit";
        WaitText();
        wait.ValueChanged += (_, _) => { WaitText(); Screensaver.TimeoutMinutes = (int)wait.Value; };
        panel.Children.Add(waitLabel);
        panel.Children.Add(wait);

        _install.Click += (_, _) => { Screensaver.Install(this); ShowState(); };
        _off.Click += (_, _) => { Screensaver.Uninstall(); ShowState(); };
        var buttons = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_off, 1);
        buttons.Children.Add(_install);
        buttons.Children.Add(_off);
        panel.Children.Add(buttons);
        panel.Children.Add(new TextBlock
        {
            Text = "Memasang akan meminta izin admin sekali agar FotoZoom tercantum di dialog Screen Saver Windows.",
            Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        });
        Activated += (_, _) => ShowState();

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var test = new Button { Content = "Coba sekarang", Width = 110, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        test.Click += (_, _) => Screensaver.Preview();
        var close = new Button { Content = "Tutup", Width = 96, Height = 32, IsDefault = true, IsCancel = true };
        close.Click += (_, _) => Close();
        row.Children.Add(test);
        row.Children.Add(close);
        panel.Children.Add(row);

        MaxHeight = SystemParameters.WorkArea.Height - 24;
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        ShowFolder();
    }

    static CheckBox Check(string text, bool value, Action<bool> set, double top)
    {
        var cb = new CheckBox { Content = new TextBlock { Text = text, Foreground = Fg }, IsChecked = value, Margin = new Thickness(0, top, 0, 0) };
        cb.Checked += (_, _) => set(true);
        cb.Unchecked += (_, _) => set(false);
        return cb;
    }

    void PickFolder()
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Pilih folder foto untuk screensaver",
            SelectedPath = Screensaver.Folder,
            ShowNewFolderButton = false,
        };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        Store.SaverFolder = dlg.SelectedPath;
        Save();
        ShowFolder();
    }

    void ShowFolder()
    {
        _folder.Text = Screensaver.Folder;
        Recount();
    }

    void Recount()
    {
        int run = ++_countRun;
        _count.Text = "Menghitung foto…";
        Task.Run(() => Screensaver.ListPhotos().Length).ContinueWith(t =>
        {
            if (run != _countRun) return;
            int n = t.Result;
            _count.Text = n == 0 ? "Tidak ada foto di folder ini" : n >= 20000 ? "20.000+ foto" : $"{n:N0} foto".Replace(',', '.');
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    static void Save() => Store.SaveSettings();
}
