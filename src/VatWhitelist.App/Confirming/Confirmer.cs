using VatWhitelist.App.Checking;
using VatWhitelist.Core;

namespace VatWhitelist.App.Confirming;

/// <param name="Done">How many payments have an answer or a reason why they do not.</param>
/// <param name="Total">How many payments there are to confirm.</param>
internal readonly record struct ConfirmingProgress(int Done, int Total);

/// <param name="Payments">The payments with the answers.</param>
/// <param name="SavedIn">The file with the answers, or <c>null</c> when there are none.</param>
internal sealed record ConfirmedPayments(IReadOnlyList<CheckedPayment> Payments, string? SavedIn);

/// <summary>
/// Asks the Ministry about every correct payment, one after another. The result of the check does not depend on it:
/// whatever goes wrong, the payments keep what is already known and get the reason why the rest is missing.
/// </summary>
/// <param name="api">Asks one question.</param>
/// <param name="answersFolder">Where to save the answers as soon as they come.</param>
/// <param name="options">How long to wait.</param>
/// <param name="clock">Tells what day it is.</param>
internal sealed class Confirmer(MinistryApi api, string answersFolder, MinistryApiOptions options, TimeProvider clock)
{
    private const int FailuresToGiveUp = 3;
    private const string CannotSave = "Program nie może zapisywać odpowiedzi na dysku, więc nie pyta, żeby ich nie stracić.";

    /// <remarks>Cancelling ends the questions, but does not throw. Identifiers that were already received are too valuable to lose.</remarks>
    public async Task<ConfirmedPayments> ConfirmAsync(
        IReadOnlyList<CheckedPayment> payments,
        DateOnly date,
        IProgress<ConfirmingProgress>? progress,
        CancellationToken cancellationToken)
    {
        // One question is enough for payments to the same account.
        var pairs = payments.Where(IsCorrect).Select(payment => (Nip: payment.Nip!, Account: payment.Account!)).Distinct().ToList();
        if (pairs.Count == 0)
        {
            return new ConfirmedPayments(payments, SavedIn: null);
        }

        var (log, problem) = OpenLog(date);
        var answers = await AskAsync(pairs, date, log, problem, progress, cancellationToken);

        return new ConfirmedPayments(
            [.. payments.Select(payment => IsCorrect(payment) ? Add(answers[(payment.Nip!, payment.Account!)], payment) : payment)],
            log?.SavedIn);
    }

    private static bool IsCorrect(CheckedPayment payment) => payment.Status != PaymentStatus.InvalidData;

    private async Task<Dictionary<(Nip, BankAccount), Confirmation>> AskAsync(
        List<(Nip Nip, BankAccount Account)> pairs,
        DateOnly date,
        AnswerLog? log,
        string? stopReason,
        IProgress<ConfirmingProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(options.MaxDuration);

        var answers = new Dictionary<(Nip, BankAccount), Confirmation>();
        var failures = 0;
        foreach (var pair in pairs)
        {
            if (stopReason is not null)
            {
                answers[pair] = Confirmation.Missing(stopReason);
                continue;
            }

            progress?.Report(new ConfirmingProgress(answers.Count, pairs.Count));
            try
            {
                var answer = await AskTwiceAsync(pair.Nip, pair.Account, date, stop.Token);
                answers[pair] = answer;
                failures = 0;
                if (answer.IsAssigned is not null)
                {
                    log!.Add(pair.Nip, pair.Account, date, answer);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                stopReason = cancellationToken.IsCancellationRequested
                    ? "Przerwano przed odpowiedzią ministerstwa."
                    : "Ministerstwo odpowiada dziś zbyt wolno, więc program przestał pytać.";
                answers[pair] = Confirmation.Missing(stopReason);
            }
            catch (MinistryApiException e)
            {
                answers[pair] = Confirmation.Missing(e.Message);
                failures++;

                // One failure can be an accident. Several in a row mean that the rest would fail too, only much slower.
                stopReason = !e.IsTemporary || failures == FailuresToGiveUp ? e.Message : null;
            }
            catch (Exception e) when (IsSavingProblem(e))
            {
                // This answer is still in the memory, so it gets to the report.
                stopReason = CannotSave;
            }
        }

        return answers;
    }

    private static bool IsSavingProblem(Exception e) => e is IOException or UnauthorizedAccessException;

    private (AnswerLog? Log, string? Problem) OpenLog(DateOnly date)
    {
        // The list for tomorrow is published in the evening, but the API refuses such a date, and every refusal uses the limit.
        var today = PolishCalendar.Today(clock);
        if (date > today)
        {
            return (null, "Ministerstwo potwierdza konta najwcześniej w dniu, którego dotyczy pytanie.");
        }

        try
        {
            return (AnswerLog.Open(answersFolder, today), null);
        }
        catch (Exception e) when (IsSavingProblem(e))
        {
            return (null, CannotSave);
        }
    }

    private async Task<Confirmation> AskTwiceAsync(Nip nip, BankAccount account, DateOnly date, CancellationToken cancellationToken)
    {
        try
        {
            return await api.CheckAsync(nip, account, date, cancellationToken);
        }
        catch (MinistryApiException e) when (e.IsTemporary)
        {
            await Task.Delay(options.RetryDelay, cancellationToken);
            return await api.CheckAsync(nip, account, date, cancellationToken);
        }
    }

    private static CheckedPayment Add(Confirmation confirmation, CheckedPayment payment)
    {
        var confirmed = payment with { Confirmation = confirmation };
        if (confirmation.IsAssigned is not { } isAssigned || isAssigned == (payment.Status == PaymentStatus.Listed))
        {
            return confirmed;
        }

        // The API answers only about active taxpayers, so its "no" for an exempt one says nothing new.
        return payment.Taxpayer == TaxpayerStatus.Exempt && !isAssigned
            ? confirmed with { Explanation = $"{payment.Explanation} Ministerstwo odpowiada NIE, bo potwierdza tylko konta podatników czynnych." }
            : confirmed with
            {
                Status = PaymentStatus.Conflicting,
                Explanation = isAssigned
                    ? "Na pobranej liście nie ma tego konta, ale ministerstwo odpowiada TAK. Sprawdź je w wyszukiwarce ministerstwa."
                    : "Konto jest na pobranej liście, ale ministerstwo odpowiada NIE. Sprawdź je w wyszukiwarce ministerstwa.",
            };
    }
}
