namespace VatWhitelist.Core;

/// <summary>Cleans up identifiers the way people paste them from invoices and spreadsheets.</summary>
internal static class IdentifierText
{
    private const string CountryPrefix = "PL";

    /// <summary>
    /// Removes whitespace, dashes and a leading "PL", then checks that exactly <paramref name="length"/> digits are left.
    /// </summary>
    /// <returns>The digits, or <c>null</c> when the text is anything else.</returns>
    public static string? ToDigits(string? text, int length)
    {
        if (text is null)
        {
            return null;
        }

        // IsWhiteSpace also covers the non-breaking space that Excel and PDF files like to add.
        var compact = string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c != '-'));
        if (compact.StartsWith(CountryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            compact = compact[CountryPrefix.Length..];
        }

        return compact.Length == length && compact.All(char.IsAsciiDigit) ? compact : null;
    }
}
