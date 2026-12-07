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

    public IReadOnlyList<PixelRect> Update(IEnumerable<PixelRect> detected, DateTime now)
    {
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
