using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace StreamerMode.Core.Obs;

/// <summary>
/// Client für obs-websocket 5 (in OBS 28+ eingebaut: Werkzeuge → WebSocket-Servereinstellungen).
/// Meldet Stream/Aufnahme, verbindet sich bei Abbruch neu und kann Befehle an OBS schicken.
/// </summary>
public sealed class ObsWebSocketClient : IAsyncDisposable
{
    private const int SubScenes = 1 << 2;
    private const int SubOutputs = 1 << 6;

    private readonly string _host;
    private readonly int _port;
    private readonly string? _password;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public ObsWebSocketClient(string host, int port, string? password)
    {
        _host = host;
        _port = port;
        _password = string.IsNullOrEmpty(password) ? null : password;
    }

    public bool IsConnected { get; private set; }
    public bool IsStreaming { get; private set; }
    public bool IsRecording { get; private set; }
    public string Status { get; private set; } = "nicht verbunden";

    /// <summary>Verbindung, Stream oder Aufnahme haben sich geändert.</summary>
    public event Action? StateChanged;

    /// <summary>Frisch verbunden (z. B. um die Masken in OBS einzurichten).</summary>
    public event Action? Connected;

    /// <summary>In OBS wurde die Programm-Szene gewechselt.</summary>
    public event Action<string>? ProgramSceneChanged;

    public void Start()
    {
        if (_loop != null) return;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    public async ValueTask DisposeAsync()
    {
        if (_cts == null) return;
        _cts.Cancel();
        try { if (_loop != null) await _loop.ConfigureAwait(false); } catch { /* beim Beenden egal */ }
        _cts.Dispose();
        _cts = null;
        _loop = null;
    }

    public static string ComputeAuth(string password, string salt, string challenge)
    {
        string secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
    }

    /// <summary>Schickt eine Anfrage an OBS und wartet auf die Antwort (responseData).</summary>
    /// <exception cref="ObsRequestException">OBS hat die Anfrage abgelehnt.</exception>
    public async Task<JsonNode?> RequestAsync(string type, JsonObject? data = null, int timeoutMs = 3000)
    {
        var ws = _ws ?? throw new InvalidOperationException("nicht mit OBS verbunden");
        string id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var d = new JsonObject { ["requestType"] = type, ["requestId"] = id };
        if (data != null) d["requestData"] = data;
        try
        {
            await SendAsync(ws, new JsonObject { ["op"] = 6, ["d"] = d }).ConfigureAwait(false);
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs)).ConfigureAwait(false);
            if (done != tcs.Task) throw new TimeoutException($"OBS antwortet nicht auf {type}");
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Viele Befehle in einer Nachricht (schnell, z. B. alle Masken auf einmal verschieben). Wartet nicht.</summary>
    public Task SendBatchAsync(IEnumerable<(string Type, JsonObject Data)> requests)
    {
        var ws = _ws;
        if (ws == null) return Task.CompletedTask;
        var arr = new JsonArray();
        foreach (var (type, data) in requests)
            arr.Add(new JsonObject { ["requestType"] = type, ["requestData"] = data });
        if (arr.Count == 0) return Task.CompletedTask;
        return SendAsync(ws, new JsonObject
        {
            ["op"] = 8,
            ["d"] = new JsonObject
            {
                ["requestId"] = Guid.NewGuid().ToString("N"),
                ["haltOnFailure"] = false,
                ["executionType"] = 0,
                ["requests"] = arr,
            },
        });
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ConnectOnceAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                SetState(false, false, false, "nicht verbunden – " + ex.Message);
            }
            finally
            {
                _ws = null;
                foreach (var p in _pending.Values) p.TrySetException(new InvalidOperationException("Verbindung zu OBS getrennt"));
                _pending.Clear();
            }
            try { await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        SetState(false, false, false, "beendet");
    }

    private async Task ConnectOnceAsync(CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectCts.CancelAfter(TimeSpan.FromSeconds(4));
        await ws.ConnectAsync(new Uri($"ws://{_host}:{_port}"), connectCts.Token).ConfigureAwait(false);

        var hello = await ReceiveAsync(ws, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("keine Antwort");
        if (hello["op"]?.GetValue<int>() != 0) throw new InvalidOperationException("unerwartete Antwort");

        var identify = new JsonObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = SubScenes | SubOutputs };
        var auth = hello["d"]?["authentication"];
        if (auth != null)
        {
            if (_password == null) throw new InvalidOperationException("OBS verlangt ein Passwort");
            identify["authentication"] = ComputeAuth(_password,
                auth["salt"]!.GetValue<string>(), auth["challenge"]!.GetValue<string>());
        }
        await SendAsync(ws, new JsonObject { ["op"] = 1, ["d"] = identify }).ConfigureAwait(false);

        var identified = await ReceiveAsync(ws, ct).ConfigureAwait(false);
        if (identified?["op"]?.GetValue<int>() != 2)
            throw new InvalidOperationException("Anmeldung fehlgeschlagen (Passwort falsch?)");

        _ws = ws;
        SetState(true, false, false, "verbunden");

        // Empfangen läuft hier weiter; Anfragen dürfen erst danach losgeschickt werden.
        var receive = ReceiveLoopAsync(ws, ct);
        _ = Task.Run(async () =>
        {
            try
            {
                HandleMessage(Wrap("GetStreamStatus", await RequestAsync("GetStreamStatus").ConfigureAwait(false)));
                HandleMessage(Wrap("GetRecordStatus", await RequestAsync("GetRecordStatus").ConfigureAwait(false)));
                Connected?.Invoke();
            }
            catch { /* Verbindung schon wieder weg */ }
        }, ct);
        await receive.ConfigureAwait(false);
        SetState(false, false, false, "Verbindung zu OBS getrennt");
    }

    private static JsonNode Wrap(string type, JsonNode? data) =>
        new JsonObject { ["op"] = 7, ["d"] = new JsonObject { ["requestType"] = type, ["responseData"] = data?.DeepClone() } };

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var msg = await ReceiveAsync(ws, ct).ConfigureAwait(false);
            if (msg == null) break;
            if (msg["op"]?.GetValue<int>() == 7)
            {
                var d = msg["d"]!;
                string? id = d["requestId"]?.GetValue<string>();
                if (id != null && _pending.TryGetValue(id, out var tcs))
                {
                    bool ok = d["requestStatus"]?["result"]?.GetValue<bool>() ?? false;
                    if (ok) tcs.TrySetResult(d["responseData"]?.DeepClone());
                    else tcs.TrySetException(new ObsRequestException(
                        d["requestType"]?.GetValue<string>() ?? "?",
                        d["requestStatus"]?["code"]?.GetValue<int>() ?? 0,
                        d["requestStatus"]?["comment"]?.GetValue<string>() ?? ""));
                    continue;
                }
            }
            HandleMessage(msg);
        }
    }

    /// <summary>Wertet Ereignisse und Antworten aus. Öffentlich, damit es testbar ist.</summary>
    public void HandleMessage(JsonNode msg)
    {
        int op = msg["op"]?.GetValue<int>() ?? -1;
        var d = msg["d"];
        if (d == null) return;

        if (op == 5)
        {
            string? type = d["eventType"]?.GetValue<string>();
            if (type == "CurrentProgramSceneChanged")
            {
                var name = d["eventData"]?["sceneName"]?.GetValue<string>();
                if (name != null) ProgramSceneChanged?.Invoke(name);
                return;
            }
            bool? active = d["eventData"]?["outputActive"]?.GetValue<bool>();
            if (active == null) return;
            if (type == "StreamStateChanged") SetState(true, active.Value, IsRecording, Status);
            else if (type == "RecordStateChanged") SetState(true, IsStreaming, active.Value, Status);
        }
        else if (op == 7)
        {
            string? type = d["requestType"]?.GetValue<string>();
            bool? active = d["responseData"]?["outputActive"]?.GetValue<bool>();
            if (active == null) return;
            if (type == "GetStreamStatus") SetState(true, active.Value, IsRecording, Status);
            else if (type == "GetRecordStatus") SetState(true, IsStreaming, active.Value, Status);
        }
    }

    private void SetState(bool connected, bool streaming, bool recording, string status)
    {
        if (connected == IsConnected && streaming == IsStreaming && recording == IsRecording && status == Status) return;
        IsConnected = connected;
        IsStreaming = streaming;
        IsRecording = recording;
        Status = status;
        StateChanged?.Invoke();
    }

    private async Task SendAsync(ClientWebSocket ws, JsonNode node)
    {
        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString());
        await _sendLock.WaitAsync().ConfigureAwait(false);
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false); }
        finally { _sendLock.Release(); }
    }

    private static async Task<JsonNode?> ReceiveAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var res = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (res.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, res.Count);
            if (res.EndOfMessage) break;
        }
        return JsonNode.Parse(ms.ToArray());
    }
}

public sealed class ObsRequestException : Exception
{
    public int Code { get; }

    public ObsRequestException(string type, int code, string comment)
        : base($"OBS lehnt {type} ab ({code}) {comment}".Trim()) => Code = code;
}
