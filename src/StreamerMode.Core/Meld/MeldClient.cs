using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace StreamerMode.Core.Meld;

/// <summary>
/// Verbindung zu Meld Studio über seine WebChannel-Schnittstelle (ws://127.0.0.1:13376, Qt-WebChannel-Protokoll).
/// Liest, ob gestreamt oder aufgenommen wird, und die Szenen/Ebenen. Kann Ebenen einblenden.
/// </summary>
public sealed class MeldClient : IAsyncDisposable
{
    public const string DefaultUri = "ws://127.0.0.1:13376";
    private const string ObjectName = "meld";

    private readonly ClientWebSocket _ws = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, int> _methods = new();
    private readonly Dictionary<int, string> _propertyNames = new();
    private readonly Dictionary<string, JsonNode?> _properties = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private int _nextId = 1;

    public bool IsConnected => _ws.State == WebSocketState.Open;
    public bool IsStreaming => Bool("isStreaming");
    public bool IsRecording => Bool("isRecording");
    public JsonNode? Session => _properties.GetValueOrDefault("session");
    public bool CanSetProperty => _methods.ContainsKey("setProperty");

    /// <summary>Etwas hat sich geändert (Live-Status, Szenen, Ebenen).</summary>
    public event Action? Changed;
    public event Action? Disconnected;

    public async Task ConnectAsync(string uri, CancellationToken ct)
    {
        await _ws.ConnectAsync(new Uri(uri), ct);
        await SendAsync(new JsonObject { ["type"] = 3, ["id"] = 0 }); // Init
        _ = Task.Run(ReceiveLoopAsync);
    }

    public Task SetPropertyAsync(string objectId, string name, JsonNode value) =>
        InvokeAsync("setProperty", new JsonArray(objectId, name, value));

    public Task ToggleLayerAsync(string sceneId, string layerId) =>
        InvokeAsync("toggleLayer", new JsonArray(sceneId, layerId));

    private Task InvokeAsync(string method, JsonArray args)
    {
        if (!_methods.TryGetValue(method, out var idx)) return Task.CompletedTask;
        return SendAsync(new JsonObject
        {
            ["type"] = 6, ["object"] = ObjectName, ["method"] = idx, ["args"] = args, ["id"] = Interlocked.Increment(ref _nextId),
        });
    }

    private bool Bool(string name) => _properties.GetValueOrDefault(name) is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private async Task ReceiveLoopAsync()
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (_ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await _ws.ReceiveAsync(buffer, _cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) throw new WebSocketException("geschlossen");
                    ms.Write(buffer, 0, r.Count);
                } while (!r.EndOfMessage);
                if (Handle(Encoding.UTF8.GetString(ms.ToArray())))
                {
                    await SendAsync(new JsonObject { ["type"] = 4 }); // Idle: bereit für weitere Änderungen
                    Changed?.Invoke();
                }
            }
        }
        catch { /* Verbindung weg */ }
        Disconnected?.Invoke();
    }

    /// <returns>true, wenn sich Eigenschaften geändert haben.</returns>
    public bool Handle(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject msg) return false;
        int type = msg["type"]?.GetValue<int>() ?? 0;
        if (type == 10 && msg["id"]?.GetValue<int>() == 0 && msg["data"]?[ObjectName] is JsonObject obj)
        {
            // Antwort auf Init: Methoden, Eigenschaften und Startwerte
            if (obj["methods"] is JsonArray methods)
                foreach (var m in methods.OfType<JsonArray>())
                    if (m.Count >= 2) _methods[m[0]!.GetValue<string>()] = m[1]!.GetValue<int>();
            if (obj["properties"] is JsonArray props)
                foreach (var p in props.OfType<JsonArray>())
                {
                    if (p.Count < 4) continue;
                    int idx = p[0]!.GetValue<int>();
                    string name = p[1]!.GetValue<string>();
                    _propertyNames[idx] = name;
                    _properties[name] = p[3]?.DeepClone();
                }
            return true;
        }
        if (type == 2 && msg["data"] is JsonArray updates)
        {
            foreach (var u in updates.OfType<JsonObject>())
            {
                if (u["object"]?.GetValue<string>() != ObjectName || u["properties"] is not JsonObject props) continue;
                foreach (var (key, value) in props)
                    if (int.TryParse(key, out var idx) && _propertyNames.TryGetValue(idx, out var name))
                        _properties[name] = value?.DeepClone();
            }
            return true;
        }
        return false;
    }

    private async Task SendAsync(JsonObject msg)
    {
        var bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
        await _send.WaitAsync();
        try { if (_ws.State == WebSocketState.Open) await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, _cts.Token); }
        finally { _send.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try
        {
            if (_ws.State == WebSocketState.Open)
                await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", new CancellationTokenSource(1000).Token);
        }
        catch { }
        _ws.Dispose();
    }
}

/// <summary>Sucht in Meld die Browser-Ebene mit den Masken.</summary>
public static class MeldSession
{
    public sealed record Layer(string Id, string SceneId, string Name, bool Visible, string? Url);

    public static string? CurrentSceneId(JsonNode? session) =>
        Items(session).FirstOrDefault(i => i.Value?["type"]?.GetValue<string>() == "scene" && i.Value?["current"]?.GetValue<bool>() == true).Key;

    /// <summary>Alle Ebenen, deren Browser-Adresse auf die Masken-Seite zeigt.</summary>
    public static List<Layer> MaskLayers(JsonNode? session, int port) =>
        Items(session)
            .Where(i => i.Value?["type"]?.GetValue<string>() == "layer")
            .Select(i => new Layer(i.Key, i.Value?["parent"]?.GetValue<string>() ?? "", i.Value?["name"]?.GetValue<string>() ?? "",
                i.Value?["visible"]?.GetValue<bool>() ?? false, i.Value?["url"]?.GetValue<string>()))
            .Where(l => l.Url != null && (l.Url.Contains($"localhost:{port}") || l.Url.Contains($"127.0.0.1:{port}")))
            .ToList();

    private static IEnumerable<KeyValuePair<string, JsonNode?>> Items(JsonNode? session) =>
        session?["items"] is JsonObject items ? items : Enumerable.Empty<KeyValuePair<string, JsonNode?>>();
}
