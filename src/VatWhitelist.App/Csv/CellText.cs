namespace VatWhitelist.App.Csv;

internal static class CellText
{
    /// <summary>Removes what programs add to stop Excel from changing long numbers: ="123" or '123.</summary>
    public static string Clean(string cell)
    {
        var text = cell.Trim();
        return text.StartsWith("=\"", StringComparison.Ordinal) && text.EndsWith('"') && text.Length > 2
            ? text[2..^1].Trim()
            : text.TrimStart('\'');
    }
}
