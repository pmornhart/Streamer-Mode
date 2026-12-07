using StreamerMode.Core.Detection;

namespace StreamerMode.App.Services;

/// <summary>
/// Zahlen für das Dashboard: wie oft heute geschwärzt wurde, wie schnell, wie lange der Modus an war.
/// Es werden nur Arten und Uhrzeiten gemerkt, nie der erkannte Text. Nichts davon wird gespeichert.
/// </summary>
public sealed class DashboardStats
{
    public sealed record Event(DateTime Time, string Icon, string Text);

    private readonly object _lock = new();
    private readonly Dictionary<SensitiveCategory, int> _today = new();
    private readonly List<Event> _events = new();
    private readonly Queue<double> _scanMs = new();
    private DateTime _day = DateTime.Today;
    private TimeSpan _activeToday;
    private DateTime? _activeSince;

    /// <summary>Wie viele Balken gerade zu sehen sind.</summary>
    public int CurrentBars { get; set; }

    public void AddFindings(IReadOnlyCollection<SensitiveCategory> found)
    {
        if (found.Count == 0) return;
        lock (_lock)
        {
            RollDay();
            foreach (var c in found) _today[c] = _today.GetValueOrDefault(c) + 1;
            foreach (var g in found.GroupBy(c => c))
            {
                string name = g.Key.DisplayName();
                // Gleiche Art kurz hintereinander: Eintrag zusammenfassen statt die Liste zu fluten
                var last = _events.Count > 0 ? _events[^1] : null;
                if (last != null && last.Icon == "find" && last.Text.StartsWith(name) && DateTime.Now - last.Time < TimeSpan.FromSeconds(5))
                {
                    int n = 1;
                    int x = last.Text.LastIndexOf('×');
                    if (x > 0) int.TryParse(last.Text[(x + 1)..], out n);
                    _events[^1] = last with { Time = DateTime.Now, Text = $"{name} abgedeckt ×{n + g.Count()}" };
                }
                else Add(new Event(DateTime.Now, "find", g.Count() > 1 ? $"{name} abgedeckt ×{g.Count()}" : $"{name} abgedeckt"));
            }
        }
    }

    public void AddScanTime(double ms)
    {
        lock (_lock)
        {
            _scanMs.Enqueue(ms);
            while (_scanMs.Count > 20) _scanMs.Dequeue();
        }
    }

    public void SetActive(bool active, string reason)
    {
        lock (_lock)
        {
            RollDay();
            if (active && _activeSince == null) _activeSince = DateTime.Now;
            if (!active && _activeSince is { } since) { _activeToday += DateTime.Now - since; _activeSince = null; }
            Add(new Event(DateTime.Now, active ? "on" : "off",
                active ? "Eingeschaltet – " + reason : "Ausgeschaltet"));
        }
    }

    public (int Total, List<(SensitiveCategory Category, int Count)> ByCategory, double? AvgScanMs, TimeSpan ActiveToday, List<Event> Events) Snapshot()
    {
        lock (_lock)
        {
            RollDay();
            var active = _activeToday + (_activeSince is { } s ? DateTime.Now - s : TimeSpan.Zero);
            return (_today.Values.Sum(),
                _today.OrderByDescending(k => k.Value).Select(k => (k.Key, k.Value)).ToList(),
                _scanMs.Count > 0 ? _scanMs.Average() : null,
                active,
                Enumerable.Reverse(_events).Take(12).ToList());
        }
    }

    private void Add(Event e)
    {
        _events.Add(e);
        if (_events.Count > 50) _events.RemoveAt(0);
    }

    private void RollDay()
    {
        if (DateTime.Today == _day) return;
        _day = DateTime.Today;
        _today.Clear();
        _activeToday = TimeSpan.Zero;
        if (_activeSince != null) _activeSince = DateTime.Today;
    }
}
