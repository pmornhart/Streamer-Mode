namespace StreamerMode.Core.Detection;

/// <summary>
/// Teilt den Bildschirm in waagrechte Streifen und merkt sich je Streifen einen Fingerabdruck.
/// So wird nur dort neu gelesen, wo sich wirklich etwas geändert hat. Das macht den Takt schnell
/// und spart CPU.
/// </summary>
public sealed class ChangeBands
{
    private long[] _last = Array.Empty<long>();

    public int BandHeight { get; }

    public ChangeBands(int bandHeight = 48) => BandHeight = bandHeight;

    /// <param name="bandHashes">Ein Fingerabdruck je Streifen, von oben nach unten.</param>
    /// <param name="imageHeight">Höhe des Bildes in Pixeln.</param>
    /// <returns>Bereiche (Y, Höhe), die neu gelesen werden müssen, schon mit Rand und zusammengefasst.</returns>
    public List<(int Y, int Height)> Update(long[] bandHashes, int imageHeight)
    {
        bool full = _last.Length != bandHashes.Length;
        var changed = new bool[bandHashes.Length];
        for (int i = 0; i < bandHashes.Length; i++)
            changed[i] = full || _last[i] != bandHashes[i];
        _last = (long[])bandHashes.Clone();

        // Einen Streifen Rand oben und unten, damit Textzeilen auf der Grenze ganz gelesen werden.
        var grow = new bool[changed.Length];
        for (int i = 0; i < changed.Length; i++)
            if (changed[i])
                for (int j = Math.Max(0, i - 1); j <= Math.Min(changed.Length - 1, i + 1); j++) grow[j] = true;

        var result = new List<(int, int)>();
        int start = -1;
        for (int i = 0; i <= grow.Length; i++)
        {
            bool on = i < grow.Length && grow[i];
            if (on && start < 0) start = i;
            if (!on && start >= 0)
            {
                int y = start * BandHeight;
                int h = Math.Min(imageHeight, i * BandHeight) - y;
                result.Add((y, h));
                start = -1;
            }
        }

        // Ist mehr als die Hälfte geändert, lieber alles am Stück lesen (weniger Aufrufe, Zeilen bleiben ganz).
        int total = result.Sum(r => r.Item2);
        if (total > imageHeight * 0.55) return new List<(int, int)> { (0, imageHeight) };
        return result;
    }

    public void Reset() => _last = Array.Empty<long>();

    /// <summary>
    /// Ersetzt im Zwischenspeicher alle Zeilen, deren Mitte in einem neu gelesenen Bereich liegt.
    /// </summary>
    public static List<OcrLine> Merge(List<OcrLine> cached, List<(int Y, int Height)> rescanned, List<OcrLine> fresh)
    {
        bool Inside(OcrLine l)
        {
            if (l.Words.Count == 0) return false;
            double top = l.Words.Min(w => w.Bounds.Y), bottom = l.Words.Max(w => w.Bounds.Bottom);
            double mid = (top + bottom) / 2;
            return rescanned.Any(r => mid >= r.Y && mid < r.Y + r.Height);
        }
        var kept = cached.Where(l => !Inside(l));
        return kept.Concat(fresh).ToList();
    }
}
