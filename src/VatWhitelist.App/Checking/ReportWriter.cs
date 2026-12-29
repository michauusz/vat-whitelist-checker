using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using VatWhitelist.App.Confirming;
using VatWhitelist.App.Csv;
using VatWhitelist.Core;

namespace VatWhitelist.App.Checking;

/// <summary>Writes the original table with the results in additional columns.</summary>
public static class ReportWriter
{
    private static readonly string[] ResultNames = ["Wynik", "Wyjaśnienie", "Sprawdzony numer", "Lista z dnia"];
    private static readonly string[] ConfirmationNames = ["Odpowiedź ministerstwa", "Identyfikator zapytania", "Data odpowiedzi"];

    // Always the one that Polish Excel expects. With the original separator, a file with commas would open in one column.
    internal const string Separator = ";";

    /// <summary>Uses UTF-8 with a signature, because without it Excel shows wrong Polish letters.</summary>
    public static void Write(
        Stream target,
        PaymentFile file,
        IReadOnlyList<CheckedPayment> payments,
        DateOnly listDate)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(payments);

        var (table, columns) = file;
        using var text = new StreamWriter(target, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true);
        using var csv = new CsvWriter(text, new CsvConfiguration(CultureInfo.InvariantCulture) { Delimiter = Separator });

        // Rows can have different lengths, and the results have to be one under another.
        var width = table.Rows.Max(row => row.Cells.Count);
        var hasConfirmations = payments.Any(payment => payment.Confirmation is not null);
        for (var i = 0; i < table.Rows.Count; i++)
        {
            var row = table.Rows[i];
            string[] results = [];
            if (i >= columns.FirstDataRow)
            {
                var payment = payments[i - columns.FirstDataRow];
                results = hasConfirmations ? [.. Results(payment, listDate), .. Answer(payment.Confirmation)] : Results(payment, listDate);
            }
            else if (i == columns.HeaderRow)
            {
                results = hasConfirmations ? [.. ResultNames, .. ConfirmationNames] : ResultNames;
            }

            foreach (var cell in Enumerable.Range(0, width).Select(column => row[column]).Concat(results))
            {
                csv.WriteField(cell);
            }

            csv.NextRecord();
        }
    }

    /// <summary>For example przelewy-raport-2026-12-27.csv, and przelewy-raport-2026-12-27-2.csv when the first name is taken.</summary>
    public static string DefaultFileName(string inputName, DateOnly listDate, int number = 1)
    {
        var name = $"{Path.GetFileNameWithoutExtension(inputName)}-raport-{listDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        return number == 1 ? $"{name}.csv" : $"{name}-{number}.csv";
    }

    public static string NameOf(PaymentStatus status) => status switch
    {
        PaymentStatus.Listed => "NA LIŚCIE",
        PaymentStatus.NotListed => "BRAK NA LIŚCIE",
        PaymentStatus.Conflicting => "RÓŻNE ODPOWIEDZI",
        PaymentStatus.InvalidData => "BŁĘDNE DANE",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string[] Results(CheckedPayment payment, DateOnly listDate) =>
    [
        NameOf(payment.Status),
        payment.Explanation,
        payment.Account is null ? string.Empty : InGroups(payment.Account),
        listDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    ];

    private static string[] Answer(Confirmation? confirmation) => confirmation is null
        ? [string.Empty, string.Empty, string.Empty]
        :
        [
            confirmation.IsAssigned switch { true => "TAK", false => "NIE", null => $"BRAK: {confirmation.Problem}" },
            confirmation.RequestId ?? string.Empty,
            confirmation.AnsweredAt ?? string.Empty,
        ];

    /// <summary>
    /// PL12 3456 7890... Without the letters, Excel treats an account as a number and loses its last digits. Spaces do not help,
    /// because in Polish they separate thousands.
    /// </summary>
    internal static string InGroups(BankAccount account) =>
        $"PL{account.Digits[..2]} {string.Join(' ', account.Digits[2..].Chunk(4).Select(group => new string(group)))}";
}
