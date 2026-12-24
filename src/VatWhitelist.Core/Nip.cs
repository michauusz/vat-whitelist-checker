using System.Diagnostics.CodeAnalysis;

namespace VatWhitelist.Core;

/// <summary>A Polish tax identification number (NIP): 10 digits, the last one is a check digit.</summary>
public sealed record Nip
{
    public const int Length = 10;

    private static readonly int[] Weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];

    private Nip(string digits) => Digits = digits;

    public string Digits { get; }

    /// <summary>Accepts spaces, dashes and a "PL" prefix. Rejects a wrong check digit, so typos are caught early.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out Nip? nip)
    {
        var digits = IdentifierText.ToDigits(text, Length);
        nip = digits is not null && HasValidCheckDigit(digits) ? new Nip(digits) : null;
        return nip is not null;
    }

    /// <summary>Skips the check digit. Only for the official samples, some of which have a wrong one.</summary>
    internal static Nip FromTrustedDigits(string digits) => new(digits);

    public override string ToString() => Digits;

    private static bool HasValidCheckDigit(string digits)
    {
        var sum = 0;
        for (var i = 0; i < Weights.Length; i++)
        {
            sum += Weights[i] * (digits[i] - '0');
        }

        // A remainder of 10 never equals a single digit, so such numbers are rejected as they should be.
        // All zeros would pass the formula, but it is a placeholder and not a real NIP.
        return sum > 0 && sum % 11 == digits[^1] - '0';
    }
}
