namespace StreamerMode.Core.Detection;

public enum SensitiveCategory
{
    Email,
    Phone,
    Iban,
    CreditCard,
    IpAddress,
    StreetAddress,
    PostalCodeCity,
    Secret,
    LabeledValue,
    CustomTerm,
}

public static class SensitiveCategoryText
{
    public static string DisplayName(this SensitiveCategory c) => c switch
    {
        SensitiveCategory.Email => "E-Mail-Adressen",
        SensitiveCategory.Phone => "Telefonnummern",
        SensitiveCategory.Iban => "IBAN / Kontonummern",
        SensitiveCategory.CreditCard => "Kreditkartennummern",
        SensitiveCategory.IpAddress => "IP-Adressen",
        SensitiveCategory.StreetAddress => "Straße + Hausnummer",
        SensitiveCategory.PostalCodeCity => "Postleitzahl + Ort",
        SensitiveCategory.Secret => "Passwörter, API-Schlüssel, Tokens",
        SensitiveCategory.LabeledValue => "Werte hinter „Passwort:“, „PIN:“, „Telefon:“ usw.",
        SensitiveCategory.CustomTerm => "Eigene Begriffe (Name, Adresse …)",
        _ => c.ToString(),
    };
}

/// <summary>Fundstelle in einem Text: Zeichenposition und Länge.</summary>
public readonly record struct TextMatch(int Start, int Length, SensitiveCategory Category)
{
    public int End => Start + Length;
}
