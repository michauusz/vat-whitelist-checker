using VatWhitelist.App.Confirming;
using VatWhitelist.App.Csv;
using VatWhitelist.Core;

namespace VatWhitelist.App.Checking;

public enum PaymentStatus
{
    /// <summary>The account is on the white list for this NIP.</summary>
    Listed,

    /// <summary>Both numbers are correct, but the list does not have this pair.</summary>
    NotListed,

    /// <summary>The list and the Ministry's API give different answers.</summary>
    Conflicting,

    /// <summary>A number is missing or wrong, so there was nothing to look for.</summary>
    InvalidData,
}

/// <param name="Row">The row of the file.</param>
/// <param name="Status">The result.</param>
/// <param name="Explanation">What the result means, in Polish, for the user.</param>
/// <param name="Nip">The taxpayer, or <c>null</c> when the number is not correct.</param>
/// <param name="Account">The account that was checked, or <c>null</c> when it is not a correct one.</param>
/// <param name="Taxpayer">What the list says about the taxpayer.</param>
public sealed record CheckedPayment(
    CsvRow Row,
    PaymentStatus Status,
    string Explanation,
    Nip? Nip = null,
    BankAccount? Account = null,
    TaxpayerStatus Taxpayer = TaxpayerStatus.Unknown)
{
    /// <summary>The answer of the Ministry, or <c>null</c> when nobody asked for it.</summary>
    public Confirmation? Confirmation { get; init; }
}
