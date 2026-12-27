using System.Globalization;
using VatWhitelist.App.Checking;
using VatWhitelist.App.Csv;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <summary>Checks one file: reads it, prepares the list, writes the report and a short summary.</summary>
internal sealed class CheckCommand(TextWriter output, WhitelistStore store, IProgress<ListProgress> progress)
{
    private const int ShownPayments = 20;

    public async Task<int> RunAsync(
        string path,
        DateOnly date,
        string? reportPath,
        string? nipColumn,
        string? accountColumn,
        CancellationToken cancellationToken)
    {
        // Everything that depends on the user is checked first, before the long download.
        var table = CsvTable.Read(await ReadFileAsync(path, cancellationToken));
        var columns = PaymentColumns.Find(table, nipColumn, accountColumn);
        if (columns.FirstDataRow == table.Rows.Count)
        {
            throw new InputException("W pliku nie ma żadnych przelewów.");
        }

        var report = new ReportFile(path, reportPath, date);
        report.Validate();

        var whitelist = await store.GetAsync(date, cancellationToken, progress);
        var payments = PaymentChecker.Check(table, columns, whitelist, cancellationToken);
        var savedPath = report.Save(file => ReportWriter.Write(file, table, columns, payments, whitelist.Date));

        WriteSummary(table, columns, payments, date, savedPath);
        return payments.All(payment => payment.Status == PaymentStatus.Listed)
            ? CommandLineApp.AllListed
            : CommandLineApp.NeedsAttention;
    }

    /// <summary>Reads also a file that is open in Excel. Excel lets other programs read it, but only if they accept that it can write.</summary>
    private static async Task<byte[]> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new InputException($"Nie ma takiego pliku: {path}");
        }

        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var content = new MemoryStream();
            await file.CopyToAsync(content, cancellationToken);
            return content.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Nie udało się odczytać pliku {path}. Jeśli jest otwarty w innym programie, zamknij go i spróbuj ponownie.");
        }
    }

    private void WriteSummary(CsvTable table, PaymentColumns columns, IReadOnlyList<CheckedPayment> payments, DateOnly date, string reportPath)
    {
        output.WriteLine($"Lista ministerstwa z dnia {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}, sprawdzone przelewy: {payments.Count}");
        output.WriteLine($"Użyte kolumny: NIP {columns.Describe(table, columns.NipColumn)}, konto {columns.Describe(table, columns.AccountColumn)}");
        output.WriteLine();
        foreach (var status in Enum.GetValues<PaymentStatus>())
        {
            output.WriteLine($"  {ReportWriter.NameOf(status),-15} {payments.Count(payment => payment.Status == status),6}");
        }

        var problems = payments.Where(payment => payment.Status != PaymentStatus.Listed).ToList();
        if (problems.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Do wyjaśnienia:");
            foreach (var payment in problems.Take(ShownPayments))
            {
                output.WriteLine($"  wiersz {payment.Row.LineNumber}: NIP {payment.Row[columns.NipColumn].Trim()}, konto {payment.Row[columns.AccountColumn].Trim()}");
                output.WriteLine($"    {payment.Explanation}");
            }

            if (problems.Count > ShownPayments)
            {
                output.WriteLine($"  ...i jeszcze {problems.Count - ShownPayments}, wszystkie są w raporcie.");
            }
        }

        output.WriteLine();
        output.WriteLine($"Raport: {reportPath}");
        output.WriteLine("Wynik dotyczy tylko tego dnia. Nie zastępuje potwierdzenia z wyszukiwarki ministerstwa ani porady podatkowej.");
    }
}
