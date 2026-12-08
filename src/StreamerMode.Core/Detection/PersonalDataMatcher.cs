using System.Text;
using System.Text.RegularExpressions;
using StreamerMode.Core.Settings;

namespace StreamerMode.Core.Detection;

/// <summary>
/// Findet die Daten, die du selbst eingetragen hast (Name, Nummer, E-Mail, Adresse …) – auch wenn sie gerade
/// erst getippt werden, anders geschrieben sind (+49 statt 0) oder die Texterkennung sich um einen Buchstaben vertut.
/// </summary>
public sealed class PersonalDataMatcher
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(150);
    private static readonly Regex TokenRx = new(@"[\p{L}\p{N}@][\p{L}\p{N}@._+\-']*", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex DigitRunRx = new(@"\+?\d(?:[\s/().\-]{0,2}\d)+", RegexOptions.CultureInvariant, Timeout);

    /// <summary>Einzelne Wörter/Werte, die als ganzes Wort (oder per Tipp-Anfang) gesucht werden.</summary>
    private readonly List<(string Norm, bool Typing)> _words = new();
    /// <summary>Mehrteilige Begriffe („Philip Mornhart“, „Musterstraße 12“).</summary>
    private readonly List<Regex> _phrases = new();
    /// <summary>Telefonnummern als reine Ziffern, in allen Schreibweisen (0170…, 49170…).</summary>
    private readonly List<string> _phones = new();

    public bool IsEmpty => _words.Count == 0 && _phrases.Count == 0 && _phones.Count == 0;

    public PersonalDataMatcher(PersonalData? data)
    {
        if (data == null) return;
        foreach (var n in Clean(data.Names)) { AddPhrase(n); AddWords(n, 3); }
        foreach (var u in Clean(data.Usernames)) { AddWord(u.TrimStart('@')); AddWords(u, 3); }
        foreach (var e in Clean(data.Emails))
        {
            AddWord(e);
            var local = e.Split('@')[0];
            if (local.Length >= 4) AddWord(local);
        }
        foreach (var p in Clean(data.Phones)) AddPhone(p);
        foreach (var a in Clean(data.Addresses)) { AddPhrase(a); AddWords(a, 4); }
        foreach (var pl in Clean(data.Places))
        {
            AddPhrase(pl);
            AddWords(pl, 4);
            foreach (Match m in Regex.Matches(pl, @"\b\d{4,5}\b")) _words.Add((m.Value, false));
        }
        foreach (var o in Clean(data.Other))
        {
            if (o.Contains(' ')) AddPhrase(o);
            else AddWord(o);
        }
    }

    private static IEnumerable<string> Clean(IEnumerable<string>? list) =>
        (list ?? Enumerable.Empty<string>()).Select(x => x.Trim()).Where(x => x.Length >= 2);

    private void AddWord(string w)
    {
        var n = Norm(w);
        if (n.Length >= 2 && !_words.Any(x => x.Norm == n)) _words.Add((n, !n.All(char.IsDigit)));
    }

    private void AddWords(string text, int minLen)
    {
        foreach (var part in Regex.Split(text, @"[\s,;/]+"))
        {
            var p = part.Trim('.', ',', '-', '(', ')');
            if (p.Length >= minLen && p.Any(char.IsLetter)) AddWord(p);
        }
    }

    private void AddPhrase(string phrase)
    {
        var parts = Regex.Split(phrase.Trim(), @"[\s\-]+").Where(p => p.Length > 0).Select(Regex.Escape).ToList();
        if (parts.Count < 2) { AddWord(phrase); return; }
        _phrases.Add(new Regex(string.Join(@"[\s\-.,]*", parts), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout));
    }

    private void AddPhone(string phone)
    {
        var d = new string(phone.Where(char.IsDigit).ToArray());
        if (d.Length < 5) return;
        var variants = new HashSet<string> { d };
        bool plus = phone.TrimStart().StartsWith('+');
        if (d.StartsWith("00") && d.Length > 4) variants.Add("0" + d[4..]);            // 0049170… → 0170…
        if (plus && d.Length > 3) variants.Add("0" + d[2..]);                          // +49170… → 0170…
        if (d.StartsWith('0') && !d.StartsWith("00")) { variants.Add("49" + d[1..]); variants.Add("0049" + d[1..]); }
        if (plus) variants.Add("00" + d);
        _phones.AddRange(variants.Where(v => !_phones.Contains(v)));
    }

    public IEnumerable<TextMatch> Find(string text)
    {
        if (IsEmpty || string.IsNullOrWhiteSpace(text)) yield break;
        var results = new List<TextMatch>();
        try
        {
            foreach (var rx in _phrases)
                foreach (Match m in rx.Matches(text)) results.Add(new TextMatch(m.Index, m.Length, SensitiveCategory.CustomTerm));

            if (_words.Count > 0)
            {
                var tokens = TokenRx.Matches(text);
                for (int i = 0; i < tokens.Count; i++)
                {
                    var m = tokens[i];
                    var raw = m.Value.TrimEnd('.', '-', '\'', '_');
                    if (raw.Length < 2) continue;
                    // Getippt wird am Ende einer Zeile: nur dort zählt ein Wortanfang schon als Treffer
                    bool last = i == tokens.Count - 1;
                    if (WordMatches(Norm(raw), last)) results.Add(new TextMatch(m.Index, raw.Length, SensitiveCategory.CustomTerm));
                }
            }

            if (_phones.Count > 0)
            {
                foreach (Match m in DigitRunRx.Matches(text))
                {
                    var d = new string(m.Value.Where(char.IsDigit).ToArray());
                    if (PhoneMatches(d)) results.Add(new TextMatch(m.Index, m.Length, SensitiveCategory.CustomTerm));
                }
            }
        }
        catch (RegexMatchTimeoutException) { }
        foreach (var r in results) yield return r;
    }

    private bool WordMatches(string token, bool mayBeTyping)
    {
        foreach (var (w, typing) in _words)
        {
            if (token == w) return true;
            if (!typing) continue;
            // Wird gerade getippt: „Mornh“ ist der Anfang von „mornhart“
            if (mayBeTyping && token.Length >= 4 && token.Length * 2 >= w.Length && w.StartsWith(token, StringComparison.Ordinal)) return true;
            // Steckt drin: „pmornhart@gmail.com“ enthält „mornhart“
            if (w.Length >= 5 && token.Contains(w, StringComparison.Ordinal)) return true;
            // Texterkennung hat sich um einen Buchstaben vertan
            if (w.Length >= 6 && Math.Abs(token.Length - w.Length) <= 1 && Distance(token, w) <= 1) return true;
        }
        return false;
    }

    private bool PhoneMatches(string digits)
    {
        if (digits.Length < 5) return false;
        foreach (var p in _phones)
        {
            if (digits.Contains(p, StringComparison.Ordinal)) return true;              // ganze Nummer
            if (p.StartsWith(digits, StringComparison.Ordinal)) return true;             // wird gerade getippt
            if (digits.Length >= 7 && p.Contains(digits, StringComparison.Ordinal)) return true; // Teil davon
        }
        return false;
    }

    /// <summary>Kleinbuchstaben, ß → ss, und Zeichen, die die Texterkennung gern verwechselt, gleich behandeln.</summary>
    public static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant())
        {
            switch (ch)
            {
                case 'ß': sb.Append("ss"); break;
                case 'ı' or 'í' or 'ì' or '|' or 'i': sb.Append('l'); break;
                default: sb.Append(ch); break;
            }
        }
        // „rn“ liest die Texterkennung oft als „m“ und umgekehrt
        return sb.ToString().Replace("rn", "m");
    }

    private static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
