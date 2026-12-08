using StreamerMode.Core.Detection;
using System.IO;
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
    private WindowScanner? _windows;
    private ObsService? _obs;
    private MaskServer? _maskServer;
    private MeldService? _meld;
    private string _obsKey = "";
    private HotkeyManager? _hotkey;
    private TrayIcon? _tray;
    private MainWindow? _window;

    public StreamerSettings Settings => _settings;
    public ActivationController Controller => _controller;
    public RedactionEngine Engine => _engine;
    public string ObsStatus => _settings.ObsEnabled ? (_obs?.Status ?? "nicht verbunden") : "Verbindung ausgeschaltet";
    public bool ObsConnected => _obs?.IsConnected == true;
    public bool ObsCanMask => _obs?.CanMask == true;
    public MaskServer? MaskPage => _maskServer;
    public string MeldStatus => _settings.MeldEnabled ? (_meld?.Status ?? "nicht verbunden") : "Verbindung ausgeschaltet";
    public bool MeldConnected => _meld?.IsConnected == true;
    /// <summary>Kann gerade „nur im Stream“ geschwärzt werden (OBS-Masken oder Browser-Ebene verbunden)?</summary>
    public bool StreamCanMask => ObsCanMask || (_maskServer?.ClientCount ?? 0) > 0;
    public string HotkeyError { get; private set; } = "";
    public UpdateService.Release? AvailableUpdate { get; private set; }

    public event Action? StatusChanged;

    public static new App Current => (App)Application.Current;

    private const string ShowSignalName = @"Local\StreamerMode.Show";
    private EventWaitHandle? _showSignal;

    /// <summary>Wird die App ein zweites Mal gestartet, zeigt die laufende ihr Fenster.</summary>
    private void ListenForShowSignal()
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        var signal = _showSignal;
        var thread = new Thread(() =>
        {
            try { while (signal.WaitOne()) Dispatcher.BeginInvoke(ShowSettings); }
            catch { /* beim Beenden */ }
        }) { IsBackground = true, Name = "Fenster-Signal" };
        thread.Start();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\StreamerMode.SingleInstance", out bool first);
        if (!first)
        {
            // Läuft schon: das offene Streamer Mode bitten, sein Fenster zu zeigen
            try
            {
                if (EventWaitHandle.TryOpenExisting(ShowSignalName, out var show)) { show.Set(); show.Dispose(); }
                else MessageBox.Show("Streamer Mode läuft schon. Du findest das Symbol unten rechts in der Taskleiste.",
                    "Streamer Mode", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch { }
            Shutdown();
            return;
        }
        ListenForShowSignal();

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write("Unerwarteter Fehler: " + args.Exception);
            args.Handled = true;
        };

        bool firstRun = !File.Exists(Path.Combine(SettingsStore.Folder, "settings.json"));
        _settings = SettingsStore.Load();
        _settings.Migrate();

        _notifications = new NotificationSuppressor(_settings);
        _notifications.Restore(); // falls die App beim letzten Mal abgestürzt ist

        _controller = new ActivationController(_settings.Mode);
        _engine = new RedactionEngine(Dispatcher, _settings, () => _obs, () => _windows, () => _maskServer);
        _engine.StatusChanged += () => Dispatcher.BeginInvoke(RaiseStatus);
        _controller.ActiveChanged += (active, _) => Dispatcher.BeginInvoke(() => OnActiveChanged(active));

        _tray = new TrayIcon();
        _tray.ModeChosen += SetMode;
        _tray.OpenRequested += ShowSettings;
        _tray.UpdateRequested += async () => { ShowSettings(); await CheckForUpdateAsync(interactive: true); };
        _tray.ExitRequested += () => Shutdown();

        _hotkey = new HotkeyManager();
        _hotkey.Pressed += () =>
        {
            _controller.Toggle();
            _settings.Mode = _controller.Mode;
            SettingsStore.Save(_settings);
            RaiseStatus();
        };

        _windows = new WindowScanner(_controller, _settings);
        _windows.ForegroundChanged += () => _engine.Wake();

        ApplySettings(save: true);
        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => _notifications.Restore();

        // Update.cmd startet die App mit --update
        if (e.Args.Contains("--update"))
        {
            ShowSettings();
            var msg = await CheckForUpdateAsync(interactive: true);
            if (AvailableUpdate != null) await InstallUpdateAsync(null);
            else MessageBox.Show(msg, "Streamer Mode", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Shortcuts.EnsureStartMenu();
        if (firstRun) Shortcuts.CreateDesktop();

        // Fotos aller Seiten für README/Vorschau (GitHub Actions: screenshots.yml), mit Beispielzahlen
        int shotIdx = Array.IndexOf(e.Args, "--screenshots");
        if (shotIdx >= 0 && shotIdx + 1 < e.Args.Length)
        {
            var stats = _engine.Stats;
            stats.SetActive(true, "Outlook ist geöffnet");
            stats.AddFindings(new[] { SensitiveCategory.CustomTerm, SensitiveCategory.CustomTerm, SensitiveCategory.CustomTerm, SensitiveCategory.Email, SensitiveCategory.Email });
            stats.AddFindings(new[] { SensitiveCategory.Phone, SensitiveCategory.Phone, SensitiveCategory.StreetAddress, SensitiveCategory.Iban });
            foreach (var ms in new[] { 95.0, 120, 110, 140, 105 }) stats.AddScanTime(ms);
            stats.CurrentBars = 4;
            ShowSettings();
            try { await _window!.SaveScreenshotsAsync(e.Args[shotIdx + 1]); }
            catch (Exception ex) { Log.Write("Fotos: " + ex); }
            Shutdown();
            return;
        }

        // Nur zur Fehlersuche (Workflow „Fotos“ mit ausgedachten Daten): schreibt nach 8 s einmal auf, was die
        // Texterkennung auf dem Hauptmonitor liest und was davon erkannt wird. Passiert nur mit diesem Schalter.
        int dumpIdx = Array.IndexOf(e.Args, "--ocr-dump");
        if (dumpIdx >= 0 && dumpIdx + 1 < e.Args.Length)
        {
            var dumpFile = e.Args[dumpIdx + 1];
            _ = Task.Run(async () =>
            {
                await Task.Delay(8000);
                try
                {
                    var ocr = new ScreenOcr();
                    var screen = System.Windows.Forms.Screen.PrimaryScreen!;
                    var bars = _engine.OverlayBars(screen.DeviceName);
                    _ = await ocr.ReadAsync("dump", screen.Bounds, _settings.OcrScale, bars);
                    await Task.Delay(300);
                    var (lines, _, _) = await ocr.ReadAsync("dump", screen.Bounds, _settings.OcrScale, bars); // genauer zweiter Durchgang
                    var det = new SensitiveTextDetector(_settings.EnabledCategories, _settings.MyData);
                    var sb = new System.Text.StringBuilder();
                    foreach (var line in lines)
                    {
                        var (text, _) = RedactionMapper.Join(line);
                        var hits = det.Detect(text).Select(m => $"{m.Category}:'{text.Substring(m.Start, m.Length)}'");
                        sb.AppendLine($"{text}    => {string.Join(", ", hits)}");
                    }
                    File.WriteAllText(dumpFile, sb.ToString());
                }
                catch (Exception ex) { File.WriteAllText(dumpFile, ex.ToString()); }
            });
        }

        // Doppelklick öffnet immer das Fenster; nur der Windows-Autostart startet still im Hintergrund.
        bool minimized = e.Args.Contains("--minimized");
        if (!minimized) ShowSettings();
        RaiseStatus();
        Log.Write("Gestartet, Version " + UpdateService.Current);

        if (_settings.CheckForUpdates) _ = CheckForUpdateAsync(interactive: false);
    }

    /// <summary>Übernimmt geänderte Einstellungen sofort in alle Teile der App.</summary>
    public void ApplySettings(bool save = true)
    {
        if (save) SettingsStore.Save(_settings);

        _engine.ApplySettings(_settings);
        _windows?.ApplySettings(_settings);
        _processes ??= new ProcessWatcher(_controller, _settings);
        _processes.ApplySettings(_settings);

        // OBS nur neu verbinden, wenn sich an der Verbindung etwas geändert hat
        string key = $"{_settings.ObsEnabled}|{_settings.ObsHost}|{_settings.ObsPort}|{_settings.ObsPasswordProtected}";
        if (key != _obsKey)
        {
            _obsKey = key;
            var old = _obs;
            _obs = null;
            if (old != null)
            {
                try { old.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)); }
                catch (Exception ex) { Log.Write("OBS trennen: " + ex.Message); }
            }
            if (_settings.ObsEnabled)
            {
                _obs = new ObsService(_controller, _settings);
                _obs.StatusChanged += () => Dispatcher.BeginInvoke(RaiseStatus);
            }
        }
        else _ = _obs?.SetupAsync(force: true); // Verzögerung/Farbe in OBS angleichen

        // Masken-Seite für Meld Studio, Streamlabs & Co.
        if (!_settings.MaskPageEnabled || _maskServer?.Port != _settings.MaskPagePort)
        {
            _maskServer?.Dispose();
            _maskServer = null;
        }
        if (_settings.MaskPageEnabled && _maskServer == null)
        {
            _maskServer = new MaskServer(_settings.MaskPagePort);
            _maskServer.ClientsChanged += () => { Dispatcher.BeginInvoke(RaiseStatus); _engine.Wake(); };
        }

        // Meld Studio
        if (_settings.MeldEnabled && _meld == null)
        {
            _meld = new MeldService(_controller, _settings);
            _meld.StatusChanged += () => Dispatcher.BeginInvoke(RaiseStatus);
        }
        else if (!_settings.MeldEnabled && _meld != null)
        {
            var oldMeld = _meld;
            _meld = null;
            _ = oldMeld.DisposeAsync().AsTask();
        }
        _meld?.ApplySettings(_settings);

        HotkeyError = _hotkey?.Register(_settings.Hotkey) ?? "";

        try { Autostart.Set(_settings.StartWithWindows, _settings.StartMinimized); }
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
        if (active == _engine.IsRunning) { RaiseStatus(); return; }
        _engine.Stats.SetActive(active, _controller.Reason);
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

    /// <returns>Kurzer Text für die Anzeige.</returns>
    public async Task<string> CheckForUpdateAsync(bool interactive)
    {
        try
        {
            AvailableUpdate = await UpdateService.CheckAsync();
            RaiseStatus();
            return AvailableUpdate == null
                ? $"Du hast die neueste Version ({UpdateService.Current})."
                : $"Version {AvailableUpdate.Version} ist da – links unten auf „Update installieren“ klicken.";
        }
        catch (Exception ex)
        {
            if (!interactive) Log.Write("Update-Prüfung: " + ex.Message);
            return "Update-Prüfung fehlgeschlagen: " + ex.Message;
        }
    }

    public Task InstallUpdateAsync(IProgress<double>? progress) =>
        AvailableUpdate == null ? Task.CompletedTask : UpdateService.InstallAsync(AvailableUpdate, progress);

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _engine?.Dispose();
            _notifications?.Restore();
            _processes?.Dispose();
            _windows?.Dispose();
            _obs?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
            _meld?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1));
            _maskServer?.Dispose();
            _hotkey?.Dispose();
            _tray?.Dispose();
        }
        catch (Exception ex) { Log.Write("Beim Beenden: " + ex.Message); }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
