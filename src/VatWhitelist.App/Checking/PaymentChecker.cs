using System.Text.RegularExpressions;
using VatWhitelist.App.Csv;
using VatWhitelist.Core;

namespace VatWhitelist.App.Checking;

/// <summary>Checks every payment of a file and explains the result.</summary>
public static partial class PaymentChecker
{
    /// <summary>Uses all processor cores: one check takes milliseconds, because every hash is repeated 5000 times.</summary>
    /// <returns>One result for every payment, in the order of the file.</returns>
    public static IReadOnlyList<CheckedPayment> Check(
        CsvTable table,
        PaymentColumns columns,
        WhitelistSnapshot whitelist,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(whitelist);

        var results = new CheckedPayment[table.Rows.Count - columns.FirstDataRow];
        Parallel.For(0, results.Length, new ParallelOptions { CancellationToken = cancellationToken }, i =>
        {
            var row = table.Rows[columns.FirstDataRow + i];
            results[i] = Check(row, CellText.Clean(row[columns.NipColumn]), CellText.Clean(row[columns.AccountColumn]), whitelist);
        });

        return results;
    }

    private static CheckedPayment Check(CsvRow row, string nipText, string accountText, WhitelistSnapshot whitelist)
    {
        var isNipCorrect = Nip.TryParse(nipText, out var nip);
        var isAccountCorrect = BankAccount.TryParse(accountText, out var account);
        if (!isNipCorrect || !isAccountCorrect)
        {
            string?[] problems = [isNipCorrect ? null : ExplainNip(nipText), isAccountCorrect ? null : ExplainAccount(accountText)];
            return new CheckedPayment(row, PaymentStatus.InvalidData, string.Join(" ", problems.OfType<string>()), nip, account);
        }

        var check = whitelist.Check(nip!, account!);
        var status = check.IsAccountListed ? PaymentStatus.Listed : PaymentStatus.NotListed;
        return new CheckedPayment(row, status, Explain(check), nip, account, check.Taxpayer);
    }

    private static string Explain(WhitelistCheck check)
    {
        if (check.IsAccountListed)
        {
            var taxpayer = check.Taxpayer == TaxpayerStatus.Exempt ? "Podatnik VAT zwolniony." : "Podatnik VAT czynny.";
            return check.MatchedMask is null ? taxpayer : $"{taxpayer} To rachunek wirtualny, rozpoznany po wzorze banku.";
        }

        return check.Taxpayer == TaxpayerStatus.Unknown
            ? "Na liście nie ma tego konta dla tego NIP-u. Lista nie mówi dlaczego: konto może być inne albo firma nie jest podatnikiem VAT."
            : "Podatnik jest na liście, ale nie ma na niej żadnego konta.";
    }

    private static string ExplainNip(string text)
    {
        if (text.Length == 0)
        {
            return "Brak NIP-u.";
        }

        return IsDamagedByExcel(text)
            ? "Excel skrócił NIP i część cyfr przepadła. Ustaw kolumnę jako tekst i wpisz numer jeszcze raz."
            : "NIP jest błędny (literówka albo zła długość).";
    }

    private static string ExplainAccount(string text)
    {
        if (text.Length == 0)
        {
            return "Brak numeru konta.";
        }

        if (IsDamagedByExcel(text))
        {
            return "Excel skrócił numer konta i część cyfr przepadła. Ustaw kolumnę jako tekst i wpisz numer jeszcze raz.";
        }

        return ForeignIban.IsMatch(text)
            ? "To nie jest polski numer konta."
            : "Numer konta jest błędny (literówka albo zła długość).";
    }

    private static bool IsDamagedByExcel(string text) =>
        ScientificNotation.IsMatch(text) || ZeroedEnd.IsMatch(string.Concat(text.Where(c => !char.IsWhiteSpace(c))));

    // For example 1,02056E+25.
    [GeneratedRegex(@"^\d([.,]\d+)?E\+\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex ScientificNotation { get; }

    // Excel keeps only 15 digits of a number and replaces the rest with zeros.
    [GeneratedRegex(@"^\d{14,15}0{11}$")]
    private static partial Regex ZeroedEnd { get; }

    [GeneratedRegex(@"^(?!PL)[A-Z]{2}\s?\d{2}", RegexOptions.IgnoreCase)]
    private static partial Regex ForeignIban { get; }
}
