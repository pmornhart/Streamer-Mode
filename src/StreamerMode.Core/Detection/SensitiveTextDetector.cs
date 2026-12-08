using System.Text.RegularExpressions;

namespace StreamerMode.Core.Detection;

/// <summary>
/// Findet sensible Daten in einer Textzeile: E-Mails, Telefonnummern, IBANs,
/// Kreditkarten, Adressen, Schlüssel/Tokens und eigene Begriffe.
/// Die Muster sind absichtlich eher großzügig: lieber einmal zu viel schwärzen als einmal zu wenig.
/// </summary>
public sealed class SensitiveTextDetector
{
    private const RegexOptions Opts = RegexOptions.Compiled | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    private static readonly Regex EmailRx = new(
        @"[A-Za-z0-9._%+\-]+\s?@\s?[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}",
        Opts, Timeout);

    private static readonly Regex[] PhoneRxs =
    {
        // International: +49 151 23456789, 0049 (0)30 1234567, +1 555-123-4567
        new(@"(?<![\w+])(?:\+|00)\d{1,3}[\s./\-]?(?:\(0\)\s?)?\(?\d{1,5}\)?(?:[\s./\-]?\d{2,}){1,5}", Opts, Timeout),
        // National: 0151 23456789, 030/1234567, 089-123 456 78, (030) 1234567
        new(@"(?<![\w+.,/])\(?0\d{2,5}\)?[\s./\-]?\d{3,}(?:[\s./\-]?\d{2,}){0,3}(?![\w.,]\d)", Opts, Timeout),
        // US-Format: (555) 123-4567
        new(@"\(\d{3}\)\s?\d{3}[\s\-]\d{4}", Opts, Timeout),
    };

    private static readonly Regex IbanRx = new(
        @"\b[A-Z]{2}\d{2}(?:\s?[A-Z0-9]{4}){2,7}(?:\s?[A-Z0-9]{1,3})?\b", Opts, Timeout);

    private static readonly Regex CardRx = new(
        @"(?<!\d)(?:\d[ \-]?){12,18}\d(?!\d)", Opts, Timeout);

    private static readonly Regex Ipv4Rx = new(
        @"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?::\d{1,5})?(?![\d.]\d)",
        Opts, Timeout);

    private static readonly Regex Ipv6Rx = new(
        @"(?<![0-9A-Fa-f:])(?:[0-9A-Fa-f]{1,4}:){4,7}[0-9A-Fa-f]{1,4}(?![0-9A-Fa-f:])", Opts, Timeout);

    private static readonly Regex[] StreetRxs =
    {
        // Musterstraße 12a, Hauptstr. 5, Lindenweg 3-5, Am Marktplatz 7
        new(@"(?:\b[A-ZÄÖÜ][\wäöüß\-]*\s){0,2}[A-ZÄÖÜ][\wäöüß\-]*(?:stra(?:ß|ss)e|str\.|weg|gasse|allee|platz|ring|damm|ufer|chaussee|steig|pfad|stieg|markt|hof|berg|graben|kamp)\s+\d{1,4}\s?[a-zA-Z]?(?:\s?[-/]\s?\d{1,4}[a-zA-Z]?)?\b",
            Opts | RegexOptions.IgnoreCase, Timeout),
        // Straße als eigenes Wort: Berliner Straße 10
        new(@"(?:\b[A-ZÄÖÜ][\wäöüß\-]+\s){1,3}(?:Stra(?:ß|ss)e|Str\.|Weg|Gasse|Allee|Platz|Ring|Damm|Ufer)\s+\d{1,4}\s?[a-zA-Z]?\b",
            Opts, Timeout),
        // Englisch: 221B Baker Street, 1600 Pennsylvania Ave.
        new(@"\b\d{1,5}[A-Za-z]?\s(?:[A-Z][a-z]+\s){1,3}(?:Street|St\.?|Avenue|Ave\.?|Road|Rd\.?|Lane|Ln\.?|Boulevard|Blvd\.?|Drive|Dr\.?|Court|Ct\.?|Way)\b",
            Opts, Timeout),
    };

    private static readonly Regex PostalCityRx = new(
        @"(?<![\d\-])(?:(?:D|DE)-)?\d{5}\s+[A-ZÄÖÜ][a-zäöüß]+(?:(?:\s|-)(?:a\.|am|an|im|in|bei|ob|der|d\.|[A-ZÄÖÜ][a-zäöüß.]+)){0,3}|(?:A|AT|CH)-\d{4}\s+[A-ZÄÖÜ][a-zäöüß]+",
        Opts, Timeout);

    private static readonly Regex[] SecretRxs =
    {
        new(@"\bsk-[A-Za-z0-9_\-]{16,}", Opts, Timeout),                       // OpenAI / Anthropic u. a.
        new(@"\bgh[pousr]_[A-Za-z0-9]{20,}|\bgithub_pat_[A-Za-z0-9_]{20,}", Opts, Timeout),
        new(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", Opts, Timeout),                  // AWS
        new(@"\bxox[abprs]-[A-Za-z0-9\-]{10,}", Opts, Timeout),                // Slack
        new(@"\bAIza[0-9A-Za-z_\-]{30,}", Opts, Timeout),                     // Google
        new(@"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}", Opts, Timeout), // JWT
        new(@"\blive_\d{6,}_[A-Za-z0-9]{16,}", Opts, Timeout),                // Twitch-Streamkey
        new(@"\b[a-z0-9]{4}(?:-[a-z0-9]{4}){4}\b", Opts, Timeout),            // YouTube-Streamkey
        new(@"\b[MNO][A-Za-z\d_\-]{23,}\.[\w\-]{6}\.[\w\-]{27,}", Opts, Timeout), // Discord-Token
        new(@"-----BEGIN [A-Z ]*PRIVATE KEY-----.*", Opts, Timeout),
        new(@"[?&](?:token|key|apikey|api_key|access_token|auth|password|passwd|pwd|secret|sig|signature|code)=[^\s&]+",
            Opts | RegexOptions.IgnoreCase, Timeout),
        // Lange zufällig aussehende Zeichenketten (Schlüssel, Hashes, Passwörter)
        new(@"(?<![\w/.\-])(?=[A-Za-z0-9_\-+/=]{24,}(?![\w/.\-]))(?=[^\s]*\d)(?=[^\s]*[a-z])(?=[^\s]*[A-Z])[A-Za-z0-9_\-+/=]{24,}", Opts, Timeout),
    };

    // Beschriftungen, hinter denen ein einzelnes Wort steht (Passwörter haben meist keine Leerzeichen).
    private static readonly Regex LabeledTokenRx = new(
        @"(?:^|[\s(\[|\-])(?:passwort|password|passwd|kennwort|pw|pin|tan|puk|passcode|code|token|api[\s\-_]?key|secret|geheimnis|schlüssel|stream[\s\-]?key|streamschlüssel|server[\s\-]?key|benutzername|username|login|kundennummer|ausweisnummer|ausweis-?nr\.?|steuer-?id|steuernummer|sozialversicherungsnummer|sv-?nummer)\s*[:=]\s*(?<v>\S+)",
        Opts | RegexOptions.IgnoreCase, Timeout);

    // Beschriftungen, hinter denen der Rest der Zeile sensibel ist (Adresse, Telefon mit Leerzeichen …).
    private static readonly Regex LabeledLineRx = new(
        @"(?:^|[\s(\[|\-])(?:telefon|telefonnr\.?|tel\.?|handy|mobil|mobile|phone|fax|adresse|anschrift|address|wohnort|geburtsdatum|geb\.|geboren|date of birth|dob|iban|bic|kontonummer|konto)\s*[:=]\s*(?<v>\S.*?)\s*$",
        Opts | RegexOptions.IgnoreCase, Timeout);

    private readonly HashSet<SensitiveCategory> _enabled;
    private readonly PersonalDataMatcher _personal;

    /// <param name="personal">Deine eigenen Daten – werden immer gesucht, unabhängig von den Schaltern.</param>
    public SensitiveTextDetector(IEnumerable<SensitiveCategory>? enabled = null, Settings.PersonalData? personal = null)
    {
        _enabled = new HashSet<SensitiveCategory>(enabled ?? Enum.GetValues<SensitiveCategory>());
        _personal = new PersonalDataMatcher(personal);
    }

    /// <summary>Kurzform für Tests und Altdaten: Begriffe landen unter „Sonstiges“.</summary>
    public SensitiveTextDetector(IEnumerable<string> customTerms, IEnumerable<SensitiveCategory>? enabled = null)
        : this(enabled, new Settings.PersonalData { Other = customTerms.ToList() }) { }

    public bool IsEnabled(SensitiveCategory c) => _enabled.Contains(c);

    public IReadOnlyList<TextMatch> Detect(string text)
    {
        var found = new List<TextMatch>();
        if (string.IsNullOrWhiteSpace(text)) return found;

        void AddAll(Regex rx, SensitiveCategory cat, Func<Match, bool>? accept = null, string group = "")
        {
            try
            {
                foreach (Match m in rx.Matches(text))
                {
                    if (accept != null && !accept(m)) continue;
                    var g = group.Length > 0 ? m.Groups[group] : (Group)m;
                    if (g.Success && g.Length > 0) found.Add(new TextMatch(g.Index, g.Length, cat));
                }
            }
            catch (RegexMatchTimeoutException) { /* eine lange Zeile darf die Erkennung nicht blockieren */ }
        }

        // Die Texterkennung liest Ziffern gern als Buchstaben („4111 IIII“). Für Nummern eine Fassung mit
        // zurückverwandelten Ziffern prüfen – gleiche Länge, die Positionen bleiben gültig.
        var original = text;
        var digits = OcrDigits(text);

        if (IsEnabled(SensitiveCategory.Email)) AddAll(EmailRx, SensitiveCategory.Email);
        text = digits;
        if (IsEnabled(SensitiveCategory.Phone))
            foreach (var rx in PhoneRxs)
                AddAll(rx, SensitiveCategory.Phone, m => DigitCount(m.Value) is >= 7 and <= 16 && !LooksLikeDate(m.Value));
        text = original;
        if (IsEnabled(SensitiveCategory.Iban)) AddAll(IbanRx, SensitiveCategory.Iban, m => LooksLikeIban(m.Value));
        text = digits;
        if (IsEnabled(SensitiveCategory.CreditCard)) AddAll(CardRx, SensitiveCategory.CreditCard, m => PassesLuhn(m.Value));
        if (IsEnabled(SensitiveCategory.IpAddress))
        {
            AddAll(Ipv4Rx, SensitiveCategory.IpAddress);
            AddAll(Ipv6Rx, SensitiveCategory.IpAddress);
        }
        text = original;
        if (IsEnabled(SensitiveCategory.StreetAddress))
            foreach (var rx in StreetRxs) AddAll(rx, SensitiveCategory.StreetAddress);
        if (IsEnabled(SensitiveCategory.PostalCodeCity)) AddAll(PostalCityRx, SensitiveCategory.PostalCodeCity);
        if (IsEnabled(SensitiveCategory.Secret))
            foreach (var rx in SecretRxs) AddAll(rx, SensitiveCategory.Secret);
        if (IsEnabled(SensitiveCategory.LabeledValue))
        {
            AddAll(LabeledTokenRx, SensitiveCategory.LabeledValue, group: "v");
            AddAll(LabeledLineRx, SensitiveCategory.LabeledValue, group: "v");
        }
        found.AddRange(_personal.Find(text));
        if (!ReferenceEquals(digits, text)) found.AddRange(_personal.Find(digits).Where(m => !found.Contains(m)));

        return found;
    }

    private static readonly Regex DigitLikeTokenRx = new(@"(?<![\p{L}\d])[\dIl|Oo]{2,}(?![\p{L}\d])", Opts, Timeout);

    /// <summary>„4111 IIII l1l1“ → „4111 1111 1111“: nur Wörter, die ganz aus Ziffern und ziffernähnlichen Zeichen bestehen.</summary>
    public static string OcrDigits(string text)
    {
        if (!text.Any(char.IsDigit)) return text;
        return DigitLikeTokenRx.Replace(text, m =>
        {
            var v = m.Value;
            // Reine Buchstabenwörter („Ill“, „Oo“) nur ändern, wenn daneben Ziffern stehen
            if (!v.Any(char.IsDigit))
            {
                int before = m.Index - 2, after = m.Index + m.Length + 1;
                bool near = (before >= 0 && char.IsDigit(text[before])) || (after < text.Length && char.IsDigit(text[after]));
                if (!near) return v;
            }
            return new string(v.Select(c => c switch { 'I' or 'l' or '|' => '1', 'O' or 'o' => '0', _ => c }).ToArray());
        });
    }

    private static int DigitCount(string s) => s.Count(char.IsDigit);

    private static bool LooksLikeDate(string s) =>
        Regex.IsMatch(s, @"^\s*\d{1,2}[./]\d{1,2}[./]\d{2,4}\s*$");

    public static bool PassesLuhn(string s)
    {
        var digits = s.Where(char.IsDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19) return false;
        int sum = 0;
        bool dbl = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i];
            if (dbl) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
            dbl = !dbl;
        }
        return sum % 10 == 0;
    }

    public static bool LooksLikeIban(string s)
    {
        var compact = new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (compact.Length < 15 || compact.Length > 34) return false;
        // Deutsches Format auch ohne gültige Prüfsumme schwärzen (Texterkennung verliest sich gern).
        if (Regex.IsMatch(compact, @"^DE\d{20}$")) return true;
        var rearranged = compact[4..] + compact[..4];
        int mod = 0;
        foreach (char c in rearranged)
        {
            if (char.IsDigit(c)) mod = (mod * 10 + (c - '0')) % 97;
            else if (c is >= 'A' and <= 'Z')
            {
                int v = c - 'A' + 10;
                mod = (mod * 100 + v) % 97;
            }
            else return false;
        }
        return mod == 1;
    }
}
