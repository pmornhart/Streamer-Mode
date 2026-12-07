using System.Diagnostics;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Obs;
using StreamerMode.Core.Settings;

namespace StreamerMode.App.Services;

/// <summary>Schaut alle 1,5 Sekunden, ob eines der eingestellten Programme läuft.</summary>
public sealed class ProcessWatcher : IDisposable
{
    private readonly ActivationController _controller;
    private readonly System.Threading.Timer _timer;
    private StreamerSettings _settings;
    private HashSet<string> _active = new();

    private static readonly string[] ObsProcesses = { "obs64", "obs32", "obs" };

    public ProcessWatcher(ActivationController controller, StreamerSettings settings)
    {
        _controller = controller;
        _settings = settings;
        _timer = new System.Threading.Timer(_ => Tick(), null, 0, 1500);
    }

    public void ApplySettings(StreamerSettings settings)
    {
        _settings = settings;
        Tick();
    }

    private void Tick()
    {
        try
        {
            var running = Process.GetProcesses().Select(p => { using (p) return p.ProcessName; }).ToList();
            var wanted = new List<string>();
            if (_settings.ProcessTriggersEnabled) wanted.AddRange(_settings.TriggerProcesses);
            if (_settings.ObsActivateWhenRunning) wanted.AddRange(ObsProcesses);

            var hits = new HashSet<string>(ProcessTriggerMatcher.Match(wanted, running));
            lock (this)
            {
                foreach (var gone in _active.Except(hits))
                    _controller.SetTrigger("process:" + gone, gone, false);
                foreach (var hit in hits.Except(_active))
                    _controller.SetTrigger("process:" + hit, Label(hit), true);
                _active = hits;
            }
        }
        catch (Exception ex) { Log.Write("Programmüberwachung: " + ex.Message); }
    }

    private static string Label(string process) => process switch
    {
        "outlook" or "olk" => "Outlook",
        "hxoutlook" => "Windows Mail",
        "thunderbird" => "Thunderbird",
        "obs64" or "obs32" or "obs" => "OBS",
        _ => process,
    };

    public void Dispose()
    {
        _timer.Dispose();
        _controller.ClearTriggers("process:");
    }
}

/// <summary>Verbindet sich mit OBS und schaltet den Streamer Mode bei Stream/Aufnahme ein.</summary>
public sealed class ObsTrigger : IAsyncDisposable
{
    private readonly ActivationController _controller;
    private readonly StreamerSettings _settings;
    private readonly ObsWebSocketClient _client;

    public ObsTrigger(ActivationController controller, StreamerSettings settings)
    {
        _controller = controller;
        _settings = settings;
        _client = new ObsWebSocketClient(settings.ObsHost, settings.ObsPort,
            SettingsStore.Unprotect(settings.ObsPasswordProtected));
        _client.StateChanged += Update;
        _client.Start();
    }

    public string Status => _client.Status
        + (_client.IsStreaming ? " · streamt" : "")
        + (_client.IsRecording ? " · nimmt auf" : "");

    public event Action? StatusChanged;

    private void Update()
    {
        _controller.SetTrigger("obs:stream", "OBS-Stream", _settings.ObsActivateOnStream && _client.IsStreaming);
        _controller.SetTrigger("obs:record", "OBS-Aufnahme", _settings.ObsActivateOnRecord && _client.IsRecording);
        StatusChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _client.StateChanged -= Update;
        await _client.DisposeAsync();
        _controller.ClearTriggers("obs:");
    }
}
