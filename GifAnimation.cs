using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FotoZoom;

/// <summary>Satu frame GIF: potongan gambar (bukan selalu selebar kanvas) + posisi, jeda, dan cara dibuang.</summary>
sealed class GifFrame
{
    public int X, Y, W, H;
    public int[] Pixels = [];  // BGRA, alpha 0 = transparan
    public int DelayMs;
    public int Disposal;        // 0/1 = biarkan, 2 = hapus ke transparan, 3 = kembalikan ke sebelumnya
}

/// <summary>Data GIF yang sudah didecode. Dibuat di thread latar (hanya array biasa, aman lintas thread).</summary>
sealed class GifData
{
    public int Width, Height;
    public GifFrame[] Frames = [];

    /// <summary>Kembalikan null jika bukan GIF beranimasi (0-1 frame).</summary>
    public static GifData? TryDecode(BitmapDecoder dec)
    {
        if (dec is not GifBitmapDecoder || dec.Frames.Count < 2) return null;

        int w = 0, h = 0;
        try
        {
            w = Convert.ToInt32(dec.Metadata?.GetQuery("/logscrdesc/Width") ?? 0);
            h = Convert.ToInt32(dec.Metadata?.GetQuery("/logscrdesc/Height") ?? 0);
        }
        catch { /* sebagian GIF tidak punya metadata kanvas */ }

        var frames = new GifFrame[dec.Frames.Count];
        for (int i = 0; i < frames.Length; i++)
        {
            BitmapFrame src = dec.Frames[i];
            var md = src.Metadata as BitmapMetadata;
            var f = new GifFrame
            {
                X = Query(md, "/imgdesc/Left", 0),
                Y = Query(md, "/imgdesc/Top", 0),
                W = src.PixelWidth,
                H = src.PixelHeight,
                // Jeda dalam 1/100 detik. 0-1 dipakai banyak GIF lama; browser memperlakukannya sebagai 100 ms.
                DelayMs = Query(md, "/grctlext/Delay", 10) is var d && d >= 2 ? d * 10 : 100,
                Disposal = Query(md, "/grctlext/Disposal", 0),
            };
            var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            f.Pixels = new int[f.W * f.H];
            bgra.CopyPixels(f.Pixels, f.W * 4, 0);
            frames[i] = f;
            w = Math.Max(w, f.X + f.W);
            h = Math.Max(h, f.Y + f.H);
        }
        return new GifData { Width = w, Height = h, Frames = frames };
    }

    static int Query(BitmapMetadata? md, string q, int fallback)
    {
        try { return md?.GetQuery(q) is { } v ? Convert.ToInt32(v) : fallback; }
        catch { return fallback; }
    }
}

/// <summary>
/// Memutar GIF dengan menyusun frame satu per satu ke satu WriteableBitmap (hemat memori:
/// tidak menyimpan semua frame utuh). Dibuat dan dijalankan di thread UI.
/// </summary>
sealed class GifPlayer
{
    readonly GifData _gif;
    readonly int[] _canvas;
    int[]? _saved;           // isi kanvas sebelum frame "kembalikan ke sebelumnya"
    int _index = -1;
    readonly DispatcherTimer _timer;
    readonly Stopwatch _clock = new();
    long _nextDueMs;

    public WriteableBitmap Bitmap { get; }

    public GifPlayer(GifData gif)
    {
        _gif = gif;
        _canvas = new int[gif.Width * gif.Height];
        Bitmap = new WriteableBitmap(gif.Width, gif.Height, 96, 96, PixelFormats.Bgra32, null);
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(10) };
        _timer.Tick += (_, _) => Tick();
        ShowNext();
        Publish();
    }

    public void Start()
    {
        _clock.Restart();
        _nextDueMs = _gif.Frames[_index].DelayMs;
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    void Tick()
    {
        long now = _clock.ElapsedMilliseconds;
        if (now < _nextDueMs) return;
        // Kalau tertinggal jauh (mis. jendela sempat sibuk), lompati frame tapi tetap susun berurutan
        // agar hasil gambar benar; batasi supaya tidak macet.
        int guard = 0;
        while (now >= _nextDueMs && guard++ < _gif.Frames.Length)
        {
            ShowNext();
            _nextDueMs += _gif.Frames[_index].DelayMs;
        }
        if (now >= _nextDueMs) _nextDueMs = now + _gif.Frames[_index].DelayMs;
        Publish();
    }

    void ShowNext()
    {
        int W = _gif.Width;
        // Buang frame sebelumnya sesuai aturannya.
        if (_index >= 0)
        {
            var prev = _gif.Frames[_index];
            if (prev.Disposal == 2) FillRect(prev, 0);
            else if (prev.Disposal == 3 && _saved != null) Array.Copy(_saved, _canvas, _canvas.Length);
        }

        _index = (_index + 1) % _gif.Frames.Length;
        if (_index == 0) Array.Clear(_canvas, 0, _canvas.Length); // mulai putaran baru dari kanvas kosong

        var f = _gif.Frames[_index];
        if (f.Disposal == 3)
        {
            _saved ??= new int[_canvas.Length];
            Array.Copy(_canvas, _saved, _canvas.Length);
        }

        for (int y = 0; y < f.H; y++)
        {
            int cy = f.Y + y;
            if (cy < 0 || cy >= _gif.Height) continue;
            int src = y * f.W, dst = cy * W + f.X;
            for (int x = 0; x < f.W; x++)
            {
                int cx = f.X + x;
                if (cx < 0 || cx >= W) continue;
                int p = f.Pixels[src + x];
                if ((p >>> 24) != 0) _canvas[dst + x] = p; // piksel transparan GIF = biarkan isi lama
            }
        }
    }

    void FillRect(GifFrame f, int value)
    {
        for (int y = Math.Max(0, f.Y); y < Math.Min(_gif.Height, f.Y + f.H); y++)
        for (int x = Math.Max(0, f.X); x < Math.Min(_gif.Width, f.X + f.W); x++)
            _canvas[y * _gif.Width + x] = value;
    }

    void Publish() =>
        Bitmap.WritePixels(new Int32Rect(0, 0, _gif.Width, _gif.Height), _canvas, _gif.Width * 4, 0);
}
