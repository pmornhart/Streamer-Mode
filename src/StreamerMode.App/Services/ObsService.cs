using System.Text.Json.Nodes;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Detection;
using StreamerMode.Core.Obs;
using StreamerMode.Core.Settings;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace StreamerMode.App.Services;

/// <summary>
/// Alles rund um OBS: Stream/Aufnahme als Auslöser und die Masken, die nur im OBS-Bild schwärzen.
///
/// So funktionieren die Masken: Die App legt in OBS eine eigene Szene „Streamer Mode Masken“ mit
/// schwarzen Farbflächen an und hängt diese Szene ganz oben in deine aktuelle Szene. Die Flächen werden
/// genau dorthin geschoben, wo auf deiner Bildschirmaufnahme etwas Sensibles steht. Du selbst siehst
/// deinen Bildschirm unverändert.
/// </summary>
public sealed class ObsService : IAsyncDisposable
{
    public const string MaskScene = "Streamer Mode Masken";
    private const string MaskPrefix = "Streamer Mode Maske ";
    private const string DelayFilter = "Streamer Mode Verzögerung";
    private const int PoolSize = 48;
    private const double Unit = 64; // Farbflächen sind 64×64 px und werden skaliert

    private readonly ActivationController _controller;
    private readonly StreamerSettings _settings;
    private readonly ObsWebSocketClient _client;
    private readonly SemaphoreSlim _setupLock = new(1, 1);
    private readonly List<int> _pool = new();
    private readonly Dictionary<int, (bool On, double X, double Y, double W, double H)> _sent = new();
    private List<(Drawing.Rectangle Monitor, ObsMaskLayout Layout)> _captures = new();
    private string? _programScene;
    private DateTime _lastSetup = DateTime.MinValue;
    private volatile bool _ready;

    public ObsService(ActivationController controller, StreamerSettings settings)
    {
        _controller = controller;
        _settings = settings;
        _client = new ObsWebSocketClient(settings.ObsHost, settings.ObsPort,
            SettingsStore.Unprotect(settings.ObsPasswordProtected));
        _client.StateChanged += OnState;
        _client.Connected += () => _ = SetupAsync(force: true);
        _client.ProgramSceneChanged += scene => { _ = SetupAsync(force: true); };
        _client.Start();
    }

    public bool IsConnected => _client.IsConnected;

    /// <summary>OBS ist verbunden und mindestens eine Bildschirmaufnahme wurde gefunden.</summary>
    public bool CanMask => _client.IsConnected && _ready;

    public string Status
    {
        get
        {
            if (!_client.IsConnected) return _client.Status;
            var s = "verbunden";
            if (_client.IsStreaming) s += " · streamt";
            if (_client.IsRecording) s += " · nimmt auf";
            if (!_ready) s += " · keine Bildschirmaufnahme in der Szene gefunden";
            return s;
        }
    }

    public event Action? StatusChanged;

    private void OnState()
    {
        if (!_client.IsConnected) { _ready = false; lock (_sent) _sent.Clear(); _pool.Clear(); }
        _controller.SetTrigger("obs:stream", "OBS-Stream", _settings.ObsActivateOnStream && _client.IsStreaming);
        _controller.SetTrigger("obs:record", "OBS-Aufnahme", _settings.ObsActivateOnRecord && _client.IsRecording);
        StatusChanged?.Invoke();
    }

    /// <summary>Richtet Masken-Szene, Farbflächen und Verzögerung ein und liest die Lage der Bildschirmaufnahmen.</summary>
    public async Task SetupAsync(bool force = false)
    {
        if (!_client.IsConnected) return;
        // Wer nur auf dem Bildschirm schwärzt, bekommt in OBS nichts angelegt.
        if (_settings.Target == RedactionTarget.Screen) { _ready = false; return; }
        if (!force && DateTime.UtcNow - _lastSetup < TimeSpan.FromSeconds(3)) return;
        if (!await _setupLock.WaitAsync(0)) return;
        try
        {
            _lastSetup = DateTime.UtcNow;
            var scenes = await _client.RequestAsync("GetSceneList");
            _programScene = scenes?["currentProgramSceneName"]?.GetValue<string>();
            bool hasMaskScene = scenes?["scenes"]?.AsArray().Any(s => s?["sceneName"]?.GetValue<string>() == MaskScene) == true;
            if (!hasMaskScene) await _client.RequestAsync("CreateScene", new JsonObject { ["sceneName"] = MaskScene });

            if (force || _pool.Count == 0)
            {
                await EnsurePoolAsync();
                if (_programScene != null && _programScene != MaskScene) await EnsureNestedAsync(_programScene);
                await EnsureDelayAsync();
            }
            await ReadCapturesAsync();
            _ready = _captures.Count > 0;
        }
        catch (Exception ex)
        {
            _ready = false;
            Log.Write("OBS-Masken einrichten: " + ex.Message);
        }
        finally
        {
            _setupLock.Release();
            StatusChanged?.Invoke();
        }
    }

    private async Task EnsurePoolAsync()
    {
        var items = (await _client.RequestAsync("GetSceneItemList", new JsonObject { ["sceneName"] = MaskScene }))?["sceneItems"]?.AsArray()
                    ?? new JsonArray();
        var byName = items.Where(i => i != null).ToDictionary(
            i => i!["sourceName"]!.GetValue<string>(), i => (int)i!["sceneItemId"]!.GetValue<double>());
        uint color = AbgrColor(_settings.BarColor);
        _pool.Clear();
        for (int n = 1; n <= PoolSize; n++)
        {
            string name = MaskPrefix + n.ToString("00");
            if (!byName.TryGetValue(name, out int id))
            {
                var res = await _client.RequestAsync("CreateInput", new JsonObject
                {
                    ["sceneName"] = MaskScene,
                    ["inputName"] = name,
                    ["inputKind"] = "color_source_v3",
                    ["inputSettings"] = new JsonObject { ["color"] = color, ["width"] = (int)Unit, ["height"] = (int)Unit },
                    ["sceneItemEnabled"] = false,
                });
                id = (int)res!["sceneItemId"]!.GetValue<double>();
            }
            _pool.Add(id);
        }
        // Farbe angleichen, falls sie in den Einstellungen geändert wurde
        await _client.SendBatchAsync(Enumerable.Range(1, PoolSize).Select(n => ("SetInputSettings", new JsonObject
        {
            ["inputName"] = MaskPrefix + n.ToString("00"),
            ["inputSettings"] = new JsonObject { ["color"] = color },
        })));
        lock (_sent) _sent.Clear();
    }

    /// <summary>Hängt die Masken-Szene ganz oben in die laufende Szene.</summary>
    private async Task EnsureNestedAsync(string scene)
    {
        var items = (await _client.RequestAsync("GetSceneItemList", new JsonObject { ["sceneName"] = scene }))?["sceneItems"]?.AsArray()
                    ?? new JsonArray();
        var mine = items.FirstOrDefault(i => i?["sourceName"]?.GetValue<string>() == MaskScene);
        int id;
        if (mine == null)
        {
            var res = await _client.RequestAsync("CreateSceneItem", new JsonObject
            {
                ["sceneName"] = scene, ["sourceName"] = MaskScene, ["sceneItemEnabled"] = true,
            });
            id = (int)res!["sceneItemId"]!.GetValue<double>();
            await _client.RequestAsync("SetSceneItemLocked", new JsonObject
            {
                ["sceneName"] = scene, ["sceneItemId"] = id, ["sceneItemLocked"] = true,
            });
        }
        else id = (int)mine["sceneItemId"]!.GetValue<double>();

        int top = items.Count - (mine == null ? 0 : 1);
        await _client.RequestAsync("SetSceneItemIndex", new JsonObject
        {
            ["sceneName"] = scene, ["sceneItemId"] = id, ["sceneItemIndex"] = top,
        });
    }

    /// <summary>Findet die Bildschirmaufnahmen der Szene und ordnet sie den Monitoren zu (nach Größe).</summary>
    private async Task ReadCapturesAsync()
    {
        var result = new List<(Drawing.Rectangle, ObsMaskLayout)>();
        if (_programScene == null) { _captures = result; return; }
        var items = (await _client.RequestAsync("GetSceneItemList", new JsonObject { ["sceneName"] = _programScene }))?["sceneItems"]?.AsArray()
                    ?? new JsonArray();
        var screens = WinForms.Screen.AllScreens.Select(s => s.Bounds).ToList();
        var used = new HashSet<int>();
        foreach (var item in items)
        {
            if (item == null || item["inputKind"]?.GetValue<string>() != "monitor_capture") continue;
            if (item["sceneItemEnabled"]?.GetValue<bool>() == false) continue;
            var t = item["sceneItemTransform"];
            if (t == null) continue;
            int w = (int)(t["sourceWidth"]?.GetValue<double>() ?? 0), h = (int)(t["sourceHeight"]?.GetValue<double>() ?? 0);
            int idx = screens.FindIndex(s => s.Width == w && s.Height == h && !used.Contains(screens.IndexOf(s)));
            if (idx < 0) continue;
            used.Add(idx);
            result.Add((screens[idx], ObsMaskLayout.FromTransform(t)));
        }
        _captures = result;
    }

    /// <summary>Optional: Bildschirmaufnahme in OBS etwas verzögern, damit die Masken immer vor dem Text da sind.</summary>
    private async Task EnsureDelayAsync()
    {
        if (_programScene == null) return;
        var items = (await _client.RequestAsync("GetSceneItemList", new JsonObject { ["sceneName"] = _programScene }))?["sceneItems"]?.AsArray()
                    ?? new JsonArray();
        foreach (var item in items.Where(i => i?["inputKind"]?.GetValue<string>() == "monitor_capture"))
        {
            string source = item!["sourceName"]!.GetValue<string>();
            JsonNode? existing = null;
            try { existing = await _client.RequestAsync("GetSourceFilter", new JsonObject { ["sourceName"] = source, ["filterName"] = DelayFilter }); }
            catch (ObsRequestException) { /* noch nicht da */ }

            if (_settings.ObsSafetyDelayMs <= 0)
            {
                if (existing != null)
                    await _client.RequestAsync("RemoveSourceFilter", new JsonObject { ["sourceName"] = source, ["filterName"] = DelayFilter });
                continue;
            }
            var settings = new JsonObject { ["delay_ms"] = _settings.ObsSafetyDelayMs };
            if (existing == null)
                await _client.RequestAsync("CreateSourceFilter", new JsonObject
                {
                    ["sourceName"] = source, ["filterName"] = DelayFilter, ["filterKind"] = "gpu_delay", ["filterSettings"] = settings,
                });
            else
                await _client.RequestAsync("SetSourceFilterSettings", new JsonObject
                {
                    ["sourceName"] = source, ["filterName"] = DelayFilter, ["filterSettings"] = settings,
                });
        }
    }

    /// <summary>Schiebt die Masken an die neuen Stellen. Schickt nur Änderungen, alles in einer Nachricht.</summary>
    /// <param name="regions">Je Monitor (Bildschirmkoordinaten) die Rechtecke relativ zum Monitor.</param>
    public void UpdateMasks(IReadOnlyDictionary<Drawing.Rectangle, IReadOnlyList<PixelRect>> regions)
    {
        if (!CanMask || _pool.Count == 0) return;
        lock (_sent) UpdateMasksLocked(regions);
    }

    private void UpdateMasksLocked(IReadOnlyDictionary<Drawing.Rectangle, IReadOnlyList<PixelRect>> regions)
    {
        _ = SetupAsync(); // alle 3 s Lage der Aufnahmen auffrischen (falls in OBS verschoben)

        var canvas = new List<PixelRect>();
        foreach (var (monitor, layout) in _captures)
            if (regions.TryGetValue(monitor, out var list))
                foreach (var r in list)
                    if (layout.Map(r) is { } c) canvas.Add(c);

        // Zu viele Stellen: die letzten zu einer großen Fläche zusammenfassen
        if (canvas.Count > _pool.Count)
        {
            var rest = canvas.Skip(_pool.Count - 1).Aggregate(PixelRect.Union);
            canvas = canvas.Take(_pool.Count - 1).Append(rest).ToList();
        }

        var batch = new List<(string, JsonObject)>();
        for (int i = 0; i < _pool.Count; i++)
        {
            int id = _pool[i];
            if (i < canvas.Count)
            {
                var c = canvas[i];
                var next = (true, Math.Round(c.X), Math.Round(c.Y), Math.Ceiling(c.Width), Math.Ceiling(c.Height));
                if (_sent.TryGetValue(id, out var prev) && prev == next) continue;
                batch.Add(("SetSceneItemTransform", new JsonObject
                {
                    ["sceneName"] = MaskScene, ["sceneItemId"] = id,
                    ["sceneItemTransform"] = new JsonObject
                    {
                        ["positionX"] = next.Item2, ["positionY"] = next.Item3,
                        ["scaleX"] = next.Item4 / Unit, ["scaleY"] = next.Item5 / Unit,
                        ["alignment"] = 5, ["rotation"] = 0, ["boundsType"] = "OBS_BOUNDS_NONE",
                    },
                }));
                if (!(prev.On)) batch.Add(Enable(id, true));
                _sent[id] = next;
            }
            else if (!_sent.TryGetValue(id, out var prev) || prev.On)
            {
                batch.Add(Enable(id, false));
                _sent[id] = (false, 0, 0, 0, 0);
            }
        }
        _ = _client.SendBatchAsync(batch);
    }

    /// <summary>Alle Masken ausblenden (Streamer Mode aus).</summary>
    public void ClearMasks()
    {
        if (!_client.IsConnected || _pool.Count == 0) return;
        lock (_sent)
        {
            _ = _client.SendBatchAsync(_pool.Select(id => Enable(id, false)).ToList());
            foreach (var id in _pool) _sent[id] = (false, 0, 0, 0, 0);
        }
    }

    private static (string, JsonObject) Enable(int id, bool on) => ("SetSceneItemEnabled", new JsonObject
    {
        ["sceneName"] = MaskScene, ["sceneItemId"] = id, ["sceneItemEnabled"] = on,
    });

    /// <summary>#RRGGBB → OBS-Farbwert (ABGR).</summary>
    private static uint AbgrColor(string hex)
    {
        try
        {
            var c = Drawing.ColorTranslator.FromHtml(hex);
            return 0xFF000000u | ((uint)c.B << 16) | ((uint)c.G << 8) | c.R;
        }
        catch { return 0xFF000000u; }
    }

    public async ValueTask DisposeAsync()
    {
        ClearMasks();
        await Task.Delay(100);
        _client.StateChanged -= OnState;
        await _client.DisposeAsync();
        _controller.ClearTriggers("obs:");
    }
}
