namespace StreamerMode.Core.Detection;

/// <summary>
/// Hält Schwärzungen noch kurz fest, nachdem sie nicht mehr erkannt wurden.
/// So flackert nichts, wenn die Texterkennung in einem Durchgang einmal danebenliegt
/// oder ein Fenster gerade gescrollt wird.
/// </summary>
public sealed class RegionTracker
{
    private readonly List<(PixelRect Rect, DateTime LastSeen)> _regions = new();

    public TimeSpan Hold { get; set; }

    public RegionTracker(TimeSpan hold) => Hold = hold;

    /// <param name="allowRemoval">
    /// false nach einem groben Lesedurchgang: dann bleibt alles stehen, bis genau nachgelesen wurde –
    /// so verschwindet nie ein Balken, nur weil die schnelle Erkennung etwas übersehen hat.
    /// </param>
    public IReadOnlyList<PixelRect> Update(IEnumerable<PixelRect> detected, DateTime now, bool allowRemoval = true)
    {
        if (!allowRemoval)
            for (int i = 0; i < _regions.Count; i++) _regions[i] = (_regions[i].Rect, now);
        foreach (var rect in detected)
        {
            int idx = _regions.FindIndex(r => r.Rect.CoverageOf(rect) > 0.6 && rect.CoverageOf(r.Rect) > 0.6);
            if (idx >= 0) _regions[idx] = (rect, now);
            else _regions.Add((rect, now));
        }
        _regions.RemoveAll(r => now - r.LastSeen > Hold);
        return _regions.Select(r => r.Rect).ToList();
    }

    public void Clear() => _regions.Clear();
}
