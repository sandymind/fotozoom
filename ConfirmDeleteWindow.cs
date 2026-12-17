using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FotoZoom;

/// <summary>Konfirmasi kecil bergaya gelap sebelum memindahkan foto ke Recycle Bin.</summary>
sealed class ConfirmDeleteWindow : Window
{
    public bool DontAskAgain { get; private set; }

    public ConfirmDeleteWindow(string fileName, ImageSource? thumb)
    {
        Title = "Hapus foto";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x22));
        Foreground = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE));
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

        var head = new DockPanel();
        if (thumb != null)
        {
            var img = new Image { Source = thumb, Width = 64, Height = 64, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 14, 0) };
            DockPanel.SetDock(img, Dock.Left);
            head.Children.Add(img);
        }
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = "Hapus foto ini?", FontSize = 18, FontWeight = FontWeights.SemiBold });
        texts.Children.Add(new TextBlock { Text = fileName, Foreground = Brushes.Gainsboro, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) });
        head.Children.Add(texts);
        root.Children.Add(head);

        root.Children.Add(new TextBlock
        {
            Text = "Foto akan dipindahkan ke Recycle Bin dan masih bisa dikembalikan dari sana.",
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 14, 0, 0),
        });

        var dontAsk = new CheckBox
        {
            Content = new TextBlock { Text = "Jangan tanya lagi", Foreground = Foreground },
            Margin = new Thickness(0, 14, 0, 0),
        };
        root.Children.Add(dontAsk);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "Batal", IsCancel = true, Width = 92, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        var delete = new Button
        {
            Content = "Hapus", IsDefault = true, Width = 92, Height = 32,
            Background = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)), Foreground = Brushes.White, BorderThickness = new Thickness(0),
        };
        delete.Click += (_, _) => { DontAskAgain = dontAsk.IsChecked == true; DialogResult = true; };
        buttons.Children.Add(cancel);
        buttons.Children.Add(delete);
        root.Children.Add(buttons);

        Content = root;
        Loaded += (_, _) => delete.Focus();
    }
}
