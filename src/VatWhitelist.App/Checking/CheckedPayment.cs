using VatWhitelist.App.Csv;
using VatWhitelist.Core;

namespace VatWhitelist.App.Checking;

public enum PaymentStatus
{
    /// <summary>The account is on the white list for this NIP.</summary>
    Listed,

    /// <summary>Both numbers are correct, but the list does not have this pair.</summary>
    NotListed,

    /// <summary>A number is missing or wrong, so there was nothing to look for.</summary>
    InvalidData,
}

/// <param name="Row">The row of the file.</param>
/// <param name="Status">The result.</param>
/// <param name="Explanation">What the result means, in Polish, for the user.</param>
/// <param name="Account">The account that was checked, or <c>null</c> when it is not a correct one.</param>
public sealed record CheckedPayment(CsvRow Row, PaymentStatus Status, string Explanation, BankAccount? Account);
