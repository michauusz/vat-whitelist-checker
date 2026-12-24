namespace VatWhitelist.Core;

/// <summary>
/// Describes virtual accounts of one bank, for example <c>XX10205561YYYYXXXXXXXXXXXX</c>.
/// The digits are the bank code, Y marks the digits that identify the bank's client, X marks digits that can be anything.
/// </summary>
/// <remarks>
/// A company can have millions of virtual accounts, one for each customer. The flat file does not list them all,
/// it only stores the hash of the masked number.
/// </remarks>
public sealed record VirtualAccountMask
{
    private const char Ignored = 'X';
    private const char ClientDigit = 'Y';

    private VirtualAccountMask(string pattern) => Pattern = pattern;

    public string Pattern { get; }

    public string BankCode => Pattern.Substring(BankAccount.BankCodeStart, BankAccount.BankCodeLength);

    /// <exception cref="FormatException">
    /// The mask has an unknown format. Skipping it would report listed accounts as missing, so this fails loudly.
    /// </exception>
    public static VirtualAccountMask Parse(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        const int bankCodeEnd = BankAccount.BankCodeStart + BankAccount.BankCodeLength;
        var isValid = pattern.Length == BankAccount.Length
            && pattern[..BankAccount.BankCodeStart].All(c => c == Ignored)
            && pattern[BankAccount.BankCodeStart..bankCodeEnd].All(char.IsAsciiDigit)
            && pattern[bankCodeEnd..].All(c => c is Ignored or ClientDigit);

        return isValid
            ? new VirtualAccountMask(pattern)
            : throw new FormatException($"'{pattern}' is not a valid virtual account mask.");
    }

    /// <summary>Keeps the client's digits of the account and replaces the ignored ones with X.</summary>
    /// <exception cref="ArgumentException">The account belongs to a different bank code.</exception>
    public string Apply(BankAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (account.BankCode != BankCode)
        {
            throw new ArgumentException($"The mask is for bank code {BankCode}, not {account.BankCode}.", nameof(account));
        }

        return string.Create(Pattern.Length, (Pattern, account.Digits), static (result, source) =>
        {
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = source.Pattern[i] == ClientDigit ? source.Digits[i] : source.Pattern[i];
            }
        });
    }
}
