namespace StreamerMode.Core.Detection;

/// <summary>Prüft, ob eine Website-Regel zu einer Browser-Adresse oder einem Fenstertitel passt.</summary>
public static class WebsiteMatcher
{
    /// <summary>„https://www.PayPal.com/de/home“ → „paypal.com/de/home“.</summary>
    public static string Normalize(string rule)
    {
        var r = rule.Trim().ToLowerInvariant();
        foreach (var p in new[] { "https://", "http://" })
            if (r.StartsWith(p, StringComparison.Ordinal)) r = r[p.Length..];
        if (r.StartsWith("www.", StringComparison.Ordinal)) r = r[4..];
        return r.TrimEnd('/');
    }

    /// <summary>Holt den Hostnamen aus einer Adresse, wie sie in der Adressleiste steht.</summary>
    public static string? HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = Normalize(url);
        int cut = u.IndexOfAny(new[] { '/', '?', '#', ':' });
        return cut >= 0 ? u[..cut] : u;
    }

    /// <param name="rule">z. B. „paypal.com“, „mail.google.com“ oder ein Wort wie „Online-Banking“.</param>
    public static bool Matches(string rule, string? url, string? title)
    {
        var r = Normalize(rule);
        if (r.Length == 0) return false;
        bool looksLikeDomain = r.Contains('.') && !r.Contains(' ');
        if (looksLikeDomain && url != null)
        {
            var u = Normalize(url);
            var host = HostOf(url) ?? "";
            int slash = r.IndexOf('/');
            var ruleHost = slash >= 0 ? r[..slash] : r;
            bool hostOk = host == ruleHost || host.EndsWith("." + ruleHost, StringComparison.Ordinal);
            if (hostOk && (slash < 0 || u.StartsWith(host + r[slash..], StringComparison.Ordinal))) return true;
        }
        // Titel nur, wenn die Adresse unbekannt ist (oder die Regel ein Wort ist), sonst schwärzt „google“ jede Google-Seite.
        if (title != null && (url == null || !looksLikeDomain))
        {
            // Im Titel steht meist der Seitenname („PayPal“, „Gmail“), nicht die Adresse.
            var word = looksLikeDomain ? SiteName(r) : r;
            if (word.Length >= 3 && title.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>„mail.google.com“ → „google“, „paypal.com“ → „paypal“.</summary>
    public static string SiteName(string domain)
    {
        var host = domain.Split('/')[0];
        var parts = host.Split('.');
        return parts.Length >= 2 ? parts[^2] : host;
    }
}
