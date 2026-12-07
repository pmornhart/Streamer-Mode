using StreamerMode.Core.Detection;
using Xunit;

namespace StreamerMode.Tests;

public class DetectorTests
{
    private static readonly SensitiveTextDetector All = new(customTerms: new[] { "Max Mustermann", "xXGamerXx" });

    private static List<string> Found(string text, SensitiveCategory? cat = null) =>
        All.Detect(text).Where(m => cat == null || m.Category == cat)
            .Select(m => text.Substring(m.Start, m.Length)).ToList();

    [Theory]
    [InlineData("Schreib mir an max.mustermann@gmail.com bitte", "max.mustermann@gmail.com")]
    [InlineData("Von: info@firma-beispiel.de", "info@firma-beispiel.de")]
    [InlineData("OCR-Fehler: anna @ web.de", "anna @ web.de")]
    public void Emails(string text, string expected) =>
        Assert.Contains(expected, Found(text, SensitiveCategory.Email));

    [Theory]
    [InlineData("Ruf an: +49 151 23456789", "+49 151 23456789")]
    [InlineData("Tel 0151 23456789", "0151 23456789")]
    [InlineData("Büro 030/1234567", "030/1234567")]
    [InlineData("0049 (0)89 123 456 78 ist die Nummer", "0049 (0)89 123 456 78")]
    [InlineData("Call (555) 123-4567 now", "(555) 123-4567")]
    [InlineData("+1 555-123-4567", "+1 555-123-4567")]
    public void Phones(string text, string expected) =>
        Assert.Contains(expected, Found(text, SensitiveCategory.Phone));

    [Theory]
    [InlineData("Datum 01.12.2026")]
    [InlineData("Version 1.0.25 Build 0815")]
    [InlineData("Preis 012,50 €")]
    [InlineData("Um 14:30 Uhr")]
    public void NoPhoneFalsePositives(string text) =>
        Assert.Empty(Found(text, SensitiveCategory.Phone));

    [Fact]
    public void Iban() =>
        Assert.Contains("DE89 3704 0044 0532 0130 00", Found("IBAN DE89 3704 0044 0532 0130 00 BIC", SensitiveCategory.Iban));

    [Fact]
    public void CreditCardWithLuhn()
    {
        Assert.Contains("4111 1111 1111 1111", Found("Karte 4111 1111 1111 1111", SensitiveCategory.CreditCard));
        Assert.Empty(Found("Bestellnr 4111 1111 1111 1112", SensitiveCategory.CreditCard));
    }

    [Theory]
    [InlineData("Server 192.168.178.20 läuft", "192.168.178.20")]
    [InlineData("Verbinde zu 85.10.4.200:25565", "85.10.4.200:25565")]
    public void Ip(string text, string expected) =>
        Assert.Contains(expected, Found(text, SensitiveCategory.IpAddress));

    [Fact]
    public void NoIpForVersions() => Assert.Empty(Found("Version 1.2.3", SensitiveCategory.IpAddress));

    [Theory]
    [InlineData("Ich wohne in der Musterstraße 12a", "Musterstraße 12a")]
    [InlineData("Hauptstr. 5", "Hauptstr. 5")]
    [InlineData("Berliner Straße 10, 2. OG", "Berliner Straße 10")]
    [InlineData("221B Baker Street London", "221B Baker Street")]
    public void Streets(string text, string expected) =>
        Assert.Contains(Found(text, SensitiveCategory.StreetAddress), f => f.Contains(expected));

    [Theory]
    [InlineData("10115 Berlin", "10115 Berlin")]
    [InlineData("60311 Frankfurt am Main", "60311 Frankfurt am Main")]
    [InlineData("A-1010 Wien", "A-1010 Wien")]
    public void PostalCity(string text, string expected) =>
        Assert.Contains(expected, Found(text, SensitiveCategory.PostalCodeCity));

    [Theory]
    [InlineData("Key: sk-ant-api03-abcdefghijklmnopqrstuv")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("AKIAIOSFODNN7EXAMPLE")]
    [InlineData("live_123456789_AbCdEfGhIjKlMnOpQrStUv")]
    [InlineData("abcd-efgh-ijkl-mnop-qrst")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U")]
    [InlineData("https://example.com/cb?access_token=abc123&x=1")]
    [InlineData("Q3VyaW91c2x5IHJhbmRvbTk4Nz12TOKEN")]
    public void Secrets(string text) => Assert.NotEmpty(Found(text, SensitiveCategory.Secret));

    [Theory]
    [InlineData("Passwort: Sommer2026!", "Sommer2026!")]
    [InlineData("WLAN-Passwort = geheim123", "geheim123")]
    [InlineData("PIN: 1234", "1234")]
    [InlineData("Stream Key: abc", "abc")]
    [InlineData("Passwort: geheim  und dann Text", "geheim")]
    [InlineData("Adresse: Am Feld 3, Dorf", "Am Feld 3, Dorf")]
    public void LabeledValues(string text, string expected) =>
        Assert.Contains(expected, Found(text, SensitiveCategory.LabeledValue));

    [Theory]
    [InlineData("Hallo Max Mustermann!", "Max Mustermann")]
    [InlineData("max  mustermann", "max  mustermann")]
    [InlineData("Login als XXGAMERXX", "XXGAMERXX")]
    public void CustomTerms(string text, string expected) =>
        Assert.Contains(expected, Found(text, SensitiveCategory.CustomTerm));

    [Fact]
    public void DisabledCategoriesAreIgnored()
    {
        var d = new SensitiveTextDetector(new[] { SensitiveCategory.Phone });
        Assert.Empty(d.Detect("mail@example.com"));
        Assert.NotEmpty(d.Detect("0151 23456789"));
    }

    [Theory]
    [InlineData("Willkommen im Stream! Heute spielen wir weiter.")]
    [InlineData("Datei Bearbeiten Ansicht Hilfe")]
    [InlineData("Level 12 von 40 geschafft")]
    public void NormalTextStaysVisible(string text) => Assert.Empty(All.Detect(text));
}

public class DetectorEdgeTests
{
    [Fact]
    public void PasswordLabelTakesOnlyOneWord()
    {
        var d = new SensitiveTextDetector(new[] { SensitiveCategory.LabeledValue });
        const string text = "Passwort: geheim und dann Text";
        var m = Assert.Single(d.Detect(text));
        Assert.Equal("geheim", text.Substring(m.Start, m.Length));
    }

    [Fact]
    public void IbanWithoutSpaces()
    {
        var d = new SensitiveTextDetector(new[] { SensitiveCategory.Iban });
        Assert.Single(d.Detect("DE89370400440532013000"));
    }
}
