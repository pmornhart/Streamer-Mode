namespace StreamerMode.Core.Activation;

public enum ActivationMode
{
    /// <summary>Streamer Mode ist aus, egal was läuft.</summary>
    Off,
    /// <summary>Streamer Mode ist dauerhaft an.</summary>
    On,
    /// <summary>Schaltet sich ein, sobald ein Auslöser zutrifft (Programm offen, OBS streamt …).</summary>
    Automatic,
}

/// <summary>Entscheidet anhand von Modus und Auslösern, ob der Streamer Mode gerade aktiv ist.</summary>
public sealed class ActivationController
{
    private readonly object _lock = new();
    private readonly Dictionary<string, string> _activeTriggers = new();
    private ActivationMode _mode;
    private bool _lastActive;

    public ActivationController(ActivationMode mode) => _mode = mode;

    /// <summary>Wird ausgelöst, wenn sich „aktiv“ ändert. Der zweite Wert ist der Grund.</summary>
    public event Action<bool, string>? ActiveChanged;

    public ActivationMode Mode
    {
        get { lock (_lock) return _mode; }
        set { lock (_lock) _mode = value; Evaluate(); }
    }

    public bool IsActive { get { lock (_lock) return _lastActive; } }

    /// <summary>Lesbarer Grund, warum der Modus gerade an ist (für Tray und Fenster).</summary>
    public string Reason
    {
        get
        {
            lock (_lock)
            {
                if (_mode == ActivationMode.On) return "manuell eingeschaltet";
                if (_mode == ActivationMode.Off) return "ausgeschaltet";
                return _activeTriggers.Count == 0
                    ? "wartet auf Auslöser"
                    : "ausgelöst durch " + string.Join(", ", _activeTriggers.Values.Distinct());
            }
        }
    }

    public IReadOnlyCollection<string> ActiveTriggers { get { lock (_lock) return _activeTriggers.Values.ToList(); } }

    /// <param name="key">Eindeutiger Schlüssel des Auslösers, z. B. "process:outlook".</param>
    /// <param name="label">Anzeigename, z. B. "Outlook".</param>
    public void SetTrigger(string key, string label, bool active)
    {
        lock (_lock)
        {
            if (active) _activeTriggers[key] = label;
            else _activeTriggers.Remove(key);
        }
        Evaluate();
    }

    /// <summary>Entfernt alle Auslöser, deren Schlüssel mit dem Präfix beginnt.</summary>
    public void ClearTriggers(string keyPrefix)
    {
        lock (_lock)
        {
            foreach (var k in _activeTriggers.Keys.Where(k => k.StartsWith(keyPrefix, StringComparison.Ordinal)).ToList())
                _activeTriggers.Remove(k);
        }
        Evaluate();
    }

    /// <summary>Tastenkürzel: Ist der Modus gerade aktiv, wird er ausgeschaltet, sonst eingeschaltet.</summary>
    public void Toggle()
    {
        lock (_lock) _mode = _lastActive ? ActivationMode.Off : ActivationMode.On;
        Evaluate();
    }

    private void Evaluate()
    {
        bool active;
        string reason;
        lock (_lock)
        {
            active = _mode == ActivationMode.On || (_mode == ActivationMode.Automatic && _activeTriggers.Count > 0);
            if (active == _lastActive) return;
            _lastActive = active;
        }
        reason = Reason;
        ActiveChanged?.Invoke(active, reason);
    }
}
