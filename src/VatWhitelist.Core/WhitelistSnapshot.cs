using System.Collections.Frozen;

namespace VatWhitelist.Core;

/// <summary>The white list for one day, ready for lookups. Immutable, so many threads can use it at the same time.</summary>
public sealed class WhitelistSnapshot
{
    private readonly UInt128[] _active;
    private readonly UInt128[] _exempt;
    private readonly FrozenDictionary<string, VirtualAccountMask[]> _masksByBankCode;

    /// <param name="date">The date from the header of the flat file. It is a part of every hash.</param>
    /// <param name="hashRounds">The number of hash rounds from the header of the flat file.</param>
    /// <param name="active">Hashes of active taxpayers, in any order.</param>
    /// <param name="exempt">Hashes of exempt taxpayers, in any order.</param>
    /// <param name="masks">Masks of virtual accounts.</param>
    public WhitelistSnapshot(
        DateOnly date,
        int hashRounds,
        IEnumerable<UInt128> active,
        IEnumerable<UInt128> exempt,
        IEnumerable<VirtualAccountMask> masks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hashRounds);

        Date = date;
        HashRounds = hashRounds;
        _active = ToSortedArray(active);
        _exempt = ToSortedArray(exempt);
        _masksByBankCode = masks.GroupBy(mask => mask.BankCode).ToFrozenDictionary(group => group.Key, group => group.ToArray());
    }

    /// <summary>The day this list is valid for.</summary>
    public DateOnly Date { get; }

    /// <summary>How many times every hash was repeated.</summary>
    public int HashRounds { get; }

    /// <summary>Hashes of active taxpayers, sorted.</summary>
    public ReadOnlySpan<UInt128> ActiveHashes => _active;

    /// <summary>Hashes of exempt taxpayers, sorted.</summary>
    public ReadOnlySpan<UInt128> ExemptHashes => _exempt;

    /// <summary>Masks of virtual accounts, of all banks.</summary>
    public IEnumerable<VirtualAccountMask> Masks => _masksByBankCode.Values.SelectMany(masks => masks);

    /// <summary>Checks whether the account is on the list for this NIP.</summary>
    public WhitelistCheck Check(Nip nip, BankAccount account)
    {
        ArgumentNullException.ThrowIfNull(nip);
        ArgumentNullException.ThrowIfNull(account);

        var status = Find(nip, account.Digits);
        if (status != TaxpayerStatus.Unknown)
        {
            return new WhitelistCheck(true, status);
        }

        // A bank can have several masks and nothing says which one applies, so all of them have to be tried.
        foreach (var mask in _masksByBankCode.GetValueOrDefault(account.BankCode, []))
        {
            status = Find(nip, mask.Apply(account));
            if (status != TaxpayerStatus.Unknown)
            {
                return new WhitelistCheck(true, status, mask);
            }
        }

        // A taxpayer without any account is stored as a hash of the NIP alone.
        return new WhitelistCheck(false, Find(nip, account: string.Empty));
    }

    private TaxpayerStatus Find(Nip nip, string account)
    {
        var hash = FlatFileHash.Compute(Date, nip, account, HashRounds);

        if (Array.BinarySearch(_active, hash) >= 0)
        {
            return TaxpayerStatus.Active;
        }

        return Array.BinarySearch(_exempt, hash) >= 0 ? TaxpayerStatus.Exempt : TaxpayerStatus.Unknown;
    }

    private static UInt128[] ToSortedArray(IEnumerable<UInt128> hashes)
    {
        var sorted = hashes.ToArray();
        Array.Sort(sorted);
        return sorted;
    }
}
