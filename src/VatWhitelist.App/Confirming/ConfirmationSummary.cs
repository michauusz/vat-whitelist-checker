using VatWhitelist.App.Checking;
using VatWhitelist.Core;

namespace VatWhitelist.App.Confirming;

/// <summary>How the Ministry has answered, for the console and the page.</summary>
/// <param name="Asked">The number of payments to confirm.</param>
/// <param name="Answered">The number of payments with an answer.</param>
/// <param name="NoForExempt">
/// The number of exempt taxpayers with a "no". Their accounts are on the list, so nothing else would show that the answer is different.
/// </param>
/// <param name="Reasons">Why the others have no answer.</param>
/// <param name="SavedIn">The file that has the answers even without the report, or <c>null</c> when there are none.</param>
internal sealed record ConfirmationSummary(int Asked, int Answered, int NoForExempt, IReadOnlyList<string> Reasons, string? SavedIn)
{
    /// <summary>Returns <c>null</c> when nobody asked for confirmations, or there was nothing to confirm.</summary>
    public static ConfirmationSummary? Create(IReadOnlyList<CheckedPayment> payments, string? savedIn)
    {
        var asked = payments.Where(payment => payment.Confirmation is not null).ToList();
        return asked.Count == 0
            ? null
            : new ConfirmationSummary(
                asked.Count,
                asked.Count(payment => payment.Confirmation!.IsAssigned is not null),
                asked.Count(payment => payment is { Status: PaymentStatus.Listed, Taxpayer: TaxpayerStatus.Exempt, Confirmation.IsAssigned: false }),
                [.. asked.Select(payment => payment.Confirmation!.Problem).OfType<string>().Distinct()],
                savedIn);
    }
}
