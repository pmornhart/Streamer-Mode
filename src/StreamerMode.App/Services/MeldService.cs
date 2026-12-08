using System.Text.Json.Nodes;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Meld;
using StreamerMode.Core.Settings;

namespace StreamerMode.App.Services;

/// <summary>
/// Hält die Verbindung zu Meld Studio: schaltet Streamer Mode beim Live-Gehen/Aufnehmen ein und
/// blendet die Masken-Ebene ein, falls sie versteckt ist.
/// </summary>
public sealed class MeldService : IAsyncDisposable
{
    private readonly ActivationController _controller;
    private readonly CancellationTokenSource _cts = new();
    private StreamerSettings _settings;
    private MeldClient? _client;
    private string? _lastFixedLayer;

    public MeldService(ActivationController controller, StreamerSettings settings)
    {
        _controller = controller;
        _settings = settings;
        _ = Task.Run(LoopAsync);
    }

    public bool IsConnected => _client?.IsConnected == true;
    public bool IsLive => _client?.IsStreaming == true;
    public string Status { get; private set; } = "Meld Studio ist nicht geöffnet";
    /// <summary>Liegt die Masken-Ebene in der aktuellen Szene (und ist sichtbar)?</summary>
    public bool MaskLayerReady { get; private set; }

    public event Action? StatusChanged;

    public void ApplySettings(StreamerSettings settings)
    {
        _settings = settings;
        Evaluate();
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            if (_client == null || !_client.IsConnected)
            {
                if (_client != null) { await _client.DisposeAsync(); _client = null; Lost(); }
                try
                {
                    var c = new MeldClient();
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                    timeout.CancelAfter(2000);
                    await c.ConnectAsync(MeldClient.DefaultUri, timeout.Token);
                    c.Changed += Evaluate;
                    c.Disconnected += () => { Lost(); };
                    _client = c;
                    Log.Write("Meld Studio verbunden");
                }
                catch { /* Meld läuft nicht – später nochmal */ }
            }
            try { await Task.Delay(3000, _cts.Token); } catch { break; }
        }
    }

    private void Lost()
    {
        _controller.ClearTriggers("meld:");
        MaskLayerReady = false;
        SetStatus("Meld Studio ist nicht geöffnet");
    }

    private void Evaluate()
    {
        var c = _client;
        if (c == null || !c.IsConnected) return;
        _controller.SetTrigger("meld:stream", "Meld-Stream", _settings.MeldActivateOnStream && c.IsStreaming);
        _controller.SetTrigger("meld:record", "Meld-Aufnahme", _settings.MeldActivateOnRecord && c.IsRecording);

        var scene = MeldSession.CurrentSceneId(c.Session);
        var layers = MeldSession.MaskLayers(c.Session, _settings.MaskPagePort);
        var inScene = layers.FirstOrDefault(l => l.SceneId == scene);
        MaskLayerReady = inScene is { Visible: true };

        // Versteckte Masken-Ebene einmal einblenden (Meld ab Schnittstelle Version 2)
        if (inScene is { Visible: false } && c.CanSetProperty && _lastFixedLayer != inScene.Id)
        {
            _lastFixedLayer = inScene.Id;
            _ = c.SetPropertyAsync(inScene.Id, "visible", JsonValue.Create(true));
        }

        string live = c.IsStreaming ? "live" : c.IsRecording ? "nimmt auf" : "nicht live";
        string mask = inScene == null
            ? (layers.Count > 0 ? "Masken-Ebene fehlt in dieser Szene" : "Masken-Ebene noch nicht angelegt")
            : inScene.Visible ? "Masken-Ebene bereit" : "Masken-Ebene ist ausgeblendet";
        SetStatus($"Verbunden · {live} · {mask}");
    }

    private void SetStatus(string s)
    {
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_client != null) await _client.DisposeAsync();
        _controller.ClearTriggers("meld:");
    }
}
