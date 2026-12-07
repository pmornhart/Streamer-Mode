using System.Runtime.InteropServices.WindowsRuntime;
using StreamerMode.Core.Detection;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using OcrLine = StreamerMode.Core.Detection.OcrLine;
using OcrWord = StreamerMode.Core.Detection.OcrWord;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace StreamerMode.App.Services;

/// <summary>
/// Macht ein Bildschirmfoto eines Monitors und liest den Text mit der in Windows eingebauten Texterkennung.
/// Wichtig: CopyFromScreen nutzt BitBlt ohne CAPTUREBLT. Dadurch sind unsere eigenen (geschichteten)
/// Overlay-Fenster auf dem Foto nicht zu sehen. Die Texterkennung liest also den echten Text darunter,
/// während OBS (Bildschirmaufnahme über DXGI) die schwarzen Balken sieht.
/// </summary>
public sealed class ScreenOcr
{
    private readonly OcrEngine _engine;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Hash, List<OcrLine> Lines)> _cache = new();

    public ScreenOcr()
    {
        _engine = OcrEngine.TryCreateFromUserProfileLanguages()
                  ?? TryLang("de-DE") ?? TryLang("en-US")
                  ?? throw new InvalidOperationException(
                      "Keine Texterkennung verfügbar. Bitte in Windows unter Einstellungen → Zeit und Sprache → Sprache " +
                      "ein Sprachpaket (z. B. Deutsch) mit „Optische Zeichenerkennung“ installieren.");
        Log.Write("Texterkennung: " + _engine.RecognizerLanguage.DisplayName);
    }

    public string LanguageName => _engine.RecognizerLanguage.DisplayName;

    private static OcrEngine? TryLang(string tag)
    {
        try { return OcrEngine.TryCreateFromLanguage(new Language(tag)); } catch { return null; }
    }

    /// <summary>Liest einen Monitor. Koordinaten der Wörter: physische Pixel relativ zur linken oberen Ecke des Monitors.</summary>
    public async Task<List<OcrLine>> ReadAsync(string monitorId, Drawing.Rectangle bounds, double scale)
    {
        using var shot = new Drawing.Bitmap(bounds.Width, bounds.Height, Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(shot))
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);

        long hash = QuickHash(shot);
        if (_cache.TryGetValue(monitorId, out var cached) && cached.Hash == hash)
            return cached.Lines; // Bild unverändert, Texterkennung sparen

        uint max = OcrEngine.MaxImageDimension;
        double s = Math.Max(0.5, scale);
        int w = (int)(bounds.Width * s), h = (int)(bounds.Height * s);

        Drawing.Bitmap input = shot;
        Drawing.Bitmap? scaled = null;
        if (Math.Abs(s - 1.0) > 0.01)
        {
            scaled = new Drawing.Bitmap(w, h, Imaging.PixelFormat.Format32bppArgb);
            using var g = Drawing.Graphics.FromImage(scaled);
            g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(shot, 0, 0, w, h);
            input = scaled;
        }

        try
        {
            var lines = new List<OcrLine>();
            // Zu große Bilder in überlappende Kacheln teilen (Grenze der Windows-Texterkennung).
            int tileW = (int)Math.Min(w, max), tileH = (int)Math.Min(h, max);
            int overlap = 200;
            for (int ty = 0; ty < h; ty += Math.Max(1, tileH - overlap))
            {
                for (int tx = 0; tx < w; tx += Math.Max(1, tileW - overlap))
                {
                    int cw = Math.Min(tileW, w - tx), ch = Math.Min(tileH, h - ty);
                    using var sb = ToSoftwareBitmap(input, new Drawing.Rectangle(tx, ty, cw, ch));
                    var result = await _engine.RecognizeAsync(sb);
                    foreach (var line in result.Lines)
                    {
                        var words = line.Words.Select(wd => new OcrWord(wd.Text, new PixelRect(
                            (wd.BoundingRect.X + tx) / s, (wd.BoundingRect.Y + ty) / s,
                            wd.BoundingRect.Width / s, wd.BoundingRect.Height / s))).ToList();
                        lines.Add(new OcrLine(words));
                    }
                    if (tx + cw >= w) break;
                }
                if (ty + tileH >= h) break;
            }
            _cache[monitorId] = (hash, lines);
            return lines;
        }
        finally
        {
            scaled?.Dispose();
        }
    }

    public void ClearCache() => _cache.Clear();

    private static SoftwareBitmap ToSoftwareBitmap(Drawing.Bitmap bmp, Drawing.Rectangle area)
    {
        var data = bmp.LockBits(area, Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int rowBytes = area.Width * 4;
            var pixels = new byte[rowBytes * area.Height];
            for (int y = 0; y < area.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * rowBytes, rowBytes);
            return SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
                area.Width, area.Height, BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>Grober Fingerabdruck des Bildes (jedes 8. Pixel), um unveränderte Bildschirme zu überspringen.</summary>
    private static unsafe long QuickHash(Drawing.Bitmap bmp)
    {
        var rect = new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppArgb);
        try
        {
            long hash = 1469598103934665603L;
            byte* basePtr = (byte*)data.Scan0;
            for (int y = 0; y < bmp.Height; y += 4)
            {
                uint* row = (uint*)(basePtr + y * data.Stride);
                for (int x = (y / 4) % 8; x < bmp.Width; x += 8)
                    hash = (hash ^ row[x]) * 1099511628211L;
            }
            return hash;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }
}
