using StreamerMode.Core.Activation;
using StreamerMode.Core.Detection;

namespace StreamerMode.Core.Settings;

public sealed class StreamerSettings
{
    /// <summary>Aus / An / Automatisch beim Start der App.</summary>
    public ActivationMode Mode { get; set; } = ActivationMode.Automatic;

    public List<SensitiveCategory> EnabledCategories { get; set; } = Enum.GetValues<SensitiveCategory>().ToList();

    /// <summary>Eigene Begriffe, die immer geschwärzt werden (eigener Name, Adresse, Benutzername …).</summary>
    public List<string> CustomTerms { get; set; } = new();

    // --- Auslöser: Programme ---
    public bool ProcessTriggersEnabled { get; set; } = true;

    public List<string> TriggerProcesses { get; set; } = new()
    {
        "outlook",      // Outlook klassisch
        "olk",          // neues Outlook
        "HxOutlook",    // Windows Mail (alt)
        "thunderbird",
        "mailspring",
        "1Password",
        "KeePass",
        "KeePassXC",
        "Bitwarden",
    };

    // --- Auslöser: OBS ---
    public bool ObsEnabled { get; set; }
    public string ObsHost { get; set; } = "localhost";
    public int ObsPort { get; set; } = 4455;

    /// <summary>Mit DPAPI verschlüsselt (nur dieser Windows-Benutzer kann es lesen).</summary>
    public string? ObsPasswordProtected { get; set; }

    public bool ObsActivateOnStream { get; set; } = true;
    public bool ObsActivateOnRecord { get; set; } = true;

    /// <summary>Wenn OBS selbst läuft (auch ohne Stream), aktivieren.</summary>
    public bool ObsActivateWhenRunning { get; set; }

    // --- Benachrichtigungen ---
    public bool SuppressNotifications { get; set; } = true;

    // --- Erkennung ---
    public int ScanIntervalMs { get; set; } = 600;

    /// <summary>Wie lange eine Schwärzung nach dem letzten Treffer stehen bleibt.</summary>
    public int HoldMs { get; set; } = 2500;

    /// <summary>Rand um jede Schwärzung in Pixeln.</summary>
    public int PaddingPx { get; set; } = 4;

    /// <summary>Vergrößerung vor der Texterkennung. Höher = erkennt kleine Schrift besser, braucht mehr CPU.</summary>
    public double OcrScale { get; set; } = 1.5;

    /// <summary>Farbe der Balken als #RRGGBB.</summary>
    public string BarColor { get; set; } = "#000000";

    /// <summary>Beim Einschalten kurz alles abdecken, bis der erste Scan fertig ist.</summary>
    public bool CoverScreenUntilFirstScan { get; set; } = true;

    // --- Allgemein ---
    public string Hotkey { get; set; } = "Ctrl+Alt+S";
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; } = true;

    /// <summary>Interner Zustand: Benachrichtigungen wurden abgeschaltet und müssen noch zurückgestellt werden.</summary>
    public NotificationRestoreState? PendingNotificationRestore { get; set; }
}

public sealed class NotificationRestoreState
{
    public int? FocusAssistProfile { get; set; }
    public int? ToastEnabled { get; set; }
    public int? NocToastsEnabled { get; set; }
}
