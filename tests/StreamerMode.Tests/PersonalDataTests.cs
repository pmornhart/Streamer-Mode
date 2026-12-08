using StreamerMode.Core.Detection;
using StreamerMode.Core.Settings;

namespace StreamerMode.Tests;

public class PersonalDataTests
{
    private static readonly SensitiveTextDetector D = new(new SensitiveCategory[0], new PersonalData
    {
        Names = { "Max Mustermann" },
        Usernames = { "@xXGamerXx" },
        Phones = { "+49 170 1234567" },
        Emails = { "max.muster@example.org" },
        Addresses = { "Lindenstraße 12" },
        Places = { "12345 Musterstadt" },
        Other = { "Bello" },
    });

    private static List<string> Found(string text) =>
        D.Detect(text).Select(m => text.Substring(m.Start, m.Length)).ToList();

    [Theory]
    [InlineData("Hallo Max Mustermann!", "Max Mustermann")]
    [InlineData("Gruß, Mustermann", "Mustermann")]
    [InlineData("Ruf an: 0170 1234567", "0170 1234567")]
    [InlineData("Tel +49 (170) 123-4567", "+49 (170) 123-4567")]
    [InlineData("Schreib an max.muster@example.org bitte", "max.muster@example.org")]
    [InlineData("Wohnt in der Lindenstraße 12", "Lindenstraße 12")]
    [InlineData("PLZ 12345", "12345")]
    [InlineData("Mein Hund Bello", "Bello")]
    [InlineData("gg xXGamerXx", "xXGamerXx")]
    public void Findet_eigene_Daten(string text, string expected) => Assert.Contains(expected, Found(text));

    [Theory]
    [InlineData("Mein Name ist Muste", "Muste")]          // wird gerade getippt
    [InlineData("Nummer: 01701", "01701")]               // Nummer wird getippt
    [InlineData("an max.mus", "max.mus")]                // E-Mail wird getippt
    [InlineData("Lindenstr", "Lindenstr")]
    public void Findet_beim_Tippen(string text, string expected) => Assert.Contains(expected, Found(text));

    [Theory]
    [InlineData("Max Musterrnann", "Musterrnann")]        // Texterkennung: m als rn gelesen
    [InlineData("Mustermamn", "Mustermamn")]              // ein Buchstabe falsch
    public void Verzeiht_Lesefehler(string text, string expected) => Assert.Contains(expected, Found(text));

    [Theory]
    [InlineData("Muster für alle")]
    [InlineData("Mus")]
    [InlineData("Seite 12 von 170")]
    [InlineData("Die Linde blüht")]
    [InlineData("Muster ansehen")]
    public void Keine_Fehlalarme(string text) => Assert.Empty(Found(text));

    [Fact]
    public void Alte_eigene_Begriffe_werden_uebernommen()
    {
        var s = new StreamerSettings { CustomTerms = new() { "Bello" } };
        s.Migrate();
        Assert.Null(s.CustomTerms);
        Assert.Contains("Bello", s.MyData.Other);
    }
}

public class OcrDigitTests
{
    [Theory]
    [InlineData("Kreditkarte: 4111 IIII 1111 1111", "4111 IIII 1111 1111")]
    [InlineData("Karte 4111 1111 l111 1111", "4111 1111 l111 1111")]
    public void Kreditkarte_mit_Lesefehlern(string text, string expected)
    {
        var d = new SensitiveTextDetector();
        Assert.Contains(d.Detect(text), m => text.Substring(m.Start, m.Length) == expected);
    }

    [Fact]
    public void Normale_Woerter_bleiben() =>
        Assert.Equal("Ill Hallo Oo", SensitiveTextDetector.OcrDigits("Ill Hallo Oo"));
}
