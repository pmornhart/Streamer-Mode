using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerMode.Core.Activation;
using Drawing = System.Drawing;

namespace StreamerMode.App.Services;

/// <summary>Eine installierte oder laufende App für die Auswahl-Liste.</summary>
public sealed record InstalledApp(string Name, string ProcessName, string ExePath);

/// <summary>Sucht installierte Apps (Startmenü) und laufende Programme, mit Icons.</summary>
public static class AppCatalog
{
    private static readonly string[] Skip =
    {
        "uninstall", "deinstall", "entfernen", "readme", "help", "hilfe", "setup", "update", "updater", "crash", "report",
    };

    /// <summary>Langsam (liest Verknüpfungen) – im Hintergrund aufrufen.</summary>
    public static List<InstalledApp> Load()
    {
        var apps = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                     Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                 })
        {
            if (!Directory.Exists(folder)) continue;
            dynamic? shell = null;
            try { shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!); } catch { }
            if (shell == null) break;
            foreach (var lnk in SafeFiles(folder, "*.lnk"))
            {
                try
                {
                    string target = shell.CreateShortcut(lnk).TargetPath;
                    if (string.IsNullOrEmpty(target) || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target)) continue;
                    string name = Path.GetFileNameWithoutExtension(lnk);
                    if (Skip.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase))) continue;
                    string proc = ProcessTriggerMatcher.Normalize(target);
                    apps.TryAdd(proc, new InstalledApp(name, proc, target));
                }
                catch { /* kaputte Verknüpfung */ }
            }
        }

        // Laufende Programme mit Fenster (findet auch Store-Apps wie das neue Outlook)
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero || string.IsNullOrEmpty(p.MainWindowTitle)) continue;
                    var path = Native.Win32Windows.ProcessPath((uint)p.Id);
                    if (path == null) continue;
                    var proc = ProcessTriggerMatcher.Normalize(path);
                    if (proc is "explorer" or "applicationframehost" or "streamermode" or "textinputhost") continue;
                    string name = FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 } d ? d : p.ProcessName;
                    apps.TryAdd(proc, new InstalledApp(name, proc, path));
                }
                catch { /* Zugriff verweigert */ }
            }
        }
        return apps.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IEnumerable<string> SafeFiles(string root, string pattern)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] files = Array.Empty<string>(), dirs = Array.Empty<string>();
            try { files = Directory.GetFiles(dir, pattern); dirs = Directory.GetDirectories(dir); } catch { }
            foreach (var f in files) yield return f;
            foreach (var d in dirs) stack.Push(d);
        }
    }
}

/// <summary>Icons für Apps (aus der .exe) und Websites (favicon der Seite, sonst ein Buchstabe).</summary>
public static class IconCache
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };

    public static ImageSource ForApp(string? exePath, string name)
    {
        if (!string.IsNullOrEmpty(exePath) && Cache.TryGetValue(exePath, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                using var icon = Drawing.Icon.ExtractAssociatedIcon(exePath);
                if (icon != null)
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    img = src;
                }
            }
        }
        catch { }
        img ??= Letter(name);
        if (!string.IsNullOrEmpty(exePath)) Cache[exePath] = img;
        return img;
    }

    /// <summary>Holt das Website-Icon direkt von der Seite (einmal, danach aus dem Speicher). Bis dahin ein Buchstabe.</summary>
    public static async Task<ImageSource> ForWebsiteAsync(string rule, string name)
    {
        var host = Core.Detection.WebsiteMatcher.HostOf(rule);
        if (host == null || !host.Contains('.')) return Letter(name);
        if (Cache.TryGetValue("web:" + host, out var cached)) return cached;

        var file = Path.Combine(SettingsStore.Folder, "icons", host + ".png");
        try
        {
            byte[]? bytes = File.Exists(file) ? await File.ReadAllBytesAsync(file) : null;
            if (bytes == null)
            {
                foreach (var url in new[] { $"https://{host}/favicon.ico", $"https://{host}/apple-touch-icon.png" })
                {
                    try
                    {
                        var res = await Http.GetAsync(url);
                        if (!res.IsSuccessStatusCode) continue;
                        bytes = await res.Content.ReadAsByteArrayAsync();
                        if (bytes.Length > 0) break;
                    }
                    catch { }
                }
                if (bytes is { Length: > 0 })
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    await File.WriteAllBytesAsync(file, bytes);
                }
            }
            if (bytes is { Length: > 0 })
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.DecodePixelWidth = 64;
                bmp.EndInit();
                bmp.Freeze();
                return Cache["web:" + host] = bmp;
            }
        }
        catch { /* kein Icon – Buchstabe nehmen */ }
        return Cache["web:" + host] = Letter(name);
    }

    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x8B, 0x5C, 0xF6), Color.FromRgb(0x10, 0xB9, 0x81),
        Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xEC, 0x48, 0x99), Color.FromRgb(0x06, 0xB6, 0xD4),
    };

    /// <summary>Runder Farbkreis mit Anfangsbuchstaben.</summary>
    public static ImageSource Letter(string name)
    {
        var key = "letter:" + name;
        if (Cache.TryGetValue(key, out var c)) return c;
        string ch = string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[0].ToString().ToUpperInvariant();
        var color = Palette[Math.Abs(name.GetHashCode()) % Palette.Length];
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null, new Rect(0, 0, 64, 64), 16, 16);
            var text = new FormattedText(ch, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                34, Brushes.White, 1.0);
            dc.DrawText(text, new Point((64 - text.Width) / 2, (64 - text.Height) / 2));
        }
        var bmp = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return Cache[key] = bmp;
    }
}
