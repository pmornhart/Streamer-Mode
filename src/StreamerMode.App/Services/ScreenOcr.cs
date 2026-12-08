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
    /// <summary>Große Änderungen werden in Stücke dieser Höhe geteilt und gleichzeitig gelesen.</summary>
    private const int ChunkHeight = 6 * BandHeight;
    /// <summary>Überlappung, damit keine Textzeile an einer Stückgrenze verloren geht.</summary>
    private const int ChunkOverlap = BandHeight;

    /// <summary>Erkenner zum Ausleihen: mehrere Monitore und Stücke lesen gleichzeitig, jeder Erkenner aber nur eins.</summary>
    private readonly ConcurrentBag<OcrEngine> _engines;
    private readonly SemaphoreSlim _free;
    private readonly ConcurrentDictionary<string, MonitorState> _state = new();

    private sealed class MonitorState
    {
        public readonly ChangeBands Bands = new(BandHeight);
        public List<OcrLine> Lines = new();
        public Drawing.Size Size;
        public Drawing.Bitmap? Shot;
        /// <summary>Bereiche, die im Blitz-Durchgang nur grob gelesen wurden und noch genau gelesen werden.</summary>
        public List<(int Y, int Height)> Refine = new();
        public volatile bool ResetWanted;
    }

    public ScreenOcr()
    {
        var first = OcrEngine.TryCreateFromUserProfileLanguages()
                  ?? TryLang("de-DE") ?? TryLang("en-US")
                  ?? throw new InvalidOperationException(
                      "Keine Texterkennung verfügbar. Bitte in Windows unter Einstellungen → Zeit und Sprache → Sprache " +
                      "ein Sprachpaket (z. B. Deutsch) mit „Optische Zeichenerkennung“ installieren.");
        // Mehrere Erkenner, damit große Änderungen auf mehreren Kernen gleichzeitig gelesen werden.
        int count = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        var list = new List<OcrEngine> { first };
        for (int i = 1; i < count; i++)
        {
            try { if (OcrEngine.TryCreateFromLanguage(first.RecognizerLanguage) is { } e) list.Add(e); }
            catch { break; }
        }
        _engines = new ConcurrentBag<OcrEngine>(list);
        _free = new SemaphoreSlim(list.Count, list.Count);
        Log.Write($"Texterkennung: {first.RecognizerLanguage.DisplayName}, {list.Count} parallel");
    }

    private static OcrEngine? TryLang(string tag)
    {
        try { return OcrEngine.TryCreateFromLanguage(new Language(tag)); } catch { return null; }
    }

    /// <summary>Liest einen Monitor. Wörter in physischen Pixeln relativ zur linken oberen Ecke des Monitors.</summary>
    /// <returns>Alle Zeilen und ob sich etwas geändert hat.</returns>
    /// <remarks>
    /// Blitz-Durchgang: Ändert sich viel auf einmal (Fensterwechsel, Scrollen), wird zuerst ohne Vergrößerung gelesen
    /// – das ist etwa doppelt so schnell und findet fast alles. Im nächsten Takt wird derselbe Bereich genau nachgelesen.
    /// </remarks>
    /// <param name="ownBars">
    /// Wo gerade unsere eigenen Balken auf dem Bildschirm liegen (Monitor-Koordinaten). Windows nimmt sie auf
    /// manchen Systemen mit aufs Bildschirmfoto – dann würde der Text darunter „verschwinden“ und der Balken
    /// wieder gehen. Darum wird dort der Inhalt direkt vom Fenster darunter geholt (PrintWindow).
    /// </param>
    public async Task<(List<OcrLine> Lines, bool Changed, bool Exact)> ReadAsync(string monitorId, Drawing.Rectangle bounds, double scale,
        IReadOnlyList<PixelRect>? ownBars = null)
    {
        var st = _state.GetOrAdd(monitorId, _ => new MonitorState());
        if (st.ResetWanted) { st.ResetWanted = false; st.Bands.Reset(); st.Refine = new(); }
        if (st.Size != bounds.Size || st.Shot == null)
        {
            st.Bands.Reset(); st.Lines = new(); st.Refine = new(); st.Size = bounds.Size;
            st.Shot?.Dispose();
            st.Shot = new Drawing.Bitmap(bounds.Width, bounds.Height, Imaging.PixelFormat.Format32bppArgb);
        }
        var shot = st.Shot;
        using (var g = Drawing.Graphics.FromImage(shot))
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
        if (ownBars is { Count: > 0 }) PaintUnderBars(shot, bounds, ownBars);

        var dirty = st.Bands.Update(BandHashes(shot), bounds.Height);
        if (dirty.Count == 0)
        {
            if (st.Refine.Count == 0) return (st.Lines, false, true);
            // Ruhiger Moment: grob gelesene Bereiche jetzt genau lesen
            var refine = st.Refine;
            st.Refine = new();
            var exact = await RecognizeAsync(shot, refine, bounds.Width, scale);
            st.Lines = ChangeBands.Merge(st.Lines, refine, exact);
            return (st.Lines, true, true);
        }

        int total = dirty.Sum(d => d.Height);
        bool flash = scale > 1.05 && total > 4 * ChunkHeight;
        var fresh = await RecognizeAsync(shot, dirty, bounds.Width, flash ? 1.0 : scale);
        st.Lines = ChangeBands.Merge(st.Lines, dirty, fresh);
        st.Refine = flash ? dirty : RemoveCovered(st.Refine, dirty);
        // Nach einem groben Durchgang ist noch nicht sicher, dass etwas wirklich weg ist
        return (st.Lines, true, !flash && st.Refine.Count == 0);
    }

    /// <summary>Ersetzt die Stellen unter unseren Balken durch den echten Fensterinhalt.</summary>
    private static void PaintUnderBars(Drawing.Bitmap shot, Drawing.Rectangle bounds, IReadOnlyList<PixelRect> bars)
    {
        var windows = new Dictionary<IntPtr, (Drawing.Bitmap? Bmp, Drawing.Rectangle Rect)>();
        try
        {
            using var g = Drawing.Graphics.FromImage(shot);
            uint ownPid = (uint)Environment.ProcessId;
            foreach (var bar in bars)
            {
                var r = Drawing.Rectangle.Intersect(
                    Drawing.Rectangle.Round(new Drawing.RectangleF((float)bar.X - 2, (float)bar.Y - 2, (float)bar.Width + 4, (float)bar.Height + 4)),
                    new Drawing.Rectangle(0, 0, bounds.Width, bounds.Height));
                if (r.Width <= 0 || r.Height <= 0) continue;

                // Fenster unter der Balkenmitte (unser Overlay ist klick-durchlässig und wird dabei übersprungen)
                var pt = new Native.Win32Windows.POINT { X = bounds.X + r.X + r.Width / 2, Y = bounds.Y + r.Y + r.Height / 2 };
                var hwnd = Native.Win32Windows.GetAncestor(Native.Win32Windows.WindowFromPoint(pt), Native.Win32Windows.GA_ROOT);
                if (hwnd == IntPtr.Zero) continue;
                Native.Win32Windows.GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == ownPid) continue;

                if (!windows.TryGetValue(hwnd, out var win))
                {
                    win = (null, Drawing.Rectangle.Empty);
                    if (Native.Win32Windows.GetWindowRect(hwnd, out var wr) && wr.Right > wr.Left && wr.Bottom > wr.Top)
                    {
                        var rect = Drawing.Rectangle.FromLTRB(wr.Left, wr.Top, wr.Right, wr.Bottom);
                        var bmp = new Drawing.Bitmap(rect.Width, rect.Height, Imaging.PixelFormat.Format32bppArgb);
                        using (var wg = Drawing.Graphics.FromImage(bmp))
                        {
                            var hdc = wg.GetHdc();
                            bool ok = Native.Win32Windows.PrintWindow(hwnd, hdc, Native.Win32Windows.PW_RENDERFULLCONTENT);
                            wg.ReleaseHdc(hdc);
                            if (ok) win = (bmp, rect); else bmp.Dispose();
                        }
                    }
                    windows[hwnd] = win;
                }
                if (win.Bmp == null) continue;

                // Balken-Bereich in Bildschirm-Koordinaten, auf das Fenster beschränkt
                var screenRect = Drawing.Rectangle.Intersect(new Drawing.Rectangle(bounds.X + r.X, bounds.Y + r.Y, r.Width, r.Height), win.Rect);
                if (screenRect.Width <= 0 || screenRect.Height <= 0) continue;
                var src = new Drawing.Rectangle(screenRect.X - win.Rect.X, screenRect.Y - win.Rect.Y, screenRect.Width, screenRect.Height);
                var dst = new Drawing.Rectangle(screenRect.X - bounds.X, screenRect.Y - bounds.Y, screenRect.Width, screenRect.Height);
                g.DrawImage(win.Bmp, dst, src, Drawing.GraphicsUnit.Pixel);
            }
        }
        catch (Exception ex) { Log.Write("Unter Balken lesen: " + ex.Message); }
        finally
        {
            foreach (var w in windows.Values) w.Bmp?.Dispose();
        }
    }

    private static List<(int Y, int Height)> RemoveCovered(List<(int Y, int Height)> refine, List<(int Y, int Height)> done) =>
        refine.Where(r => !done.Any(d => d.Y <= r.Y && d.Y + d.Height >= r.Y + r.Height)).ToList();

    /// <summary>Beim nächsten Lesen alles neu lesen (ein Monitor oder alle).</summary>
    public void ClearCache(string? monitorId = null)
    {
        foreach (var (id, s) in _state)
            if (monitorId == null || id == monitorId) s.ResetWanted = true;
    }

    /// <summary>
    /// Aussehen einer Stelle im zuletzt gelesenen Bild: mittlere Helligkeit in 12 × 3 Feldern.
    /// Damit erkennt der <see cref="RegionTracker"/>, ob unter einem Balken noch derselbe Inhalt steht.
    /// Nur aus der Schleife des jeweiligen Monitors aufrufen.
    /// </summary>
    public unsafe byte[]? Look(string monitorId, PixelRect rect)
    {
        const int Cols = 12, Rows = 3;
        if (!_state.TryGetValue(monitorId, out var st) || st.Shot is not { } shot) return null;
        var area = Drawing.Rectangle.Intersect(
            Drawing.Rectangle.Round(new Drawing.RectangleF((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height)),
            new Drawing.Rectangle(0, 0, shot.Width, shot.Height));
        if (area.Width < Cols || area.Height < Rows) return null;

        var look = new byte[Cols * Rows];
        var data = shot.LockBits(area, Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppArgb);
        try
        {
            byte* p = (byte*)data.Scan0;
            for (int cy = 0; cy < Rows; cy++)
            for (int cx = 0; cx < Cols; cx++)
            {
                int x0 = cx * area.Width / Cols, x1 = (cx + 1) * area.Width / Cols;
                int y0 = cy * area.Height / Rows, y1 = (cy + 1) * area.Height / Rows;
                int stepX = Math.Max(1, (x1 - x0) / 12), stepY = Math.Max(1, (y1 - y0) / 8);
                long sum = 0; int n = 0;
                for (int y = y0; y < y1; y += stepY)
                {
                    byte* row = p + y * data.Stride;
                    for (int x = x0; x < x1; x += stepX)
                    {
                        byte* px = row + x * 4;
                        sum += (px[0] + 2 * px[1] + px[2]) >> 2;
                        n++;
                    }
                }
                look[cy * Cols + cx] = (byte)(n > 0 ? sum / n : 0);
            }
        }
        finally { shot.UnlockBits(data); }
        return look;
    }

    /// <summary>Teilt die Bereiche in Stücke und liest sie gleichzeitig mit allen Erkennern.</summary>
    private async Task<List<OcrLine>> RecognizeAsync(Drawing.Bitmap shot, List<(int Y, int Height)> ranges, int width, double scale)
    {
        var chunks = new List<Drawing.Rectangle>();
        foreach (var (y, h) in ranges)
        {
            for (int cy = y; cy < y + h; cy += ChunkHeight)
            {
                int top = Math.Max(y, cy - (cy > y ? ChunkOverlap : 0));
                int bottom = Math.Min(y + h, cy + ChunkHeight);
                chunks.Add(new Drawing.Rectangle(0, top, width, bottom - top));
            }
        }

        // Bilder nacheinander vorbereiten (GDI+ ist nicht threadsicher), dann parallel erkennen
        var prepared = chunks.Select(c => Prepare(shot, c, scale)).ToList();
        var results = new List<OcrLine>[prepared.Count];
        try
        {
            await Task.WhenAll(Enumerable.Range(0, prepared.Count)
                .Select(async k => results[k] = await RecognizeOneAsync(prepared[k], chunks[k])));
        }
        finally
        {
            foreach (var p in prepared) p.Bitmap.Dispose();
        }
        return results.SelectMany(r => r).ToList();
    }

    private sealed record Prepared(SoftwareBitmap Bitmap, double Scale);

    private static Prepared Prepare(Drawing.Bitmap shot, Drawing.Rectangle strip, double scale)
    {
        double s = Math.Clamp(scale, 0.5, 3);
        uint max = OcrEngine.MaxImageDimension;
        int w = (int)(strip.Width * s), h = (int)(strip.Height * s);
        if (w > max) { s = (double)max / strip.Width; w = (int)max; h = (int)(strip.Height * s); }
        if (h > max) { s = (double)max / strip.Height; w = (int)(strip.Width * s); h = (int)max; }
        // Texterkennung verlangt eine Mindestgröße
        if (h < 40) { s = Math.Max(s, 40.0 / strip.Height); w = (int)(strip.Width * s); h = (int)(strip.Height * s); }

        if (Math.Abs(s - 1) < 0.01)
            return new Prepared(ToSoftwareBitmap(shot, strip), 1);

        using var img = new Drawing.Bitmap(w, h, Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(img))
        {
            g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(shot, new Drawing.Rectangle(0, 0, w, h), strip, Drawing.GraphicsUnit.Pixel);
        }
        return new Prepared(ToSoftwareBitmap(img, new Drawing.Rectangle(0, 0, w, h)), s);
    }

    private async Task<List<OcrLine>> RecognizeOneAsync(Prepared p, Drawing.Rectangle strip)
    {
        await _free.WaitAsync();
        OcrResult result;
        _engines.TryTake(out var engine);
        try { result = await engine!.RecognizeAsync(p.Bitmap); }
        finally { _engines.Add(engine!); _free.Release(); }
        double s = p.Scale;
        return result.Lines.Select(line => new OcrLine(line.Words.Select(wd => new OcrWord(wd.Text, new PixelRect(
            strip.X + wd.BoundingRect.X / s,
            strip.Y + wd.BoundingRect.Y / s,
            wd.BoundingRect.Width / s,
            wd.BoundingRect.Height / s))).ToList())).ToList();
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
