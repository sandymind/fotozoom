using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FotoZoom;

/// <summary>
/// Membaca level suara yang sedang diputar Windows (YouTube di browser, Spotify, dll.) lewat
/// peak meter perangkat output, lalu mendeteksi ketukan (beat) secara sederhana.
/// Tidak merekam atau menyimpan audio apa pun; hanya membaca angka level 0..1.
/// </summary>
sealed class BeatMeter
{
    readonly IAudioMeterInformation? _meter;
    double _avg = 0.01, _lastBeat = -10, _level;

    public bool Available => _meter != null;
    /// <summary>Level terakhir 0..1 (dihaluskan).</summary>
    public double Level => _level;

    public BeatMeter()
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out var dev) != 0) return;
            var iid = typeof(IAudioMeterInformation).GUID;
            if (dev.Activate(ref iid, 1 /*CLSCTX_INPROC_SERVER*/, IntPtr.Zero, out var obj) != 0) return;
            _meter = obj as IAudioMeterInformation;
        }
        catch { _meter = null; }
    }

    public double Peak()
    {
        try { return _meter != null && _meter.GetPeakValue(out float p) == 0 ? p : 0; }
        catch { return 0; }
    }

    /// <summary>Panggil tiap frame. Mengembalikan kekuatan ketukan (0 = tidak ada ketukan).</summary>
    public double Update(double now, double dt)
    {
        double p = Peak();
        double e = p * p;
        _level += (p - _level) * Math.Min(1, dt * 12);
        double beat = 0;
        if (e > _avg * 1.6 + 0.004 && now - _lastBeat > 0.28)
        {
            beat = Math.Min(1, (e - _avg) / Math.Max(0.02, _avg * 2));
            _lastBeat = now;
        }
        _avg += (e - _avg) * Math.Min(1, dt * 1.2); // rata-rata ~1 detik
        return beat;
    }

    // ---- Core Audio COM ----

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }
}

/// <summary>Kontrol musik sederhana: tombol media Play/Pause + judul lagu dari jendela Spotify/YouTube.</summary>
static class MediaControl
{
    public static void PlayPause()
    {
        const byte VK_MEDIA_PLAY_PAUSE = 0xB3;
        keybd_event(VK_MEDIA_PLAY_PAUSE, 0, 1 /*EXTENDEDKEY*/, UIntPtr.Zero);
        keybd_event(VK_MEDIA_PLAY_PAUSE, 0, 1 | 2 /*KEYUP*/, UIntPtr.Zero);
    }

    /// <summary>Judul lagu yang sedang diputar (perkiraan terbaik), atau null.</summary>
    public static string? NowPlaying()
    {
        try
        {
            // Spotify desktop: judul jendela = "Artis - Lagu" saat memutar.
            foreach (var p in Process.GetProcessesByName("Spotify"))
            {
                string t = p.MainWindowTitle;
                if (t.Length > 0 && !t.StartsWith("Spotify", StringComparison.OrdinalIgnoreCase)) return t;
            }
        }
        catch { }

        // Browser: tab YouTube / YouTube Music / Spotify Web yang aktif.
        string? found = null;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            int len = GetWindowTextLength(h);
            if (len == 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(h, sb, sb.Capacity);
            string t = sb.ToString();
            int yt = t.IndexOf(" - YouTube", StringComparison.Ordinal);
            if (yt > 0)
            {
                // Buang penghitung notifikasi di depan, mis. "(3) Judul lagu".
                found = System.Text.RegularExpressions.Regex.Replace(t.Substring(0, yt), @"^\(\d+\)\s*", "");
                return false;
            }
            int sp = t.IndexOf(" • Spotify", StringComparison.Ordinal);
            if (sp > 0) { found = t.Substring(0, sp); return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
