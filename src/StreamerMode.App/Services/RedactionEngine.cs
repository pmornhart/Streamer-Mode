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
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly SemaphoreSlim _scanLock = new(1, 1);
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
        if (_wake.CurrentCount == 0) { try { _wake.Release(); } catch (SemaphoreFullException) { } }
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
            _ = Task.Run(() => LoopAsync(trackers, token));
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
        Stats.CurrentBars = 0;
        Output = "";
        StatusChanged?.Invoke();
        Log.Write("Schwärzung beendet");
    }

    private async Task LoopAsync(ConcurrentDictionary<string, RegionTracker> trackers, CancellationToken ct)
    {
        bool first = true;
        var lastFull = DateTime.UtcNow;
        var found = new Dictionary<string, List<PixelRect>>();
        var counter = new FindingCounter();

        while (!ct.IsCancellationRequested)
        {
            try { await _scanLock.WaitAsync(ct); } catch (OperationCanceledException) { break; }
            try
            {
                if (DateTime.UtcNow - lastFull > FullRefresh) { _ocr!.ClearCache(); lastFull = DateTime.UtcNow; }

                var screens = WinForms.Screen.AllScreens;
                var covers = _windows()?.Covers ?? Array.Empty<CoverWindow>();
                var perMonitor = new Dictionary<Drawing.Rectangle, IReadOnlyList<PixelRect>>();
                var perId = new Dictionary<string, IReadOnlyList<PixelRect>>();

                foreach (var screen in screens)
                {
                    if (ct.IsCancellationRequested) break;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var (lines, changed, exact) = await _ocr!.ReadAsync(screen.DeviceName, screen.Bounds, _settings.OcrScale,
                        _overlayBars.TryGetValue(screen.DeviceName, out var bars) ? bars : null);
                    if (changed || !found.ContainsKey(screen.DeviceName))
                    {
                        var matches = _mapper.FindMatches(lines);
                        found[screen.DeviceName] = RedactionMapper.MergeOverlapping(matches.Select(m => m.Rect).ToList())
                            .Select(r => r.Inflate(_settings.PaddingPx)).ToList();
                        Stats.AddFindings(counter.NewOnes(screen.DeviceName, matches));
                    }
                    if (changed) Stats.AddScanTime(watch.Elapsed.TotalMilliseconds);

                    var tracker = trackers.GetOrAdd(screen.DeviceName, _ => new RegionTracker(TimeSpan.FromMilliseconds(_settings.HoldMs)));
                    var regions = tracker.Update(found[screen.DeviceName], DateTime.UtcNow, allowRemoval: exact).ToList();

                    // Fenster, die komplett abgedeckt werden sollen (z. B. Banking-Website)
                    foreach (var c in covers)
                    {
                        var inter = Drawing.Rectangle.Intersect(c.Bounds, screen.Bounds);
                        if (inter.Width > 0 && inter.Height > 0)
                            regions.Add(new PixelRect(inter.X - screen.Bounds.X, inter.Y - screen.Bounds.Y, inter.Width, inter.Height));
                    }
                    perMonitor[screen.Bounds] = regions;
                    perId[screen.DeviceName] = regions;
                }

                if (ct.IsCancellationRequested) break;
                Stats.CurrentBars = perId.Values.Sum(r => r.Count);
                Publish(perMonitor, perId, first, ct);
                first = false;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log.Write("Fehler beim Scannen: " + ex.GetType().Name + ": " + ex.Message); }
            finally { _scanLock.Release(); }

            try { await _wake.WaitAsync(Math.Max(30, _settings.ScanIntervalMs), ct); }
            catch (OperationCanceledException) { break; }
        }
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

    /// <summary>Gibt die Stellen an OBS und/oder die Overlays weiter.</summary>
    private void Publish(Dictionary<Drawing.Rectangle, IReadOnlyList<PixelRect>> perMonitor,
        Dictionary<string, IReadOnlyList<PixelRect>> perId, bool first, CancellationToken ct)
    {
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

        _ui.BeginInvoke(() =>
        {
            if (ct.IsCancellationRequested) return;
            SyncOverlays(useOverlay);
            foreach (var (id, overlay) in _overlays)
            {
                if (first) overlay.SetCoverAll(false);
                overlay.SetRegions(perId.TryGetValue(id, out var r) ? r : Array.Empty<PixelRect>());
            }
            if (outputChanged) StatusChanged?.Invoke();
        });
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
