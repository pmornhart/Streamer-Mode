using StreamerMode.Core.Activation;
using StreamerMode.Core.Detection;

namespace StreamerMode.Core.Settings;

/// <summary>Wo geschwärzt wird.</summary>
public enum RedactionTarget
{
    /// <summary>Nur im OBS-Bild. Du siehst alles normal, die Zuschauer sehen Balken.</summary>
    Obs,
    /// <summary>Auf dem ganzen Bildschirm (für Discord, Zoom, Teams …). Du siehst die Balken auch.</summary>
    Screen,
    /// <summary>Beides.</summary>
    Both,
}

public enum TriggerKind { App, Website }

/// <summary>Ein Programm oder eine Website, die den Streamer Mode auslöst oder ganz abgedeckt wird.</summary>
public sealed class TriggerEntry
{
    public TriggerKind Kind { get; set; }

    /// <summary>App: Prozessname ohne .exe (z. B. „outlook“). Website: Adresse oder Wort (z. B. „paypal.com“).</summary>
    public string Match { get; set; } = "";

    public string DisplayName { get; set; } = "";

    /// <summary>Pfad zur .exe für das Icon (nur App).</summary>
    public string? IconPath { get; set; }

    /// <summary>Streamer Mode einschalten, sobald die App läuft / die Seite offen ist.</summary>
    public bool Activates { get; set; } = true;

    /// <summary>Das ganze Fenster abdecken statt nur sensible Stellen.</summary>
    public bool CoverWindow { get; set; }
}

public sealed class StreamerSettings
{
    public ActivationMode Mode { get; set; } = ActivationMode.Automatic;
    public RedactionTarget Target { get; set; } = RedactionTarget.Screen;

    public List<SensitiveCategory> EnabledCategories { get; set; } = Enum.GetValues<SensitiveCategory>().ToList();
    /// <summary>Alt (bis 1.3): wird beim Laden in <see cref="MyData"/> („Sonstiges“) übernommen.</summary>
    public List<string>? CustomTerms { get; set; }

    /// <summary>Deine eigenen Daten – werden sofort erkannt, auch schon beim Tippen.</summary>
    public PersonalData MyData { get; set; } = new();

    public List<TriggerEntry> Triggers { get; set; } = DefaultTriggers();

    /// <summary>Alt (bis 1.0): wird beim Laden in <see cref="Triggers"/> übernommen.</summary>
    public List<string>? TriggerProcesses { get; set; }

    // --- OBS ---
    public bool ObsEnabled { get; set; }
    public string ObsHost { get; set; } = "localhost";
    public int ObsPort { get; set; } = 4455;
    public string? ObsPasswordProtected { get; set; }
    public bool ObsActivateOnStream { get; set; } = true;
    public bool ObsActivateOnRecord { get; set; } = true;
    public bool ObsActivateWhenRunning { get; set; }

    /// <summary>
    /// Verzögert in OBS nur das Bildschirm-Bild um so viele ms (0 = aus). Dann sind die Balken schon da,
    /// bevor der Text im Stream erscheint – nichts blitzt durch.
    /// </summary>
    public int ObsSafetyDelayMs { get; set; }

    // --- Browser-Quelle (Meld Studio, Streamlabs, XSplit …) ---
    /// <summary>Masken-Seite unter http://localhost:Port/ anbieten.</summary>
    public bool MaskPageEnabled { get; set; } = true;
    public int MaskPagePort { get; set; } = Stream.MaskPage.DefaultPort;
    /// <summary>Welcher Monitor im Stream gezeigt wird (Gerätename), leer = Hauptmonitor.</summary>
    public string? StreamMonitor { get; set; }

    // --- Meld Studio ---
    public bool MeldEnabled { get; set; } = true;
    public bool MeldActivateOnStream { get; set; } = true;
    public bool MeldActivateOnRecord { get; set; } = true;

    // --- Andere Streaming-Programme (Meld Studio, Streamlabs …) ---
    /// <summary>IDs aus <see cref="Activation.StreamingApps"/>: läuft eines davon, geht der Modus an.</summary>
    public List<string> StreamingAppsWhenRunning { get; set; } = Activation.StreamingApps.DefaultIds();

    // --- Benachrichtigungen ---
    public bool SuppressNotifications { get; set; } = true;

    // --- Erkennung ---
    public int ScanIntervalMs { get; set; } = 50;
    public int HoldMs { get; set; } = 250;
    public int PaddingPx { get; set; } = 4;
    public double OcrScale { get; set; } = 1.5;
    public string BarColor { get; set; } = "#000000";
    public bool CoverScreenUntilFirstScan { get; set; } = true;

    // --- Allgemein ---
    public string Hotkey { get; set; } = "Ctrl+Alt+S";
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;

    public NotificationRestoreState? PendingNotificationRestore { get; set; }

    public static List<TriggerEntry> DefaultTriggers() => new()
    {
        new() { Kind = TriggerKind.App, Match = "outlook", DisplayName = "Outlook" },
        new() { Kind = TriggerKind.App, Match = "olk", DisplayName = "Outlook (neu)" },
        new() { Kind = TriggerKind.App, Match = "thunderbird", DisplayName = "Thunderbird" },
        new() { Kind = TriggerKind.Website, Match = "mail.google.com", DisplayName = "Gmail" },
        new() { Kind = TriggerKind.Website, Match = "paypal.com", DisplayName = "PayPal", CoverWindow = true },
    };

    /// <summary>Bringt alte Einstellungsdateien auf den neuen Stand.</summary>
    public void Migrate()
    {
        if (TriggerProcesses is { Count: > 0 } old)
        {
            foreach (var p in old)
            {
                var name = Activation.ProcessTriggerMatcher.Normalize(p);
                if (name.Length > 0 && !Triggers.Any(t => t.Kind == TriggerKind.App && t.Match == name))
                    Triggers.Add(new TriggerEntry { Kind = TriggerKind.App, Match = name, DisplayName = p });
            }
        }
        TriggerProcesses = null;
        if (CustomTerms is { Count: > 0 } terms)
            foreach (var t in terms.Where(t => !MyData.Other.Contains(t))) MyData.Other.Add(t);
        CustomTerms = null;
        if (HoldMs >= 400) HoldMs = 250; // Balken verschwinden schneller (bis 1.4: 2 s, 1.5: 0,4 s)
        if (ScanIntervalMs > 100) ScanIntervalMs = 50; // alte, langsamere Voreinstellungen (400, 150 ms)
    }
}

/// <summary>Was du selbst einträgst. Je Feld mehrere Werte möglich (einer pro Zeile).</summary>
public sealed class PersonalData
{
    public List<string> Names { get; set; } = new();
    public List<string> Usernames { get; set; } = new();
    public List<string> Phones { get; set; } = new();
    public List<string> Emails { get; set; } = new();
    public List<string> Addresses { get; set; } = new();
    public List<string> Places { get; set; } = new();
    public List<string> Other { get; set; } = new();

    public int Count => Names.Count + Usernames.Count + Phones.Count + Emails.Count + Addresses.Count + Places.Count + Other.Count;
}

public sealed class NotificationRestoreState
{
    public int? FocusAssistProfile { get; set; }
    public int? ToastEnabled { get; set; }
    public int? NocToastsEnabled { get; set; }
}
