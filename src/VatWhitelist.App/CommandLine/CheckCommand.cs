using System.Globalization;
using VatWhitelist.App.Checking;
using VatWhitelist.App.Confirming;
using VatWhitelist.App.Csv;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <summary>Checks one file: reads it, prepares the list, writes the report and a short summary.</summary>
/// <param name="output">Where to write messages.</param>
/// <param name="error">Where to write problems.</param>
/// <param name="store">Gives the list.</param>
/// <param name="confirmer">Asks the Ministry for confirmations, or <c>null</c> when the user does not want that.</param>
/// <param name="progress">Shows the progress.</param>
internal sealed class CheckCommand(TextWriter output, TextWriter error, WhitelistStore store, Confirmer? confirmer, ConsoleProgress progress)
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
        var file = PaymentFile.Read(await ReadFileAsync(path, cancellationToken), nipColumn, accountColumn);
        var report = new ReportFile(path, reportPath, date);
        report.Validate();

        IReadOnlyList<CheckedPayment> payments;
        string? answersPath = null;
        DateOnly listDate;
        try
        {
            var whitelist = await store.GetAsync(date, cancellationToken, progress);
            listDate = whitelist.Date;
            payments = PaymentChecker.Check(file.Table, file.Columns, whitelist, cancellationToken);
            if (confirmer is not null)
            {
                (payments, answersPath) = await confirmer.ConfirmAsync(payments, date, progress, cancellationToken);
            }
        }
        finally
        {
            progress.Clear();
        }

        var saved = Save(report, target => ReportWriter.Write(target, file, payments, listDate), answersPath);
        WriteSummary(file, payments, date, saved.Path, answersPath);
        if (saved.IsElsewhere)
        {
            // A script would otherwise read the old report from the place it has chosen.
            error.WriteLine($"Nie udało się zastąpić pliku {reportPath}, pewnie jest otwarty w innym programie. Jest w nim stary raport, a nowy to {saved.Path}");
            return CommandLineApp.Failed;
        }

        return payments.All(payment => payment.Status == PaymentStatus.Listed && payment.Confirmation?.Problem is null)
            ? CommandLineApp.AllListed
            : CommandLineApp.NeedsAttention;
    }

    private static SavedReport Save(ReportFile report, Action<Stream> write, string? answersPath)
    {
        try
        {
            return report.Save(write);
        }
        catch (InputException e) when (answersPath is not null)
        {
            throw new InputException($"{e.Message} Odpowiedzi ministerstwa nie przepadły, są w pliku {answersPath}");
        }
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

    private void WriteSummary(PaymentFile file, IReadOnlyList<CheckedPayment> payments, DateOnly date, string reportPath, string? answersPath)
    {
        var (table, columns) = file;
        output.WriteLine($"Lista ministerstwa z dnia {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}, sprawdzone przelewy: {payments.Count}");
        output.WriteLine($"Użyte kolumny: NIP {columns.Describe(table, columns.NipColumn)}, konto {columns.Describe(table, columns.AccountColumn)}");
        output.WriteLine();
        foreach (var status in Enum.GetValues<PaymentStatus>())
        {
            var count = payments.Count(payment => payment.Status == status);
            if (count > 0 || status != PaymentStatus.Conflicting)
            {
                output.WriteLine($"  {ReportWriter.NameOf(status),-16} {count,6}");
            }
        }

        WriteConfirmations(ConfirmationSummary.Create(payments, answersPath));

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
        output.WriteLine(payments.Any(payment => payment.Confirmation?.RequestId is not null)
            ? "Wynik dotyczy tylko tego dnia i nie jest poradą podatkową. Zachowaj raport, bo są w nim identyfikatory zapytań."
            : "Wynik dotyczy tylko tego dnia. Nie zastępuje potwierdzenia z ministerstwa ani porady podatkowej.");
    }

    private void WriteConfirmations(ConfirmationSummary? summary)
    {
        if (summary is null)
        {
            return;
        }

        output.WriteLine();
        output.WriteLine($"Odpowiedzi ministerstwa: {summary.Answered} z {summary.Asked}.");
        foreach (var problem in summary.Reasons)
        {
            output.WriteLine($"  Bez odpowiedzi: {problem}");
        }

        if (summary.NoForExempt > 0)
        {
            output.WriteLine($"  Odpowiedź NIE dla podatników zwolnionych: {summary.NoForExempt}. Ministerstwo potwierdza tylko konta podatników czynnych.");
        }

        if (summary.SavedIn is not null)
        {
            output.WriteLine($"  Identyfikatory zapytań są w raporcie i w pliku {summary.SavedIn}");
        }
    }
}
