using System.Diagnostics.CodeAnalysis;

namespace VatWhitelist.Core;

/// <summary>A Polish bank account number (NRB): 2 check digits, 8 digits of the bank code, 16 digits of the account.</summary>
public sealed record BankAccount
{
    public const int Length = 26;

    internal const int BankCodeStart = 2;
    internal const int BankCodeLength = 8;

    private BankAccount(string digits) => Digits = digits;

    public string Digits { get; }

    public string BankCode => Digits.Substring(BankCodeStart, BankCodeLength);

    /// <summary>Accepts spaces, dashes and a "PL" prefix (IBAN). Rejects wrong check digits, so typos are caught early.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out BankAccount? account)
    {
        var digits = IdentifierText.ToDigits(text, Length);
        account = digits is not null && HasValidCheckDigits(digits) ? new BankAccount(digits) : null;
        return account is not null;
    }

    /// <summary>Skips the check digits. Only for the official samples, some of which have wrong ones.</summary>
    internal static BankAccount FromTrustedDigits(string digits) => new(digits);

    public override string ToString() => Digits;

    /// <summary>The IBAN rule: move the country code and check digits to the end, PL = 2521, remainder of 97 must be 1.</summary>
    private static bool HasValidCheckDigits(string digits)
    {
        var remainder = 0;
        foreach (var c in $"{digits[2..]}2521{digits[..2]}")
        {
            remainder = ((remainder * 10) + (c - '0')) % 97;
        }

        return remainder == 1;
    }
}
