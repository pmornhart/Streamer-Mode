namespace StreamerMode.Core.Detection;

/// <summary>
/// Entscheidet, wann ein Balken wieder verschwindet.
///
/// Zwei Wege:
/// 1. Sofort: Sieht die Stelle unter dem Balken deutlich anders aus als beim Erkennen (Fenster zu,
///    gescrollt, Text gelöscht), ist der alte Text sicher weg – der Balken geht im selben Takt.
/// 2. Mit kurzer Haltezeit: Sieht die Stelle fast gleich aus, hat sich die Texterkennung vermutlich nur
///    einmal verlesen (blinkender Cursor o. Ä.). Dann bleibt der Balken noch kurz stehen, damit nichts flackert.
/// </summary>
public sealed class RegionTracker
{
    /// <summary>Ab diesem Anteil geänderter Felder gilt die Stelle als „anderer Inhalt“.</summary>
    public const double GoneShare = 0.35;

    private sealed class Entry
    {
        public PixelRect Rect;
        public DateTime LastSeen;
        public byte[]? Look;
    }

    private readonly List<Entry> _regions = new();

    public TimeSpan Hold { get; set; }

    public RegionTracker(TimeSpan hold) => Hold = hold;

    /// <param name="allowRemoval">
    /// false nach einem groben Lesedurchgang: dann läuft die Haltezeit nicht ab, bis genau nachgelesen wurde.
    /// </param>
    /// <param name="look">
    /// Liefert das Aussehen einer Stelle (Helligkeit in kleinen Feldern) oder null, wenn es nicht zu ermitteln ist.
    /// Nur übergeben, wenn sich das Bild seit dem letzten Aufruf geändert hat.
    /// </param>
    public IReadOnlyList<PixelRect> Update(IEnumerable<PixelRect> detected, DateTime now, bool allowRemoval = true,
        Func<PixelRect, byte[]?>? look = null)
    {
        var seen = new HashSet<Entry>();
        foreach (var rect in detected)
        {
            var e = _regions.Find(r => r.Rect.CoverageOf(rect) > 0.6 && rect.CoverageOf(r.Rect) > 0.6);
            if (e == null) { e = new Entry(); _regions.Add(e); }
            e.Rect = rect;
            e.LastSeen = now;
            e.Look = look?.Invoke(rect) ?? e.Look;
            seen.Add(e);
        }

        _regions.RemoveAll(e =>
        {
            if (seen.Contains(e)) return false;
            if (look != null && e.Look != null && look(e.Rect) is { } current && Changed(e.Look, current) >= GoneShare)
                return true; // anderer Inhalt: sofort weg
            if (!allowRemoval) e.LastSeen = now;
            return now - e.LastSeen > Hold;
        });
        return _regions.Select(r => r.Rect).ToList();
    }

    /// <summary>Anteil der Felder, deren Helligkeit sich merklich geändert hat (0..1).</summary>
    public static double Changed(byte[] before, byte[] after)
    {
        if (before.Length != after.Length || before.Length == 0) return 1;
        int n = 0;
        for (int i = 0; i < before.Length; i++)
            if (Math.Abs(before[i] - after[i]) > 8) n++;
        return (double)n / before.Length;
    }

    public void Clear() => _regions.Clear();
}
