namespace StreamerMode.Core.Detection;

/// <summary>
/// Zählt nur neue Fundstellen: Was beim letzten Durchgang schon an derselben Stelle war, zählt nicht noch einmal.
/// Speichert keine Inhalte, nur Art und Position.
/// </summary>
public sealed class FindingCounter
{
    private readonly Dictionary<string, List<(PixelRect Rect, SensitiveCategory Category)>> _last = new();

    /// <returns>Die Arten der Fundstellen, die neu dazugekommen sind.</returns>
    public List<SensitiveCategory> NewOnes(string monitorId, IReadOnlyList<(PixelRect Rect, SensitiveCategory Category)> current)
    {
        _last.TryGetValue(monitorId, out var previous);
        previous ??= new();
        var fresh = current
            .Where(c => !previous.Any(p => p.Category == c.Category && p.Rect.CoverageOf(c.Rect) > 0.5 && c.Rect.CoverageOf(p.Rect) > 0.5))
            .Select(c => c.Category)
            .ToList();
        _last[monitorId] = current.ToList();
        return fresh;
    }

    public void Reset() => _last.Clear();
}
