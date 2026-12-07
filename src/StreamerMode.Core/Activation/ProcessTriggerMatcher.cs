namespace StreamerMode.Core.Activation;

/// <summary>Prüft, welche der eingestellten Programme laufen.</summary>
public static class ProcessTriggerMatcher
{
    /// <summary>„Outlook.EXE“, „outlook“ und „C:\…\OUTLOOK.exe“ werden alle zu „outlook“.</summary>
    public static string Normalize(string name)
    {
        var n = name.Trim().Trim('"');
        int slash = Math.Max(n.LastIndexOf('\\'), n.LastIndexOf('/'));
        if (slash >= 0) n = n[(slash + 1)..];
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.ToLowerInvariant();
    }

    /// <returns>Die konfigurierten Einträge (normalisiert), die unter den laufenden Prozessen sind.</returns>
    public static IReadOnlyList<string> Match(IEnumerable<string> configured, IEnumerable<string> runningProcessNames)
    {
        var running = new HashSet<string>(runningProcessNames.Select(Normalize));
        return configured.Select(Normalize).Where(n => n.Length > 0 && running.Contains(n)).Distinct().ToList();
    }
}
