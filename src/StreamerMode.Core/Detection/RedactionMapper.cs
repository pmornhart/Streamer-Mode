using System.Text;

namespace StreamerMode.Core.Detection;

/// <summary>
/// Übersetzt Fundstellen im Text einer OCR-Zeile zurück in Bildschirm-Rechtecke.
/// </summary>
public sealed class RedactionMapper
{
    private readonly SensitiveTextDetector _detector;

    public RedactionMapper(SensitiveTextDetector detector) => _detector = detector;

    public List<PixelRect> FindRegions(IEnumerable<OcrLine> lines) =>
        MergeOverlapping(FindMatches(lines).Select(m => m.Rect).ToList());

    /// <summary>Jede Fundstelle einzeln mit ihrer Art (für die Statistik im Dashboard).</summary>
    public List<(PixelRect Rect, SensitiveCategory Category)> FindMatches(IEnumerable<OcrLine> lines)
    {
        var result = new List<(PixelRect, SensitiveCategory)>();
        foreach (var line in lines)
        {
            if (line.Words.Count == 0) continue;
            var (text, spans) = Join(line);
            foreach (var match in _detector.Detect(text))
            {
                PixelRect? rect = null;
                for (int i = 0; i < line.Words.Count; i++)
                {
                    var (ws, we) = spans[i];
                    int s = Math.Max(ws, match.Start), e = Math.Min(we, match.End);
                    if (s >= e) continue;
                    var part = SubRect(line.Words[i].Bounds, we - ws, s - ws, e - ws);
                    rect = rect is null ? part : PixelRect.Union(rect.Value, part);
                }
                if (rect is not null) result.Add((rect.Value, match.Category));
            }
        }
        return result;
    }

    /// <summary>Verbindet die Wörter einer Zeile mit Leerzeichen und merkt sich, wo jedes Wort steht.</summary>
    public static (string Text, (int Start, int End)[] Spans) Join(OcrLine line)
    {
        var sb = new StringBuilder();
        var spans = new (int, int)[line.Words.Count];
        for (int i = 0; i < line.Words.Count; i++)
        {
            if (i > 0) sb.Append(' ');
            int start = sb.Length;
            sb.Append(line.Words[i].Text);
            spans[i] = (start, sb.Length);
        }
        return (sb.ToString(), spans);
    }

    /// <summary>
    /// Trifft ein Treffer nur einen Teil eines Wortes (z. B. „Passwort:geheim“),
    /// wird der Teil anteilig nach Zeichen geschätzt.
    /// </summary>
    private static PixelRect SubRect(PixelRect word, int len, int from, int to)
    {
        if (len <= 0 || (from == 0 && to == len)) return word;
        double per = word.Width / len;
        double x = word.X + per * from;
        // Ein halbes Zeichen Zugabe, weil Schriften nicht gleich breit sind.
        double pad = per * 0.5;
        double left = Math.Max(word.X, x - pad);
        double right = Math.Min(word.Right, word.X + per * to + pad);
        return new PixelRect(left, word.Y, right - left, word.Height);
    }

    public static List<PixelRect> MergeOverlapping(List<PixelRect> rects, double gap = 2)
    {
        var list = new List<PixelRect>(rects);
        bool merged;
        do
        {
            merged = false;
            for (int i = 0; i < list.Count && !merged; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    if (!list[i].Inflate(gap).IntersectsWith(list[j])) continue;
                    list[i] = PixelRect.Union(list[i], list[j]);
                    list.RemoveAt(j);
                    merged = true;
                    break;
                }
        } while (merged);
        return list;
    }
}
