using System.Globalization;
using System.Text.RegularExpressions;
using VatWhitelist.Core;

namespace VatWhitelist.App.Csv;

/// <summary>Where the numbers are in the table.</summary>
/// <param name="NipColumn">The index of the column with tax numbers.</param>
/// <param name="AccountColumn">The index of the column with bank accounts.</param>
/// <param name="HeaderRow">The index of the row with column names, or <c>null</c> when there are none.</param>
/// <param name="FirstDataRow">The index of the first payment.</param>
public sealed partial record PaymentColumns(int NipColumn, int AccountColumn, int? HeaderRow, int FirstDataRow)
{
    private static readonly string[] AccountWords = ["konto", "konta", "nrb", "iban", "account"];

    /// <param name="table">The file.</param>
    /// <param name="nipColumn">The name or number (from 1) given by the user, or <c>null</c> to find the column.</param>
    /// <param name="accountColumn">The same for the bank account.</param>
    /// <exception cref="InputException">
    /// The columns are not obvious. The program does not guess: a payment checked against a wrong account is worse than a question.
    /// </exception>
    public static PaymentColumns Find(CsvTable table, string? nipColumn = null, string? accountColumn = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.Rows.Count == 0)
        {
            throw new InputException("Plik jest pusty.");
        }

        if (ToIndex(nipColumn) is { } nipIndex && ToIndex(accountColumn) is { } accountIndex)
        {
            return FromIndexes(table, nipIndex, accountIndex);
        }

        var columns = FromHeader(table, nipColumn, accountColumn)
            ?? (nipColumn is null && accountColumn is null ? FromFirstPayment(table) : null)
            ?? throw NotFound(table);

        if (accountColumn is null)
        {
            ThrowIfOtherAccounts(table, columns);
        }

        if (nipColumn is null)
        {
            ThrowIfOtherNips(table, columns);
        }

        return columns;
    }

    /// <summary>The name of a column with its number, for the user.</summary>
    public string Describe(CsvTable table, int column)
    {
        ArgumentNullException.ThrowIfNull(table);
        return HeaderRow is { } header ? Describe(table.Rows[header], column) : $"{column + 1}";
    }

    /// <summary>Whether the row shows both columns: either their names or a payment.</summary>
    internal static bool AreVisibleIn(CsvRow row) =>
        IsPayment(row) || (row.Cells.Any(IsNipName) && row.Cells.Any(cell => IsAccountName(cell) && !IsNipName(cell)));

    private static int? ToIndex(string? column) =>
        int.TryParse(column, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number - 1 : null;

    private static PaymentColumns FromIndexes(CsvTable table, int nip, int account)
    {
        var width = table.Rows.Max(row => row.Cells.Count);
        if (nip >= width || account >= width || nip == account)
        {
            throw new InputException($"Podaj dwie różne kolumny od 1 do {width}.");
        }

        for (var i = 0; i < Math.Min(table.Rows.Count, CsvTable.RowsWithBeginning) && !IsPayment(table.Rows[i]); i++)
        {
            if (IsName(table.Rows[i][nip]) && IsName(table.Rows[i][account]))
            {
                return new PaymentColumns(nip, account, i, i + 1);
            }
        }

        // Without names, every row counts as a payment. A title checked by mistake is visible in the report, a skipped payment is not.
        return new PaymentColumns(nip, account, HeaderRow: null, FirstDataRow: 0);
    }

    private static PaymentColumns? FromHeader(CsvTable table, string? nipColumn, string? accountColumn)
    {
        for (var i = 0; i < Math.Min(table.Rows.Count, CsvTable.RowsWithBeginning); i++)
        {
            var row = table.Rows[i];
            var nips = Matching(row, nipColumn, IsNipName);
            var accounts = Matching(row, accountColumn, IsAccountName);

            // Names cannot be below a payment. A row that looks like them is another payment, for example "za konto; korekta NIP".
            if (IsPayment(row))
            {
                return null;
            }

            if (nips.Count == 1 && accounts.Count == 1 && nips[0] != accounts[0])
            {
                return new PaymentColumns(nips[0], accounts[0], i, i + 1);
            }

            if (nips.Count > 1 && accounts.Count > 0)
            {
                throw SeveralNips(table, row, nips);
            }

            if (accounts.Count > 1 && nips.Count > 0)
            {
                throw SeveralAccounts(table, row, accounts);
            }
        }

        return null;
    }

    /// <summary>
    /// A file without column names. It has to have exactly one correct NIP and one correct account in the first row.
    /// If there are names below, the first row is not a payment but the numbers of the company that pays.
    /// </summary>
    private static PaymentColumns? FromFirstPayment(CsvTable table)
    {
        var cells = table.Rows[0].Cells.Index().ToList();
        var nips = cells.Where(cell => IsNip(cell.Item)).ToList();
        var accounts = cells.Where(cell => IsAccount(cell.Item)).ToList();
        var hasNamesBelow = table.Rows.Take(CsvTable.RowsWithBeginning).Any(row => !IsPayment(row) && AreVisibleIn(row));

        return nips.Count == 1 && accounts.Count == 1 && !hasNamesBelow
            ? new PaymentColumns(nips[0].Index, accounts[0].Index, HeaderRow: null, FirstDataRow: 0)
            : null;
    }

    /// <summary>
    /// Names are not enough. In a bank export the column that was found can be the account of the payer, and the one
    /// of the seller can have a name that the program does not know. One such account is enough to ask,
    /// because 26 random digits are rarely a correct account.
    /// </summary>
    private static void ThrowIfOtherAccounts(CsvTable table, PaymentColumns columns)
    {
        var others = OtherColumns(table, columns)
            .Where(column => columns.Payments(table).Any(row => IsAccount(row[column]) && !IsSameAccount(row[column], row[columns.AccountColumn])))
            .ToList();

        if (others.Count > 0)
        {
            throw SeveralAccounts(table, columns.NamesRow(table), [columns.AccountColumn, .. others]);
        }
    }

    /// <summary>The same for NIPs, but at least half of the cells, because every eleventh number with 10 digits looks correct.</summary>
    private static void ThrowIfOtherNips(CsvTable table, PaymentColumns columns)
    {
        var others = OtherColumns(table, columns)
            .Where(column =>
            {
                var filled = columns.Payments(table).Select(row => row[column]).Where(cell => !string.IsNullOrWhiteSpace(cell)).ToList();
                return filled.Count > 0 && filled.Count(IsNip) * 2 >= filled.Count;
            })
            .ToList();

        if (others.Count > 0)
        {
            throw SeveralNips(table, columns.NamesRow(table), [columns.NipColumn, .. others]);
        }
    }

    private static IEnumerable<int> OtherColumns(CsvTable table, PaymentColumns columns) =>
        Enumerable.Range(0, table.Rows.Max(row => row.Cells.Count))
            .Where(column => column != columns.NipColumn && column != columns.AccountColumn);

    private static List<int> Matching(CsvRow row, string? chosen, Func<string, bool> looksRight)
    {
        if (ToIndex(chosen) is { } index)
        {
            return IsName(row[index]) ? [index] : [];
        }

        return
        [
            .. row.Cells.Index()
                .Where(cell => chosen is null
                    ? looksRight(cell.Item)
                    : cell.Item.Trim().Equals(chosen.Trim(), StringComparison.CurrentCultureIgnoreCase))
                .Select(cell => cell.Index),
        ];
    }

    private static bool IsPayment(CsvRow row) => row.Cells.Any(IsNip) && row.Cells.Any(IsAccount);

    private static bool IsNip(string cell) => Nip.TryParse(CellText.Clean(cell), out _);

    private static bool IsAccount(string cell) => BankAccount.TryParse(CellText.Clean(cell), out _);

    private static bool IsSameAccount(string first, string second) =>
        BankAccount.TryParse(CellText.Clean(first), out var a) && BankAccount.TryParse(CellText.Clean(second), out var b) && a == b;

    private static bool IsNipName(string cell) =>
        IsName(cell) && Words(cell).Contains("nip", StringComparer.OrdinalIgnoreCase);

    private static bool IsAccountName(string cell) =>
        IsName(cell) && Words(cell).Any(word =>
            word.StartsWith("rach", StringComparison.OrdinalIgnoreCase) || AccountWords.Contains(word, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// A name can have a number inside, like "Konto 2" or "Rachunek (26 cyfr)", but not a whole NIP or account:
    /// "Rachunek: 12 3456..." above the table is about the company that pays.
    /// </summary>
    private static bool IsName(string cell) => cell.Any(char.IsLetter) && cell.Count(char.IsAsciiDigit) < Nip.Length;

    private static string[] Words(string cell) => NotLetters.Split(cell);

    private static ColumnChoiceException SeveralNips(CsvTable table, CsvRow names, List<int> columns) =>
        new($"W pliku jest kilka kolumn z NIP-em: {Describe(names, columns.Order())}.", AllColumns(table, names), columns.Max() + 1, null);

    private static ColumnChoiceException SeveralAccounts(CsvTable table, CsvRow names, List<int> columns) =>
        new($"W pliku jest kilka kolumn z kontem: {Describe(names, columns.Order())}.", AllColumns(table, names), null, columns.Max() + 1);

    private static ColumnChoiceException NotFound(CsvTable table)
    {
        var widest = table.Rows.Take(CsvTable.RowsWithBeginning).MaxBy(row => row.Cells.Count)!;
        var columns = AllColumns(table, widest);
        return new ColumnChoiceException("Nie wiem, w których kolumnach są NIP i konto.", columns, exampleNip: 2, exampleAccount: 3);
    }

    private static List<ColumnName> AllColumns(CsvTable table, CsvRow names) =>
        [.. Enumerable.Range(0, table.Rows.Max(row => row.Cells.Count)).Select(column => new ColumnName(column + 1, NameIn(names, column)))];

    private static string Describe(CsvRow row, IEnumerable<int> columns) => string.Join(", ", columns.Select(column => Describe(row, column)));

    private static string Describe(CsvRow row, int column) => $"{column + 1} „{NameIn(row, column)}”";

    private static string NameIn(CsvRow row, int column) => row[column].Trim().ReplaceLineEndings(" ");

    private CsvRow NamesRow(CsvTable table) => table.Rows[HeaderRow ?? FirstDataRow];

    private IEnumerable<CsvRow> Payments(CsvTable table) => table.Rows.Skip(FirstDataRow);

    [GeneratedRegex(@"\P{L}+")]
    private static partial Regex NotLetters { get; }
}
