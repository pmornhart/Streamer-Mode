using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json.Nodes;

namespace StreamerMode.App.Services;

/// <summary>
/// Sucht im GitHub-Repo nach einer neueren Version (Releases) und installiert sie.
/// Das Repo ist privat: Der Zugang kommt aus GH_TOKEN/GITHUB_TOKEN, der GitHub-CLI (gh) oder
/// dem Git Credential Manager – du musst nichts eintippen.
/// </summary>
public static class UpdateService
{
    public const string Repo = "pmornhart/Streamer-Mode";
    private const string AssetName = "StreamerMode.exe";

    public static Version Current =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? new Version(v.Major, v.Minor, v.Build) : new Version(1, 0, 0);

    public sealed record Release(Version Version, string Tag, string? AssetUrl, string Notes);

    /// <returns>Neuere Version oder null. Wirft bei Verbindungsproblemen eine verständliche Meldung.</returns>
    public static async Task<Release?> CheckAsync()
    {
        using var http = Client();
        var res = await http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        if ((int)res.StatusCode is 401 or 403 or 404)
            throw new InvalidOperationException(
                "Kein Zugriff auf das GitHub-Repo. Melde dich einmal mit der GitHub-CLI an (gh auth login) " +
                "oder lege einen Lese-Token an: https://github.com/settings/personal-access-tokens/new?name=Morni-Lesen&expires_in=365&contents=read");
        res.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        var tag = json["tag_name"]?.GetValue<string>() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version)) return null;
        var asset = json["assets"]?.AsArray().FirstOrDefault(a => a?["name"]?.GetValue<string>() == AssetName);
        var release = new Release(version, tag, asset?["url"]?.GetValue<string>(), json["body"]?.GetValue<string>() ?? "");
        return version > Current ? release : null;
    }

    /// <summary>Lädt die neue Version, ersetzt die laufende .exe nach dem Beenden und startet neu.</summary>
    public static async Task InstallAsync(Release release, IProgress<double>? progress = null)
    {
        if (release.AssetUrl == null) throw new InvalidOperationException("Im Release fehlt die Datei " + AssetName);
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Pfad der App unbekannt");
        var tmp = Path.Combine(Path.GetTempPath(), "StreamerMode-" + release.Tag + ".exe");

        using (var http = Client())
        {
            http.DefaultRequestHeaders.Accept.Clear();
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
            using var res = await http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead);
            res.EnsureSuccessStatusCode();
            long total = res.Content.Headers.ContentLength ?? 0, done = 0;
            await using var src = await res.Content.ReadAsStreamAsync();
            await using var dst = File.Create(tmp);
            var buf = new byte[81920];
            int n;
            while ((n = await src.ReadAsync(buf)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n));
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        // Kleines Skript: wartet, bis die App zu ist, tauscht die Datei und startet neu.
        var script = Path.Combine(Path.GetTempPath(), "StreamerMode-Update.cmd");
        File.WriteAllText(script, $"""
            @echo off
            set tries=0
            :wait
            timeout /t 1 /nobreak >nul
            move /y "{tmp}" "{exe}" >nul 2>&1
            if errorlevel 1 (
              set /a tries+=1
              if %tries% lss 30 goto wait
              exit /b 1
            )
            start "" "{exe}"
            del "%~f0"
            """);
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false });
        System.Windows.Application.Current.Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
    }

    private static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("StreamerMode/" + Current);
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (FindToken() is { } token)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    /// <summary>Token suchen: Umgebungsvariable → gh auth token → Git Credential Manager. Wird nie gespeichert oder protokolliert.</summary>
    private static string? FindToken()
    {
        foreach (var v in new[] { "GH_TOKEN", "GITHUB_TOKEN" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } t) return t.Trim();

        var fromGh = Run("gh", "auth token", null);
        if (!string.IsNullOrWhiteSpace(fromGh)) return fromGh.Trim();

        var cred = Run("git", "credential fill", "protocol=https\nhost=github.com\n\n");
        var line = cred?.Split('\n').FirstOrDefault(l => l.StartsWith("password=", StringComparison.Ordinal));
        return line?["password=".Length..].Trim() is { Length: > 0 } pw ? pw : null;
    }

    private static string? Run(string file, string args, string? input)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input != null,
                UseShellExecute = false, CreateNoWindow = true,
            };
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
            psi.Environment["GCM_INTERACTIVE"] = "never";
            using var p = Process.Start(psi);
            if (p == null) return null;
            if (input != null) { p.StandardInput.Write(input); p.StandardInput.Close(); }
            var output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } return null; }
            return p.ExitCode == 0 ? output : null;
        }
        catch { return null; }
    }
}
