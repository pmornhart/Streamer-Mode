using System.Windows;
using StreamerMode.App.Services;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Settings;

namespace StreamerMode.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private StreamerSettings _settings = new();
    private ActivationController _controller = null!;
    private RedactionEngine _engine = null!;
    private NotificationSuppressor _notifications = null!;
    private ProcessWatcher? _processes;
    private ObsTrigger? _obs;
    private HotkeyManager? _hotkey;
    private TrayIcon? _tray;
    private MainWindow? _window;

    public StreamerSettings Settings => _settings;
    public ActivationController Controller => _controller;
    public RedactionEngine Engine => _engine;
    public string ObsStatus => _settings.ObsEnabled ? (_obs?.Status ?? "nicht verbunden") : "aus";
    public string HotkeyError { get; private set; } = "";

    /// <summary>Wird ausgelöst, wenn sich irgendein angezeigter Zustand ändert.</summary>
    public event Action? StatusChanged;

    public static new App Current => (App)Application.Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\StreamerMode.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("Streamer Mode läuft schon. Du findest es unten rechts im Infobereich der Taskleiste.",
                "Streamer Mode", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write("Unerwarteter Fehler: " + args.Exception);
            args.Handled = true;
        };

        bool firstRun = !System.IO.File.Exists(System.IO.Path.Combine(SettingsStore.Folder, "settings.json"));
        _settings = SettingsStore.Load();

        // Falls die App beim letzten Mal abgestürzt ist, während Benachrichtigungen aus waren: zurückstellen.
        _notifications = new NotificationSuppressor(_settings);
        _notifications.Restore();

        _controller = new ActivationController(_settings.Mode);
        _engine = new RedactionEngine(Dispatcher, _settings);
        _engine.StatusChanged += RaiseStatus;
        _controller.ActiveChanged += (active, _) => Dispatcher.BeginInvoke(() => OnActiveChanged(active));

        _tray = new TrayIcon();
        _tray.ModeChosen += SetMode;
        _tray.OpenRequested += ShowSettings;
        _tray.ExitRequested += () => Shutdown();

        _hotkey = new HotkeyManager();
        _hotkey.Pressed += () =>
        {
            _controller.Toggle();
            _settings.Mode = _controller.Mode;
            SettingsStore.Save(_settings);
            RaiseStatus();
        };

        ApplySettings(save: firstRun);

        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => _notifications.Restore();

        bool minimized = e.Args.Contains("--minimized") || (_settings.StartMinimized && !firstRun);
        if (!minimized) ShowSettings();
        RaiseStatus();
        Log.Write("Gestartet");
    }

    /// <summary>Übernimmt geänderte Einstellungen in alle Teile der App.</summary>
    public void ApplySettings(bool save = true)
    {
        if (save) SettingsStore.Save(_settings);

        _engine.ApplySettings(_settings);

        _processes ??= new ProcessWatcher(_controller, _settings);
        _processes.ApplySettings(_settings);

        // OBS-Verbindung neu aufbauen (Adresse oder Passwort könnten sich geändert haben)
        var oldObs = _obs;
        _obs = null;
        // Alte Verbindung erst ganz schließen, sonst löscht sie beim Aufräumen die Auslöser der neuen.
        if (oldObs != null)
        {
            try { oldObs.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)); }
            catch (Exception ex) { Log.Write("OBS trennen: " + ex.Message); }
        }
        if (_settings.ObsEnabled)
        {
            _obs = new ObsTrigger(_controller, _settings);
            _obs.StatusChanged += () => Dispatcher.BeginInvoke(RaiseStatus);
        }

        HotkeyError = _hotkey?.Register(_settings.Hotkey) ?? "";

        try { Autostart.Set(_settings.StartWithWindows); }
        catch (Exception ex) { Log.Write("Autostart: " + ex.Message); }

        if (_controller.IsActive)
        {
            if (_settings.SuppressNotifications) _notifications.Suppress();
            else _notifications.Restore();
        }

        _controller.Mode = _settings.Mode;
        RaiseStatus();
    }

    public void SetMode(ActivationMode mode)
    {
        _settings.Mode = mode;
        _controller.Mode = mode;
        SettingsStore.Save(_settings);
        RaiseStatus();
    }

    private void OnActiveChanged(bool active)
    {
        if (active)
        {
            _engine.Start();
            if (_settings.SuppressNotifications) _notifications.Suppress();
        }
        else
        {
            _engine.Stop();
            _notifications.Restore();
        }
        RaiseStatus();
    }

    private void RaiseStatus()
    {
        _tray?.Update(_controller.Mode, _controller.IsActive, _controller.Reason);
        StatusChanged?.Invoke();
    }

    public void ShowSettings()
    {
        _window ??= new MainWindow();
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _engine?.Dispose();
            _notifications?.Restore();
            _processes?.Dispose();
            _obs?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
            _hotkey?.Dispose();
            _tray?.Dispose();
        }
        catch (Exception ex) { Log.Write("Beim Beenden: " + ex.Message); }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
