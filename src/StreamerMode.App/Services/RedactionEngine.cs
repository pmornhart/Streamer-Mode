using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using StreamerMode.App.Overlay;
using StreamerMode.Core.Detection;
using StreamerMode.Core.Settings;
using WinForms = System.Windows.Forms;

namespace StreamerMode.App.Services;

/// <summary>
/// Herzstück: liest regelmäßig alle Monitore, sucht sensible Daten und legt schwarze Balken darüber.
/// </summary>
public sealed class RedactionEngine : IDisposable
{
    private readonly Dispatcher _ui;
    private readonly Dictionary<string, OverlayWindow> _overlays = new();
    private System.Collections.Concurrent.ConcurrentDictionary<string, RegionTracker> _trackers = new();
    private ScreenOcr? _ocr;
    private StreamerSettings _settings;
    private RedactionMapper _mapper;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private DispatcherTimer? _topmostTimer;
    // Nur ein Scan gleichzeitig, auch wenn schnell aus- und wieder eingeschaltet wird.
    private readonly SemaphoreSlim _scanLock = new(1, 1);

    public RedactionEngine(Dispatcher ui, StreamerSettings settings)
    {
        _ui = ui;
        _settings = settings;
        _mapper = BuildMapper(settings);
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
    }

    public bool IsRunning => _cts != null;

    /// <summary>Letzte Fehlermeldung (z. B. fehlendes Sprachpaket), für die Anzeige im Fenster.</summary>
    public string? LastError { get; private set; }

    public event Action? StatusChanged;

    public void ApplySettings(StreamerSettings settings)
    {
        _settings = settings;
        _mapper = BuildMapper(settings);
        foreach (var t in _trackers.Values) t.Hold = TimeSpan.FromMilliseconds(settings.HoldMs);
        _ocr?.ClearCache();
        _ui.Invoke(() =>
        {
            foreach (var o in _overlays.Values) o.SetBarColor(ParseColor(settings.BarColor));
        });
    }

    private static RedactionMapper BuildMapper(StreamerSettings s) =>
        new(new SensitiveTextDetector(s.EnabledCategories, s.CustomTerms));

    public void Start()
    {
        if (_cts != null) return;
        try
        {
            _ocr ??= new ScreenOcr();
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Log.Write("Texterkennung fehlt: " + ex.Message);
        }

        _ui.Invoke(() =>
        {
            RebuildOverlays();
            // Bis der erste Scan durch ist, sicherheitshalber alles abdecken (oder bei fehlender Texterkennung dauerhaft).
            bool cover = _settings.CoverScreenUntilFirstScan || _ocr == null;
            foreach (var o in _overlays.Values) o.SetCoverAll(cover);
            _topmostTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal,
                (_, _) => { foreach (var o in _overlays.Values) o.BringToTop(); }, _ui);
        });

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _trackers = new();
        var trackers = _trackers;
        if (_ocr != null) _loop = Task.Run(() => LoopAsync(trackers, token));
        StatusChanged?.Invoke();
        Log.Write("Schwärzung gestartet");
    }

    public void Stop()
    {
        if (_cts == null) return;
        // Nicht auf den Scan warten: er wartet evtl. selbst auf den UI-Thread. Er bricht von allein ab.
        _cts.Cancel();
        _cts = null;
        _loop = null;
        _ui.Invoke(() =>
        {
            _topmostTimer?.Stop();
            _topmostTimer = null;
            foreach (var o in _overlays.Values) o.Close();
            _overlays.Clear();
        });
        _ocr?.ClearCache();
        StatusChanged?.Invoke();
        Log.Write("Schwärzung beendet");
    }

    private async Task LoopAsync(System.Collections.Concurrent.ConcurrentDictionary<string, RegionTracker> trackers, CancellationToken ct)
    {
        bool first = true;
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                await _scanLock.WaitAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            try
            {
                foreach (var screen in WinForms.Screen.AllScreens)
                {
                    if (ct.IsCancellationRequested) break;
                    var lines = await _ocr!.ReadAsync(screen.DeviceName, screen.Bounds, _settings.OcrScale);
                    var found = _mapper.FindRegions(lines).Select(r => r.Inflate(_settings.PaddingPx)).ToList();
                    var tracker = trackers.GetOrAdd(screen.DeviceName,
                        _ => new RegionTracker(TimeSpan.FromMilliseconds(_settings.HoldMs)));
                    var regions = tracker.Update(found, DateTime.UtcNow);
                    string id = screen.DeviceName;
                    await _ui.InvokeAsync(() =>
                    {
                        if (ct.IsCancellationRequested) return;
                        if (_overlays.TryGetValue(id, out var overlay))
                        {
                            if (first) overlay.SetCoverAll(false);
                            overlay.SetRegions(regions);
                        }
                    });
                }
                first = false;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log.Write("Fehler beim Scannen: " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                _scanLock.Release();
            }

            var wait = TimeSpan.FromMilliseconds(Math.Max(100, _settings.ScanIntervalMs)) - (DateTime.UtcNow - started);
            if (wait > TimeSpan.Zero)
            {
                try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private void RebuildOverlays()
    {
        var screens = WinForms.Screen.AllScreens.ToDictionary(s => s.DeviceName);
        foreach (var id in _overlays.Keys.Where(id => !screens.ContainsKey(id)).ToList())
        {
            _overlays[id].Close();
            _overlays.Remove(id);
        }
        foreach (var (id, screen) in screens)
        {
            if (_overlays.TryGetValue(id, out var existing))
            {
                existing.MoveTo(screen.Bounds);
                continue;
            }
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
            RebuildOverlays();
            _ocr?.ClearCache();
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
