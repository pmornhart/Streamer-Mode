using System.Globalization;
using System.Text;
using StreamerMode.Core.Detection;

namespace StreamerMode.Core.Stream;

/// <summary>
/// Browser-Quelle für Meld Studio, Streamlabs, XSplit &amp; Co.: eine durchsichtige Seite, die die Balken zeichnet.
/// Sie liegt als oberste Ebene im Stream – nur die Zuschauer sehen die Balken, dein Bildschirm bleibt normal.
/// Die Positionen kommen in Prozent des Monitors, damit die Ebene jede Größe haben kann.
/// </summary>
public static class MaskPage
{
    public const int DefaultPort = 47920;

    /// <summary>Daten für die Seite: Farbe und Rechtecke in Prozent (x, y, Breite, Höhe).</summary>
    public static string ToJson(IEnumerable<PixelRect> regions, int monitorWidth, int monitorHeight, string color)
    {
        var sb = new StringBuilder();
        sb.Append("{\"c\":\"").Append(SafeColor(color)).Append("\",\"r\":[");
        bool first = true;
        if (monitorWidth > 0 && monitorHeight > 0)
        {
            foreach (var r in regions)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('[')
                  .Append(Pct(r.X, monitorWidth)).Append(',')
                  .Append(Pct(r.Y, monitorHeight)).Append(',')
                  .Append(Pct(r.Width, monitorWidth)).Append(',')
                  .Append(Pct(r.Height, monitorHeight)).Append(']');
            }
        }
        return sb.Append("]}").ToString();
    }

    private static string Pct(double v, int total) =>
        Math.Round(v * 100.0 / total, 3).ToString(CultureInfo.InvariantCulture);

    private static string SafeColor(string c) =>
        System.Text.RegularExpressions.Regex.IsMatch(c ?? "", "^#[0-9A-Fa-f]{6}$") ? c! : "#000000";

    /// <summary>Seite mit den aktuellen Balken schon eingebaut – sie sind sofort beim Laden da.</summary>
    public static string HtmlWith(string json) =>
        Html.Replace("<body>", "<body>\n<script>window.__start = " + json + ";</script>");

    public const string Html = """
<!DOCTYPE html>
<html lang="de"><head><meta charset="utf-8"><title>Streamer Mode Masken</title>
<style>
html,body{margin:0;padding:0;width:100%;height:100%;overflow:hidden;background:transparent}
div{position:absolute;border-radius:3px}
</style></head>
<body>
<script>
// Streamer Mode: zeichnet die Balken. Nichts anklicken – diese Seite ist nur für die Browser-Ebene im Streaming-Programm.
let pool = [];
function draw(d) {
  while (pool.length < d.r.length) { const e = document.createElement('div'); document.body.appendChild(e); pool.push(e); }
  pool.forEach((e, i) => {
    const r = d.r[i];
    if (!r) { e.style.display = 'none'; return; }
    e.style.display = 'block';
    e.style.background = d.c;
    e.style.left = r[0] + '%'; e.style.top = r[1] + '%';
    e.style.width = r[2] + '%'; e.style.height = r[3] + '%';
  });
}
function connect() {
  const es = new EventSource('/events');
  es.onmessage = m => { try { draw(JSON.parse(m.data)); } catch (e) {} };
  es.onerror = () => { es.close(); draw({ c: '#000', r: [] }); setTimeout(connect, 1000); };
}
if (window.__start) draw(window.__start);
connect();
</script>
</body></html>
""";
}
