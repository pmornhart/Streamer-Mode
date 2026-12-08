using System.Collections.Concurrent;
using System.Windows.Threading;
using Microsoft.Win32;
using StreamerMode.App.Overlay;
using StreamerMode.Core.Detection;
using StreamerMode.Core.Settings;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace StreamerMode.App.Services;

/// <summary>
/// Herzstück: liest laufend alle Monitore, findet sensible Daten und schwärzt sie
/// – je nach Einstellung nur in OBS, auf dem ganzen Bildschirm oder beides.
/// </summary>
public sealed class RedactionEngine : IDisposable
{
    private static readonly TimeSpan FullRefresh = TimeSpan.FromSeconds(10);

    private readonly Dispatcher _ui;
    private readonly Func<ObsService?> _obs;
    private readonly Func<WindowScanner?> _windows;
    private readonly Func<MaskServer?> _maskPage;
    /// <summary>Wo unser Overlay gerade Balken zeigt (je Monitor) – dort liest die Texterkennung unter den Balken.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<PixelRect>> _overlayBars = new();

    /// <summary>Aktuelle Overlay-Balken eines Monitors (für die Fehlersuche).</summary>
    public IReadOnlyList<PixelRect>? OverlayBars(string monitorId) => _overlayBars.GetValueOrDefault(monitorId);
    private readonly Dictionary<string, OverlayWindow> _overlays = new();
    private readonly object _publishLock = new();
    /// <summary>Letzter Stand je Monitor: Lage und Balken.</summary>
    private readonly ConcurrentDictionary<string, (Drawing.Rectangle Bounds, IReadOnlyList<PixelRect> Regions)> _latest = new();
    private volatile TaskCompletionSource _wakeSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ScreenOcr? _ocr;
    private StreamerSettings _settings;
    private RedactionMapper _mapper;
    private CancellationTokenSource? _cts;
    private DispatcherTimer? _topmostTimer;
    private ConcurrentDictionary<string, RegionTracker> _trackers = new();

    public RedactionEngine(Dispatcher ui, StreamerSettings settings, Func<ObsService?> obs, Func<WindowScanner?> windows, Func<MaskServer?> maskPage)
    {
        _maskPage = maskPage;
        _ui = ui;
        _settings = settings;
        _obs = obs;
        _windows = windows;
        _mapper = BuildMapper(settings);
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
    }

    public bool IsRunning => _cts != null;
    public string? LastError { get; private set; }

    /// <summary>Wo gerade wirklich geschwärzt wird (für die Anzeige).</summary>
    public string Output { get; private set; } = "";

    public event Action? StatusChanged;

    /// <summary>Zahlen fürs Dashboard.</summary>
    public DashboardStats Stats { get; } = new();

    public void ApplySettings(StreamerSettings settings)
    {
        _settings = settings;
        _mapper = BuildMapper(settings);
        foreach (var t in _trackers.Values) t.Hold = TimeSpan.FromMilliseconds(settings.HoldMs);
        _ocr?.ClearCache();
        _ui.Invoke(() => { foreach (var o in _overlays.Values) o.SetBarColor(ParseColor(settings.BarColor)); });
        Wake();
    }

    private static RedactionMapper BuildMapper(StreamerSettings s) =>
        new(new SensitiveTextDetector(s.EnabledCategories, s.MyData));

    /// <summary>Sofort neu lesen (z. B. nach einem Fensterwechsel), statt auf den nächsten Takt zu warten.</summary>
    public void Wake()
    {
        Interlocked.Exchange(ref _wakeSignal, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    public void Start()
    {
        if (_cts != null) return;
        try { _ocr ??= new ScreenOcr(); LastError = null; }
        catch (Exception ex) { LastError = ex.Message; Log.Write("Texterkennung fehlt: " + ex.Message); }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _trackers = new();
        var trackers = _trackers;
        _latest.Clear();
        _ocr?.ClearCache();

        if (_ocr == null)
        {
            // Ohne Texterkennung lieber alles abdecken als etwas zu zeigen.
            _ui.Invoke(() => { SyncOverlays(true); foreach (var o in _overlays.Values) o.SetCoverAll(true); });
        }
        else
        {
            if (_settings.CoverScreenUntilFirstScan && _settings.Target != RedactionTarget.Obs)
                _ui.Invoke(() => { SyncOverlays(true); foreach (var o in _overlays.Values) o.SetCoverAll(true); });
            _ = Task.Run(() => SuperviseAsync(trackers, token));
        }
        _ui.Invoke(() =>
        {
            _topmostTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
                (_, _) => { foreach (var o in _overlays.Values) o.BringToTop(); }, _ui);
        });
        StatusChanged?.Invoke();
        Log.Write("Schwärzung gestartet");
    }

    public void Stop()
    {
        if (_cts == null) return;
        _cts.Cancel(); // nicht warten: der Scan bricht von selbst ab
        _cts = null;
        _ui.Invoke(() =>
        {
            _topmostTimer?.Stop();
            _topmostTimer = null;
            SyncOverlays(false);
        });
        _obs()?.ClearMasks();
        _maskPage()?.Update(EmptyPageJson());
        _overlayBars.Clear();
        _latest.Clear();
        Stats.CurrentBars = 0;
        Output = "";
        StatusChanged?.Invoke();
        Log.Write("Schwärzung beendet");
    }

    /// <summary>Startet für jeden Monitor eine eigene Schleife (auch für später angeschlossene).</summary>
    private async Task SuperviseAsync(ConcurrentDictionary<string, RegionTracker> trackers, CancellationToken ct)
    {
        var running = new Dictionary<string, Task>();
        while (!ct.IsCancellationRequested)
        {
            foreach (var screen in WinForms.Screen.AllScreens)
            {
                string id = screen.DeviceName;
                if (!running.TryGetValue(id, out var task) || task.IsCompleted)
                    running[id] = Task.Run(() => MonitorLoopAsync(id, trackers, ct));
            }
            try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>
    /// Liest einen Monitor in Dauerschleife. Jeder Monitor läuft für sich: Ein Spiel oder Video auf dem einen
    /// bremst die Erkennung auf dem anderen nicht. Solange sich etwas tut, wird ohne Pause weitergelesen.
    /// </summary>
    private async Task MonitorLoopAsync(string id, ConcurrentDictionary<string, RegionTracker> trackers, CancellationToken ct)
    {
        bool first = true;
        var lastFull = DateTime.UtcNow;
        var lastChange = DateTime.MinValue;
        var lastPublish = DateTime.MinValue;
        List<PixelRect>? found = null;
        List<PixelRect>? published = null;
        var counter = new FindingCounter();
        var ocr = _ocr!;

        while (!ct.IsCancellationRequested)
        {
            var wake = _wakeSignal.Task;
            bool changed = false;
            try
            {
                var screen = WinForms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == id);
                if (screen == null)
                {
                    // Monitor abgezogen
                    _latest.TryRemove(id, out _);
                    _overlayBars.TryRemove(id, out _);
                    Publish(null, ct);
                    return;
                }
                if (DateTime.UtcNow - lastFull > FullRefresh) { ocr.ClearCache(id); lastFull = DateTime.UtcNow; }

                var watch = System.Diagnostics.Stopwatch.StartNew();
                bool exact;
                List<OcrLine> lines;
                (lines, changed, exact) = await ocr.ReadAsync(id, screen.Bounds, _settings.OcrScale,
                    _overlayBars.TryGetValue(id, out var bars) ? bars : null);
                if (changed || found == null)
                {
                    var matches = _mapper.FindMatches(lines);
                    found = RedactionMapper.MergeOverlapping(matches.Select(m => m.Rect).ToList())
                        .Select(r => r.Inflate(_settings.PaddingPx)).ToList();
                    Stats.AddFindings(counter.NewOnes(id, matches));
                }
                if (changed) Stats.AddScanTime(watch.Elapsed.TotalMilliseconds);

                var tracker = trackers.GetOrAdd(id, _ => new RegionTracker(TimeSpan.FromMilliseconds(_settings.HoldMs)));
                var regions = tracker.Update(found, DateTime.UtcNow, allowRemoval: exact,
                    look: changed ? r => LookUnder(ocr, id, r) : null).ToList();

                // Fenster, die komplett abgedeckt werden sollen (z. B. Banking-Website)
                foreach (var c in _windows()?.Covers ?? Array.Empty<CoverWindow>())
                {
                    var inter = Drawing.Rectangle.Intersect(c.Bounds, screen.Bounds);
                    if (inter.Width > 0 && inter.Height > 0)
                        regions.Add(new PixelRect(inter.X - screen.Bounds.X, inter.Y - screen.Bounds.Y, inter.Width, inter.Height));
                }

                if (ct.IsCancellationRequested) break;
                // Nur weitergeben, wenn sich etwas geändert hat (und ab und zu, falls z. B. OBS neu verbunden ist)
                var now = DateTime.UtcNow;
                if (first || published == null || !regions.SequenceEqual(published) || (now - lastPublish).TotalMilliseconds > 250)
                {
                    _latest[id] = (screen.Bounds, regions);
                    Publish(first ? id : null, ct);
                    published = regions;
                    lastPublish = now;
                    first = false;
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log.Write("Fehler beim Scannen: " + ex.GetType().Name + ": " + ex.Message); }

            // Tut sich gerade etwas: sofort weiterlesen. Kurz danach: sehr kurzer Takt. Sonst der normale Takt.
            if (changed) lastChange = DateTime.UtcNow;
            int wait = changed ? 4
                : (DateTime.UtcNow - lastChange).TotalSeconds < 2 ? 16
                : Math.Max(30, _settings.ScanIntervalMs);
            await Task.WhenAny(wake, Task.Delay(wait, ct));
        }
    }

    /// <summary>Aussehen der Stelle unter einem Balken – null, wenn dort nur unser eigener Balken zu sehen ist.</summary>
    private byte[]? LookUnder(ScreenOcr ocr, string id, PixelRect rect)
    {
        var look = ocr.Look(id, rect);
        if (look == null) return null;
        // Manche Windows-Versionen fotografieren unser Overlay mit. Zeigt die Stelle nur die Balkenfarbe,
        // sagt das nichts über den Inhalt darunter – dann entscheidet die Haltezeit.
        var c = ParseColor(_settings.BarColor);
        int bar = (c.B + 2 * c.G + c.R) >> 2;
        return look.All(v => Math.Abs(v - bar) <= 3) ? null : look;
    }

    private string EmptyPageJson() => Core.Stream.MaskPage.ToJson(Array.Empty<PixelRect>(), 1, 1, _settings.BarColor);

    /// <summary>Balken des Monitors, der im Stream zu sehen ist, für die Browser-Ebene.</summary>
    private string PageJson(Dictionary<string, IReadOnlyList<PixelRect>> perId)
    {
        var screens = WinForms.Screen.AllScreens;
        var screen = screens.FirstOrDefault(s => s.DeviceName == _settings.StreamMonitor)
                     ?? WinForms.Screen.PrimaryScreen ?? screens[0];
        var regions = perId.TryGetValue(screen.DeviceName, out var r) ? r : Array.Empty<PixelRect>();
        return Core.Stream.MaskPage.ToJson(regions, screen.Bounds.Width, screen.Bounds.Height, _settings.BarColor);
    }

    /// <summary>Gibt die Stellen aller Monitore an OBS, die Browser-Ebene und/oder die Overlays weiter.</summary>
    /// <param name="uncover">Monitor, dessen erster Scan fertig ist (die Voll-Abdeckung dort endet).</param>
    private void Publish(string? uncover, CancellationToken ct)
    {
        lock (_publishLock)
        {
            if (ct.IsCancellationRequested) return;
            var perMonitor = new Dictionary<Drawing.Rectangle, IReadOnlyList<PixelRect>>();
            var perId = new Dictionary<string, IReadOnlyList<PixelRect>>();
            foreach (var (id, entry) in _latest) { perMonitor[entry.Bounds] = entry.Regions; perId[id] = entry.Regions; }
            Stats.CurrentBars = perId.Values.Sum(r => r.Count);

            var target = _settings.Target;
            var obs = _obs();
            var page = _maskPage();
            bool useObs = target != RedactionTarget.Screen && obs?.CanMask == true;
            // Browser-Ebene in Meld Studio, Streamlabs & Co.: zählt, sobald mindestens eine verbunden ist
            bool usePage = target != RedactionTarget.Screen && page?.ClientCount > 0;
            bool inStream = useObs || usePage;
            // Sicherheitsnetz: Ist „nur im Stream“ gewählt, aber nichts bereit, wird auf dem Bildschirm geschwärzt.
            bool useOverlay = target != RedactionTarget.Obs || !inStream;

            if (useObs) obs!.UpdateMasks(perMonitor);
            else obs?.ClearMasks();
            page?.Update(target != RedactionTarget.Screen ? PageJson(perId) : EmptyPageJson());
            foreach (var (id, r) in perId) _overlayBars[id] = useOverlay ? r : Array.Empty<PixelRect>();

            string where = useObs && usePage ? "im Stream (OBS und Browser-Ebene)" : useObs ? "im OBS-Bild" : "im Stream (Browser-Ebene)";
            string output = inStream && useOverlay ? where + " und auf dem Bildschirm"
                : inStream ? "nur " + where
                : target == RedactionTarget.Obs ? "auf dem Bildschirm (Stream-Programm nicht bereit)"
                : "auf dem Bildschirm";
            bool outputChanged = output != Output;
            Output = output;

            // Vorrang vor allem anderen in der Oberfläche: Balken sollen im selben Bild erscheinen und gehen
            _ui.BeginInvoke(DispatcherPriority.Send, () =>
            {
                if (ct.IsCancellationRequested) return;
                SyncOverlays(useOverlay);
                foreach (var (id, overlay) in _overlays)
                {
                    if (id == uncover) overlay.SetCoverAll(false);
                    overlay.SetRegions(perId.TryGetValue(id, out var r) ? r : Array.Empty<PixelRect>());
                }
                if (outputChanged) StatusChanged?.Invoke();
            });
        }
    }

    /// <summary>Overlay-Fenster je Monitor anlegen oder entfernen (nur auf dem UI-Thread).</summary>
    private void SyncOverlays(bool wanted)
    {
        if (!wanted)
        {
            foreach (var o in _overlays.Values) o.Close();
            _overlays.Clear();
            return;
        }
        var screens = WinForms.Screen.AllScreens.ToDictionary(s => s.DeviceName);
        foreach (var id in _overlays.Keys.Where(id => !screens.ContainsKey(id)).ToList())
        {
            _overlays[id].Close();
            _overlays.Remove(id);
        }
        foreach (var (id, screen) in screens)
        {
            if (_overlays.TryGetValue(id, out var existing)) { existing.MoveTo(screen.Bounds); continue; }
            var o = new OverlayWindow(screen.Bounds);
            o.SetBarColor(ParseColor(_settings.BarColor));
            o.Show();
            _overlays[id] = o;
        }
    }

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        if (!IsRunning) return;
        _ui.BeginInvoke(() =>
        {
            if (_overlays.Count > 0) SyncOverlays(true);
            _ocr?.ClearCache();
            Wake();
        });
    }

    private static System.Windows.Media.Color ParseColor(string hex)
    {
        try { return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex); }
        catch { return System.Windows.Media.Colors.Black; }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        Stop();
    }
}
