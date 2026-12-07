using System.Windows.Automation;
using StreamerMode.App.Native;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Detection;
using StreamerMode.Core.Settings;
using Drawing = System.Drawing;

namespace StreamerMode.App.Services;

/// <summary>Ein sichtbares Fenster, das komplett abgedeckt werden soll (Rechteck in Bildschirmkoordinaten).</summary>
public readonly record struct CoverWindow(Drawing.Rectangle Bounds, string Label);

/// <summary>
/// Schaut nach offenen Fenstern: Welche Apps/Websites aus der Liste sind offen? Welche Fenster
/// müssen komplett abgedeckt werden? Bei einem Fensterwechsel meldet es sich sofort.
/// </summary>
public sealed class WindowScanner : IDisposable
{
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc", "librewolf", "waterfox", "chromium",
    };

    private readonly ActivationController _controller;
    private readonly System.Threading.Timer _timer;
    private readonly Dictionary<uint, (string Name, string? Path)> _procCache = new();
    private readonly Dictionary<IntPtr, (string Url, DateTime At)> _urlCache = new();
    private readonly Win32Windows.WinEventDelegate _hookProc;
    private IntPtr _hook;
    private StreamerSettings _settings;
    private HashSet<string> _activeKeys = new();
    private volatile CoverWindow[] _covers = Array.Empty<CoverWindow>();
    private int _busy;

    /// <summary>Das Vordergrundfenster hat gewechselt: jetzt sofort neu lesen.</summary>
    public event Action? ForegroundChanged;

    public WindowScanner(ActivationController controller, StreamerSettings settings)
    {
        _controller = controller;
        _settings = settings;
        _hookProc = OnWinEvent;
        // Muss auf dem UI-Thread (mit Nachrichtenschleife) angemeldet werden.
        _hook = Win32Windows.SetWinEventHook(Win32Windows.EVENT_SYSTEM_FOREGROUND, Win32Windows.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _hookProc, 0, 0, Win32Windows.WINEVENT_OUTOFCONTEXT | Win32Windows.WINEVENT_SKIPOWNPROCESS);
        _timer = new System.Threading.Timer(_ => Scan(), null, 0, 400);
    }

    /// <summary>Fenster, die gerade komplett abgedeckt werden sollen.</summary>
    public IReadOnlyList<CoverWindow> Covers => _covers;

    public void ApplySettings(StreamerSettings s)
    {
        _settings = s;
        ThreadPool.QueueUserWorkItem(_ => Scan());
    }

    private void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Scan();
            ForegroundChanged?.Invoke();
        });
    }

    private void Scan()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var triggers = _settings.Triggers.ToList();
            var apps = triggers.Where(t => t.Kind == TriggerKind.App).ToList();
            var sites = triggers.Where(t => t.Kind == TriggerKind.Website).ToList();
            var fg = Win32Windows.GetForegroundWindow();
            var keys = new HashSet<string>();
            var covers = new List<CoverWindow>();
            var seenHwnds = new HashSet<IntPtr>();

            Win32Windows.EnumWindows((hwnd, _) =>
            {
                if (!Win32Windows.IsWindowVisible(hwnd) || Win32Windows.IsIconic(hwnd) || Win32Windows.IsCloaked(hwnd)) return true;
                string title = Win32Windows.Title(hwnd);
                if (title.Length == 0) return true;
                Win32Windows.GetWindowThreadProcessId(hwnd, out uint pid);
                var (name, _) = ProcessOf(pid);
                seenHwnds.Add(hwnd);

                foreach (var app in apps.Where(a => ProcessTriggerMatcher.Normalize(a.Match) == name))
                {
                    if (app.CoverWindow) AddCover(covers, hwnd, app.DisplayName);
                }

                if (sites.Count > 0 && Browsers.Contains(name))
                {
                    // Adresse nur beim Vordergrund-Browser auslesen (kostet etwas Zeit), sonst den Titel nehmen.
                    string? url = hwnd == fg ? BrowserUrl(hwnd) : CachedUrl(hwnd);
                    foreach (var site in sites)
                    {
                        if (!WebsiteMatcher.Matches(site.Match, url, title)) continue;
                        if (site.Activates) keys.Add("site:" + WebsiteMatcher.Normalize(site.Match) + "|" + site.DisplayName);
                        if (site.CoverWindow) AddCover(covers, hwnd, site.DisplayName);
                    }
                }
                return true;
            }, IntPtr.Zero);

            _covers = covers.ToArray();
            lock (_urlCache)
                foreach (var gone in _urlCache.Keys.Where(h => !seenHwnds.Contains(h)).ToList()) _urlCache.Remove(gone);

            foreach (var k in _activeKeys.Except(keys)) _controller.SetTrigger(k.Split('|')[0], "", false);
            foreach (var k in keys.Except(_activeKeys)) _controller.SetTrigger(k.Split('|')[0], k.Split('|')[1], true);
            _activeKeys = keys;
        }
        catch (Exception ex) { Log.Write("Fensterprüfung: " + ex.Message); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private static void AddCover(List<CoverWindow> covers, IntPtr hwnd, string label)
    {
        if (Win32Windows.Bounds(hwnd) is { } r && r.Right > r.Left && r.Bottom > r.Top)
            covers.Add(new CoverWindow(Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), label));
    }

    private (string Name, string? Path) ProcessOf(uint pid)
    {
        lock (_procCache)
        {
            if (_procCache.TryGetValue(pid, out var v)) return v;
            var path = Win32Windows.ProcessPath(pid);
            var name = path != null ? ProcessTriggerMatcher.Normalize(path) : "";
            if (_procCache.Count > 2000) _procCache.Clear();
            return _procCache[pid] = (name, path);
        }
    }

    private string? CachedUrl(IntPtr hwnd)
    {
        lock (_urlCache) return _urlCache.TryGetValue(hwnd, out var u) ? u.Url : null;
    }

    /// <summary>Liest die Adressleiste über die Windows-Bedienungshilfen (UI Automation).</summary>
    private string? BrowserUrl(IntPtr hwnd)
    {
        lock (_urlCache)
            if (_urlCache.TryGetValue(hwnd, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMilliseconds(800))
                return c.Url;
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            var edit = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            if (edit?.GetCurrentPattern(ValuePattern.Pattern) is ValuePattern vp)
            {
                var url = vp.Current.Value;
                if (!string.IsNullOrWhiteSpace(url))
                {
                    lock (_urlCache) _urlCache[hwnd] = (url, DateTime.UtcNow);
                    return url;
                }
            }
        }
        catch { /* Browser gibt die Adresse gerade nicht her – dann zählt der Titel */ }
        return CachedUrl(hwnd);
    }

    public void Dispose()
    {
        _timer.Dispose();
        if (_hook != IntPtr.Zero) Win32Windows.UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        _controller.ClearTriggers("site:");
    }
}
