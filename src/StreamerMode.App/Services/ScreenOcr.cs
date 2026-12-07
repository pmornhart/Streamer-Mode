using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using StreamerMode.Core.Detection;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;
using OcrLine = StreamerMode.Core.Detection.OcrLine;
using OcrWord = StreamerMode.Core.Detection.OcrWord;

namespace StreamerMode.App.Services;

/// <summary>
/// Liest den Text auf einem Monitor mit der in Windows eingebauten Texterkennung.
///
/// Schnell, weil nur gelesen wird, was sich seit dem letzten Mal geändert hat: Der Bildschirm wird in
/// Streifen geteilt, je Streifen ein Fingerabdruck verglichen, und nur geänderte Streifen gehen in die
/// Texterkennung. Ein ruhiger Bildschirm kostet so fast nichts, und der Takt kann sehr kurz sein.
///
/// CopyFromScreen nutzt BitBlt ohne CAPTUREBLT: Unsere Overlay-Fenster sind auf dem Foto nicht zu sehen,
/// die Erkennung liest also den echten Text darunter.
/// </summary>
public sealed class ScreenOcr
{
    private const int BandHeight = 48;

    private readonly OcrEngine _engine;
    private readonly ConcurrentDictionary<string, MonitorState> _state = new();

    private sealed class MonitorState
    {
        public readonly ChangeBands Bands = new(BandHeight);
        public List<OcrLine> Lines = new();
        public Drawing.Size Size;
    }

    public ScreenOcr()
    {
        _engine = OcrEngine.TryCreateFromUserProfileLanguages()
                  ?? TryLang("de-DE") ?? TryLang("en-US")
                  ?? throw new InvalidOperationException(
                      "Keine Texterkennung verfügbar. Bitte in Windows unter Einstellungen → Zeit und Sprache → Sprache " +
                      "ein Sprachpaket (z. B. Deutsch) mit „Optische Zeichenerkennung“ installieren.");
        Log.Write("Texterkennung: " + _engine.RecognizerLanguage.DisplayName);
    }

    private static OcrEngine? TryLang(string tag)
    {
        try { return OcrEngine.TryCreateFromLanguage(new Language(tag)); } catch { return null; }
    }

    /// <summary>Liest einen Monitor. Wörter in physischen Pixeln relativ zur linken oberen Ecke des Monitors.</summary>
    /// <returns>Alle Zeilen und ob sich etwas geändert hat.</returns>
    public async Task<(List<OcrLine> Lines, bool Changed)> ReadAsync(string monitorId, Drawing.Rectangle bounds, double scale)
    {
        var st = _state.GetOrAdd(monitorId, _ => new MonitorState());
        if (st.Size != bounds.Size) { st.Bands.Reset(); st.Lines = new(); st.Size = bounds.Size; }

        using var shot = new Drawing.Bitmap(bounds.Width, bounds.Height, Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(shot))
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);

        var dirty = st.Bands.Update(BandHashes(shot), bounds.Height);
        if (dirty.Count == 0) return (st.Lines, false);

        var fresh = new List<OcrLine>();
        foreach (var (y, h) in dirty)
            fresh.AddRange(await RecognizeStripAsync(shot, new Drawing.Rectangle(0, y, bounds.Width, h), scale));

        st.Lines = ChangeBands.Merge(st.Lines, dirty, fresh);
        return (st.Lines, true);
    }

    public void ClearCache()
    {
        foreach (var s in _state.Values) s.Bands.Reset();
    }

    private async Task<List<OcrLine>> RecognizeStripAsync(Drawing.Bitmap shot, Drawing.Rectangle strip, double scale)
    {
        double s = Math.Clamp(scale, 0.5, 3);
        uint max = OcrEngine.MaxImageDimension;
        int w = (int)(strip.Width * s), h = (int)(strip.Height * s);
        if (w > max) { s = (double)max / strip.Width; w = (int)max; h = (int)(strip.Height * s); }
        // Texterkennung verlangt eine Mindestgröße
        if (h < 40) { s = Math.Max(s, 40.0 / strip.Height); w = (int)(strip.Width * s); h = (int)(strip.Height * s); }

        using var img = new Drawing.Bitmap(w, h, Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(img))
        {
            g.InterpolationMode = Math.Abs(s - 1) < 0.01
                ? Drawing.Drawing2D.InterpolationMode.NearestNeighbor
                : Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(shot, new Drawing.Rectangle(0, 0, w, h), strip, Drawing.GraphicsUnit.Pixel);
        }

        var lines = new List<OcrLine>();
        int tileH = (int)Math.Min(h, max), overlap = 160;
        for (int ty = 0; ty < h; ty += Math.Max(1, tileH - overlap))
        {
            int ch = Math.Min(tileH, h - ty);
            using var sb = ToSoftwareBitmap(img, new Drawing.Rectangle(0, ty, w, ch));
            var result = await _engine.RecognizeAsync(sb);
            foreach (var line in result.Lines)
            {
                lines.Add(new OcrLine(line.Words.Select(wd => new OcrWord(wd.Text, new PixelRect(
                    strip.X + wd.BoundingRect.X / s,
                    strip.Y + (wd.BoundingRect.Y + ty) / s,
                    wd.BoundingRect.Width / s,
                    wd.BoundingRect.Height / s))).ToList()));
            }
            if (ty + ch >= h) break;
        }
        return lines;
    }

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

    /// <summary>Fingerabdruck je Streifen über jedes Pixel (wenige Millisekunden, verpasst keine Änderung).</summary>
    private static unsafe long[] BandHashes(Drawing.Bitmap bmp)
    {
        int bands = (bmp.Height + BandHeight - 1) / BandHeight;
        var hashes = new long[bands];
        var data = bmp.LockBits(new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height),
            Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppArgb);
        try
        {
            byte* basePtr = (byte*)data.Scan0;
            for (int b = 0; b < bands; b++)
            {
                long hash = 1469598103934665603L;
                int y0 = b * BandHeight, y1 = Math.Min(bmp.Height, y0 + BandHeight);
                for (int y = y0; y < y1; y++)
                {
                    ulong* row = (ulong*)(basePtr + y * data.Stride);
                    int pairs = bmp.Width / 2;
                    for (int x = 0; x < pairs; x++)
                        hash = (hash ^ (long)row[x]) * 1099511628211L;
                    if ((bmp.Width & 1) == 1)
                        hash = (hash ^ ((uint*)row)[bmp.Width - 1]) * 1099511628211L;
                }
                hashes[b] = hash;
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return hashes;
    }
}
