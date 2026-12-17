using System.Globalization;
using System.IO;

namespace FotoZoom;

/// <summary>
/// Data milik FotoZoom sendiri: pengaturan + rotasi/bintang per foto.
/// File foto asli tidak pernah diubah (non-destruktif). Disimpan di
/// %LOCALAPPDATA%\Sandy Mind\FotoZoom\ sebagai teks sederhana.
/// </summary>
static class Store
{
    static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sandy Mind", "FotoZoom");
    static readonly string SettingsFile = Path.Combine(Dir, "settings.ini");
    static readonly string PhotosFile = Path.Combine(Dir, "photos.tsv");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Pengaturan
    public static double SlideSeconds = 4;   // jeda slideshow
    public static double Dim = 0;            // kegelapan latar 0..0.85 (0 = transparan)
    public static bool Shadow = true;        // bayangan di belakang foto
    public static bool ConfirmDelete = true; // tanya dulu sebelum memindahkan foto ke Recycle Bin
    public static SlideStyle Style = SlideStyle.KenBurns; // gaya slideshow
    public static int ZoomLimit = 125;       // pembesaran maks. slideshow dari ukuran asli foto (%); 0 = isi layar tanpa batas
    public static bool Music = false;        // putar/lanjutkan musik YouTube/Spotify saat slideshow
    public static bool SlideClear = false;   // slideshow dengan latar transparan (desktop terlihat); default hitam

    // Screensaver
    public static string SaverFolder = "";   // kosong = folder Pictures
    public static bool SaverSubfolders = true;
    public static bool SaverShuffle = true;
    public static SlideStyle SaverStyle = SlideStyle.KenBurns;
    public static double SaverSeconds = 6;
    public static SaverBg SaverBackground = SaverBg.Black; // latar screensaver (default hitam: layar tertutup)
    public static bool SaverClear => SaverBackground != SaverBg.Black;

    sealed class PhotoInfo { public int Rotation; public bool Star; }
    static readonly Dictionary<string, PhotoInfo> Photos = new(StringComparer.OrdinalIgnoreCase);
    static bool _loaded;

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            bool hasBg = false;
            if (File.Exists(SettingsFile))
                foreach (var line in File.ReadAllLines(SettingsFile))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "slideSeconds" when double.TryParse(v, NumberStyles.Float, Inv, out var d): SlideSeconds = Math.Max(1, Math.Min(60, d)); break;
                        case "dim" when double.TryParse(v, NumberStyles.Float, Inv, out var d): Dim = Math.Max(0, Math.Min(0.85, d)); break;
                        case "shadow": Shadow = v != "0"; break;
                        case "confirmDelete": ConfirmDelete = v != "0"; break;
                        case "style" when Enum.TryParse<SlideStyle>(v, out var st): Style = st; break;
                        case "music": Music = v == "1"; break;
                        case "slideClear": SlideClear = v == "1"; break;
                        case "zoomLimit" when int.TryParse(v, out var zl): ZoomLimit = zl; break;
                        case "saverFolder": SaverFolder = v; break;
                        case "saverClear": if (v == "1" && !hasBg) SaverBackground = SaverBg.Desktop; break; // pengaturan lama (≤1.6.2)
                        case "saverBg":
                            hasBg = true;
                            SaverBackground = v switch { "desktop" => SaverBg.Desktop, "wallpaper" => SaverBg.Wallpaper, _ => SaverBg.Black };
                            break;
                        case "saverSubfolders": SaverSubfolders = v != "0"; break;
                        case "saverShuffle": SaverShuffle = v != "0"; break;
                        case "saverStyle" when Enum.TryParse<SlideStyle>(v, out var ss) && ss != SlideStyle.Normal: SaverStyle = ss; break;
                        case "saverSeconds" when double.TryParse(v, NumberStyles.Float, Inv, out var d): SaverSeconds = Math.Max(2, Math.Min(60, d)); break;
                    }
                }
            if (File.Exists(PhotosFile))
                foreach (var line in File.ReadAllLines(PhotosFile))
                {
                    var p = line.Split('\t');
                    if (p.Length < 3) continue;
                    Photos[p[0]] = new PhotoInfo
                    {
                        Rotation = int.TryParse(p[1], NumberStyles.Integer, Inv, out var r) ? Mod360(r) : 0,
                        Star = p[2] == "1",
                    };
                }
        }
        catch { /* data rusak: mulai dari kosong */ }
    }

    public static void SaveSettings()
    {
        Write(SettingsFile, new[]
        {
            "slideSeconds=" + SlideSeconds.ToString(Inv),
            "dim=" + Dim.ToString("0.###", Inv),
            "shadow=" + (Shadow ? "1" : "0"),
            "confirmDelete=" + (ConfirmDelete ? "1" : "0"),
            "style=" + Style,
            "music=" + (Music ? "1" : "0"),
            "slideClear=" + (SlideClear ? "1" : "0"),
            "saverFolder=" + SaverFolder,
            "saverBg=" + SaverBackground.ToString().ToLowerInvariant(),
            "saverSubfolders=" + (SaverSubfolders ? "1" : "0"),
            "saverShuffle=" + (SaverShuffle ? "1" : "0"),
            "saverStyle=" + SaverStyle,
            "saverSeconds=" + SaverSeconds.ToString(Inv),
            "zoomLimit=" + ZoomLimit,
        });
    }

    public static int GetRotation(string path) => Photos.TryGetValue(path, out var i) ? i.Rotation : 0;
    public static bool IsStarred(string path) => Photos.TryGetValue(path, out var i) && i.Star;

    public static void SetRotation(string path, int degrees) => Update(path, i => i.Rotation = Mod360(degrees));
    public static void SetStar(string path, bool star) => Update(path, i => i.Star = star);

    /// <summary>Lupakan rotasi/bintang foto yang sudah dihapus.</summary>
    public static void Forget(string path) => Update(path, i => { i.Rotation = 0; i.Star = false; });

    static void Update(string path, Action<PhotoInfo> change)
    {
        if (!Photos.TryGetValue(path, out var info)) Photos[path] = info = new PhotoInfo();
        change(info);
        if (info.Rotation == 0 && !info.Star) Photos.Remove(path);
        Write(PhotosFile, Photos.Select(kv => $"{kv.Key}\t{kv.Value.Rotation}\t{(kv.Value.Star ? 1 : 0)}"));
    }

    public static int Mod360(int d) => ((d % 360) + 360) % 360;

    static void Write(string file, IEnumerable<string> lines)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            string tmp = file + ".tmp";
            File.WriteAllLines(tmp, lines);
            if (File.Exists(file)) File.Replace(tmp, file, null);
            else File.Move(tmp, file);
        }
        catch { /* gagal simpan tidak boleh mengganggu tampilan foto */ }
    }
}
