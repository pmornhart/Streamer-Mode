namespace StreamerMode.Core.Activation;

/// <summary>Ein Streaming-Programm, an dem Streamer Mode sich selbst einschalten kann.</summary>
public sealed record StreamingApp(string Id, string Name, IReadOnlyList<string> Processes);

/// <summary>
/// Bekannte Streaming-Programme außer OBS (OBS hat eine eigene Anbindung).
/// Diese Programme bieten keine offene Schnittstelle zum Live-Status, darum gilt: offen = Modus an.
/// </summary>
public static class StreamingApps
{
    public static readonly IReadOnlyList<StreamingApp> All = new[]
    {
        new StreamingApp("meld", "Meld Studio", new[] { "meldstudio", "meld studio" }),
        new StreamingApp("streamlabs", "Streamlabs Desktop", new[] { "streamlabs obs", "streamlabs desktop", "streamlabs" }),
        new StreamingApp("xsplit", "XSplit Broadcaster", new[] { "xsplit.core", "xsplit broadcaster", "xsplit" }),
        new StreamingApp("twitchstudio", "Twitch Studio", new[] { "twitchstudio", "twitch studio" }),
        new StreamingApp("prism", "PRISM Live Studio", new[] { "prismlivestudio", "prism live studio" }),
        new StreamingApp("vmix", "vMix", new[] { "vmix64", "vmix" }),
        new StreamingApp("nvidia", "NVIDIA Broadcast / ShadowPlay-Aufnahme", new[] { "nvidia share" }),
    };

    /// <summary>Standard: alle eingeschaltet – wer so ein Programm öffnet, will meist streamen.</summary>
    public static List<string> DefaultIds() => All.Where(a => a.Id != "nvidia").Select(a => a.Id).ToList();

    /// <returns>Die eingeschalteten Programme, die gerade laufen (Prozessnamen wie bei <see cref="ProcessTriggerMatcher.Normalize"/>).</returns>
    public static IReadOnlyList<StreamingApp> Running(IEnumerable<string> enabledIds, ISet<string> runningNormalized)
    {
        var enabled = new HashSet<string>(enabledIds, StringComparer.OrdinalIgnoreCase);
        return All.Where(a => enabled.Contains(a.Id) && a.Processes.Any(p => runningNormalized.Contains(ProcessTriggerMatcher.Normalize(p)))).ToList();
    }
}
