using VatWhitelist.App.Checking;
using VatWhitelist.App.Confirming;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.Web;

internal enum CheckStep
{
    Waiting,
    Downloading,
    Preparing,
    Checking,
    Confirming,
    Done,
    Failed,
}

/// <summary>What the page shows. Replaced as a whole, so a request never sees a half-updated state.</summary>
/// <param name="FileName">The file that is checked, because the page can be open in several tabs.</param>
/// <param name="Step">What is happening now.</param>
/// <param name="Percent">How much of the list has been downloaded, when it is known.</param>
/// <param name="Error">What went wrong, in Polish.</param>
/// <param name="Result">The result, when the check is done.</param>
internal sealed record CheckState(string FileName, CheckStep Step, int? Percent = null, string? Error = null, CheckResult? Result = null);

internal sealed record CheckResult(
    DateOnly ListDate,
    int Total,
    int Listed,
    int NotListed,
    int Conflicting,
    int InvalidData,
    string NipColumn,
    string AccountColumn,
    IReadOnlyList<Problem> Problems,
    ConfirmationSummary? Confirmations);

/// <summary>A payment that needs attention.</summary>
internal sealed record Problem(int Line, string Nip, string Account, PaymentStatus Status, string Explanation);

/// <summary>One check started from the page. It works in the background, because preparing the list can take minutes.</summary>
internal sealed class CheckJob : IProgress<ListProgress>, IProgress<ConfirmingProgress>
{
    // The page shows only the beginning of a very long list. The report has everything.
    private const int ShownProblems = 200;

    private readonly DateOnly _date;
    private readonly CancellationTokenSource _cancellation;

    private volatile CheckState _state;

    private CheckJob(int number, string fileName, DateOnly date, CancellationToken programStopping)
    {
        Number = number;
        ReportName = ReportWriter.DefaultFileName(fileName, date);
        _date = date;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(programStopping);
        _state = new CheckState(fileName, CheckStep.Waiting);
    }

    /// <summary>Later checks have higher numbers.</summary>
    public int Number { get; }

    public CheckState State => _state;

    public string ReportName { get; }

    /// <summary>The report, set before the state says that the check is done.</summary>
    public byte[]? ReportContent { get; private set; }

    /// <summary>Ends together with the check. It never fails, because errors are a part of the state.</summary>
    public Task Completion { get; private set; } = Task.CompletedTask;

    /// <remarks>The file is not kept in the object. It can take a lot of memory, and nobody needs it after the check.</remarks>
    public static CheckJob Start(
        int number,
        string fileName,
        PaymentFile file,
        DateOnly date,
        WhitelistStore store,
        Confirmer? confirmer,
        CancellationToken programStopping)
    {
        var job = new CheckJob(number, fileName, date, programStopping);
        job.Completion = Task.Run(() => job.RunAsync(file, store, confirmer), CancellationToken.None);
        return job;
    }

    public void Cancel() => _cancellation.Cancel();

    void IProgress<ListProgress>.Report(ListProgress value)
    {
        int? percent = value is { Step: ListStep.Downloading, TotalBytes: > 0 }
            ? (int)(value.DownloadedBytes * 100 / value.TotalBytes.Value)
            : null;
        _state = _state with { Step = value.Step == ListStep.Downloading ? CheckStep.Downloading : CheckStep.Preparing, Percent = percent };
    }

    void IProgress<ConfirmingProgress>.Report(ConfirmingProgress value) =>
        _state = _state with { Step = CheckStep.Confirming, Percent = value.Done * 100 / value.Total };

    private static CheckResult Summarize(PaymentFile file, IReadOnlyList<CheckedPayment> payments, DateOnly listDate, string? answersPath)
    {
        var (table, columns) = file;
        return new CheckResult(
            listDate,
            payments.Count,
            payments.Count(payment => payment.Status == PaymentStatus.Listed),
            payments.Count(payment => payment.Status == PaymentStatus.NotListed),
            payments.Count(payment => payment.Status == PaymentStatus.Conflicting),
            payments.Count(payment => payment.Status == PaymentStatus.InvalidData),
            columns.Describe(table, columns.NipColumn),
            columns.Describe(table, columns.AccountColumn),
            [
                .. payments.Where(payment => payment.Status != PaymentStatus.Listed)
                    .Take(ShownProblems)
                    .Select(payment => new Problem(
                        payment.Row.LineNumber,
                        payment.Row[columns.NipColumn].Trim(),
                        payment.Row[columns.AccountColumn].Trim(),
                        payment.Status,
                        payment.Explanation)),
            ],
            ConfirmationSummary.Create(payments, answersPath));
    }

    private async Task RunAsync(PaymentFile file, WhitelistStore store, Confirmer? confirmer)
    {
        try
        {
            var whitelist = await store.GetAsync(_date, _cancellation.Token, progress: this);
            _state = _state with { Step = CheckStep.Checking, Percent = null };
            var payments = PaymentChecker.Check(file.Table, file.Columns, whitelist, _cancellation.Token);
            string? answersPath = null;
            if (confirmer is not null)
            {
                (payments, answersPath) = await confirmer.ConfirmAsync(payments, _date, this, _cancellation.Token);
            }

            using var report = new MemoryStream();
            ReportWriter.Write(report, file, payments, whitelist.Date);
            ReportContent = report.ToArray();
            _state = _state with { Step = CheckStep.Done, Percent = null, Result = Summarize(file, payments, whitelist.Date, answersPath) };
        }
        catch (Exception e)
        {
            // An error that is not shown here would leave the page waiting forever.
            _state = _state with { Step = CheckStep.Failed, Percent = null, Error = UserMessages.ExplainAny(e) };
        }
    }
}
