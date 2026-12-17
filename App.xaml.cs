using System.IO;
using System.Windows;

namespace FotoZoom;

public partial class App : Application
{
    void OnStartup(object sender, StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, ex) =>
        {
            LogError(ex.Exception);
            ex.Handled = true; // jangan sampai seluruh penampil tertutup karena satu aksi gagal
        };

        if (Screensaver.TryRun(this, e.Args)) return; // dipanggil sebagai screensaver (/s, /p, /c)

        string? path = e.Args.FirstOrDefault();
        if (path == null)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Buka foto",
                Filter = "Gambar|*.jpg;*.jpeg;*.jfif;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.heif;*.ico|Semua file|*.*",
            };
            if (dlg.ShowDialog() != true) { Shutdown(); return; }
            path = dlg.FileName;
        }

        try
        {
            new MainWindow(Path.GetFullPath(path)).Show();
        }
        catch (Exception ex)
        {
            LogError(ex);
            MessageBox.Show($"Tidak bisa membuka gambar:\n{path}\n\n{ex.Message}", "FotoZoom",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    internal static void LogError(Exception ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sandy Mind", "FotoZoom");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { }
    }
}
