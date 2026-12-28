using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;

namespace VatWhitelist.App.Csv;

/// <param name="LineNumber">The line of the file where the row starts, counted from 1.</param>
/// <param name="Cells">The text of the cells, without the quotation marks around them.</param>
public sealed record CsvRow(int LineNumber, IReadOnlyList<string> Cells)
{
    /// <summary>The text of a cell, or an empty one when the row is too short.</summary>
    public string this[int column] => column < Cells.Count ? Cells[column] : string.Empty;
}

/// <summary>A CSV file as exported by Excel, banks and accounting programs. Rows without any text are left out.</summary>
public sealed record CsvTable(char Separator, IReadOnlyList<CsvRow> Rows)
{
    /// <summary>The table starts somewhere in these rows. Many programs put a few lines with a title above it.</summary>
    internal const int RowsWithBeginning = 20;

    // When two separators fit equally well, the first one wins. Polish Excel uses semicolons.
    private static readonly char[] KnownSeparators = [';', '\t', ',', '|'];

    /// <exception cref="InputException">The file is not a CSV file, or a part of it could be lost while reading.</exception>
    public static CsvTable Read(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);

        var text = TextDecoder.Decode(file);
        if (ReadSeparatorLine(text) is { } declared)
        {
            return new CsvTable(declared.Separator, [.. ReadRows(declared.Table, declared.Separator, firstLine: 2)]);
        }

        var separator = KnownSeparators.MaxBy(candidate => HowWellFits(text, candidate));
        return new CsvTable(separator, [.. ReadRows(text, separator, firstLine: 1)]);
    }

    /// <summary>Excel understands a first line like "sep=;" and other programs add it for that reason.</summary>
    private static (char Separator, string Table)? ReadSeparatorLine(string text)
    {
        var end = text.IndexOf('\n', StringComparison.Ordinal);
        var line = end < 0 ? text : text[..end].TrimEnd('\r');

        return line.Length == 5 && line.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && KnownSeparators.Contains(line[4])
            ? (line[4], end < 0 ? string.Empty : text[(end + 1)..])
            : null;
    }

    /// <summary>
    /// The right separator shows a NIP and an account in separate cells. If none does, the one that gives the most cells wins.
    /// The number of cells alone is not enough: an address can have more commas than the table has columns.
    /// </summary>
    private static (bool ShowsPayments, int TypicalCellCount) HowWellFits(string text, char separator)
    {
        using var parser = CreateParser(text, separator, onBadData: null);
        var rows = new List<CsvRow>();
        while (rows.Count < RowsWithBeginning && parser.Read())
        {
            rows.Add(new CsvRow(rows.Count + 1, parser.Record!));
        }

        // The median, so that a few title lines above the table do not matter.
        var counts = rows.Select(row => row.Cells.Count).Order().ToList();
        return (rows.Any(PaymentColumns.AreVisibleIn), counts.Count == 0 ? 0 : counts[counts.Count / 2]);
    }

    private static IEnumerable<CsvRow> ReadRows(string text, char separator, int firstLine)
    {
        var hasUnclosedQuote = false;
        using var parser = CreateParser(text, separator, onBadData: args => hasUnclosedQuote |= HasLineBreak(args.Field));

        while (parser.Read())
        {
            var cells = parser.Record!;
            var lineNumber = firstLine + parser.RawRow - 1 - cells.Sum(CountLineBreaks);

            if (hasUnclosedQuote || cells.Any(cell => HidesAnotherRow(cell, separator, cells.Length)))
            {
                throw new InputException($"W wierszu {lineNumber} jest cudzysłów bez zamknięcia. Popraw go, bo inaczej następne wiersze zostałyby pominięte.");
            }

            if (cells.Any(cell => !string.IsNullOrWhiteSpace(cell)))
            {
                yield return new CsvRow(lineNumber, cells);
            }
        }
    }

    /// <summary>
    /// A quotation mark that is never closed swallows the next rows, and nobody would notice that they were not checked.
    /// If another quotation mark happens to close it later, the file is formally correct. But then the cell contains
    /// the end of one row and the beginning of another, so it has as many separators as a whole row.
    /// </summary>
    private static bool HidesAnotherRow(string cell, char separator, int cellCount) =>
        HasLineBreak(cell) && cell.Count(c => c == separator) >= Math.Max(1, cellCount - 1);

    /// <summary>Counts \r\n as one.</summary>
    private static int CountLineBreaks(string text) =>
        text.Index().Count(c => c.Item == '\n' || (c.Item == '\r' && text.ElementAtOrDefault(c.Index + 1) != '\n'));

    private static bool HasLineBreak(string text) => text.AsSpan().ContainsAny('\r', '\n');

    private static CsvParser CreateParser(string text, char separator, BadDataFound? onBadData) =>
        new(new StringReader(text), new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = separator.ToString(),

            // Called also for names like P.H.U. "Kowalski", which are fine.
            BadDataFound = onBadData,
        });
}
