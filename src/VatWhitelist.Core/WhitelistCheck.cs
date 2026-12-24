namespace VatWhitelist.Core;

/// <summary>What the flat file says about the taxpayer.</summary>
public enum TaxpayerStatus
{
    /// <summary>
    /// Nothing was found. The file cannot tell whether the account is wrong or the company is not a VAT taxpayer.
    /// </summary>
    Unknown = 0,

    /// <summary>An active VAT taxpayer ("czynny").</summary>
    Active,

    /// <summary>A taxpayer exempt from VAT ("zwolniony").</summary>
    Exempt,
}

/// <summary>The result of checking one pair of NIP and bank account.</summary>
/// <param name="IsAccountListed">Whether the account is on the white list for this NIP.</param>
/// <param name="Taxpayer">
/// The status of the taxpayer. When the account is not listed, this is known only for taxpayers with no accounts at all.
/// </param>
/// <param name="MatchedMask">The mask that matched, when the account is a virtual one.</param>
public sealed record WhitelistCheck(bool IsAccountListed, TaxpayerStatus Taxpayer, VirtualAccountMask? MatchedMask = null);
