using System.Diagnostics;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Settings;

namespace StreamerMode.App.Services;

/// <summary>Schaut jede Sekunde, ob eine App aus der Liste läuft (auch ohne sichtbares Fenster, z. B. im Infobereich).</summary>
public sealed class ProcessWatcher : IDisposable
{
    private static readonly string[] ObsProcesses = { "obs64", "obs32", "obs" };

    private readonly ActivationController _controller;
    private readonly System.Threading.Timer _timer;
    private StreamerSettings _settings;
    private Dictionary<string, string> _active = new();
    private int _busy;

    public ProcessWatcher(ActivationController controller, StreamerSettings settings)
    {
        _controller = controller;
        _settings = settings;
        _timer = new System.Threading.Timer(_ => Tick(), null, 0, 1000);
    }

    public void ApplySettings(StreamerSettings settings)
    {
        _settings = settings;
        ThreadPool.QueueUserWorkItem(_ => Tick());
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var running = new HashSet<string>(Process.GetProcesses().Select(p =>
            {
                using (p) return ProcessTriggerMatcher.Normalize(p.ProcessName);
            }));

            var wanted = new Dictionary<string, string>();
            foreach (var t in _settings.Triggers.Where(t => t.Kind == TriggerKind.App && t.Activates))
            {
                var n = ProcessTriggerMatcher.Normalize(t.Match);
                if (n.Length > 0 && running.Contains(n)) wanted[n] = t.DisplayName.Length > 0 ? t.DisplayName : n;
            }
            if (_settings.ObsActivateWhenRunning)
                foreach (var n in ObsProcesses.Where(running.Contains)) wanted[n] = "OBS";
            foreach (var app in StreamingApps.Running(_settings.StreamingAppsWhenRunning, running))
                wanted["stream:" + app.Id] = app.Name;

            foreach (var gone in _active.Keys.Except(wanted.Keys)) _controller.SetTrigger("process:" + gone, "", false);
            foreach (var (n, label) in wanted.Where(w => !_active.ContainsKey(w.Key)))
                _controller.SetTrigger("process:" + n, label, true);
            _active = wanted;
        }
        catch (Exception ex) { Log.Write("Programmüberwachung: " + ex.Message); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _controller.ClearTriggers("process:");
    }
}
