using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamerMode.Core.Obs;

/// <summary>
/// Minimaler Client für obs-websocket 5 (in OBS 28+ eingebaut: Werkzeuge → WebSocket-Servereinstellungen).
/// Meldet, ob OBS gerade streamt oder aufnimmt, und verbindet sich bei Abbruch automatisch neu.
/// </summary>
public sealed class ObsWebSocketClient : IAsyncDisposable
{
    private const int EventSubscriptionOutputs = 1 << 6;

    private readonly string _host;
    private readonly int _port;
    private readonly string? _password;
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

    /// <summary>Wird bei jeder Änderung von Verbindung, Stream oder Aufnahme ausgelöst.</summary>
    public event Action? StateChanged;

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
                SetState(false, false, false, "nicht verbunden: " + ex.Message);
            }
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        SetState(false, false, false, "beendet");
    }

    private async Task ConnectOnceAsync(CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectCts.CancelAfter(TimeSpan.FromSeconds(5));
        await ws.ConnectAsync(new Uri($"ws://{_host}:{_port}"), connectCts.Token).ConfigureAwait(false);

        var hello = await ReceiveAsync(ws, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("keine Antwort von OBS");
        if (hello["op"]?.GetValue<int>() != 0) throw new InvalidOperationException("unerwartete Antwort von OBS");

        var identify = new JsonObject
        {
            ["rpcVersion"] = 1,
            ["eventSubscriptions"] = EventSubscriptionOutputs,
        };
        var auth = hello["d"]?["authentication"];
        if (auth != null)
        {
            if (_password == null) throw new InvalidOperationException("OBS verlangt ein Passwort");
            identify["authentication"] = ComputeAuth(_password,
                auth["salt"]!.GetValue<string>(), auth["challenge"]!.GetValue<string>());
        }
        await SendAsync(ws, new JsonObject { ["op"] = 1, ["d"] = identify }, ct).ConfigureAwait(false);

        var identified = await ReceiveAsync(ws, ct).ConfigureAwait(false);
        if (identified?["op"]?.GetValue<int>() != 2)
            throw new InvalidOperationException("Anmeldung bei OBS fehlgeschlagen (Passwort falsch?)");

        SetState(true, false, false, "verbunden");
        await SendRequestAsync(ws, "GetStreamStatus", ct).ConfigureAwait(false);
        await SendRequestAsync(ws, "GetRecordStatus", ct).ConfigureAwait(false);

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var msg = await ReceiveAsync(ws, ct).ConfigureAwait(false);
            if (msg == null) break;
            HandleMessage(msg);
        }
        SetState(false, false, false, "Verbindung zu OBS getrennt");
    }

    /// <summary>Wertet Ereignisse und Antworten aus. Öffentlich, damit es testbar ist.</summary>
    public void HandleMessage(JsonNode msg)
    {
        int op = msg["op"]?.GetValue<int>() ?? -1;
        var d = msg["d"];
        if (d == null) return;

        if (op == 5) // Event
        {
            string? type = d["eventType"]?.GetValue<string>();
            bool? active = d["eventData"]?["outputActive"]?.GetValue<bool>();
            if (active == null) return;
            if (type == "StreamStateChanged") SetState(true, active.Value, IsRecording, Status);
            else if (type == "RecordStateChanged") SetState(true, IsStreaming, active.Value, Status);
        }
        else if (op == 7) // RequestResponse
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

    private static Task SendRequestAsync(ClientWebSocket ws, string type, CancellationToken ct) =>
        SendAsync(ws, new JsonObject
        {
            ["op"] = 6,
            ["d"] = new JsonObject { ["requestType"] = type, ["requestId"] = Guid.NewGuid().ToString("N") },
        }, ct);

    private static async Task SendAsync(ClientWebSocket ws, JsonNode node, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString());
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
    }

    private static async Task<JsonNode?> ReceiveAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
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
