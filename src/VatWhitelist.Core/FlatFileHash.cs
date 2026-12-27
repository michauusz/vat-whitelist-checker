using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace VatWhitelist.Core;

/// <summary>
/// The hash used by the flat file: SHA-512 of date, NIP and account, repeated as many times as the file says.
/// </summary>
public static class FlatFileHash
{
    /// <summary>
    /// Computes the hash and returns its first 16 bytes.
    /// </summary>
    /// <remarks>
    /// A quarter of the hash is enough: with 4 million entries the chance that a wrong pair matches by accident
    /// is about 1 in 10^32, and the index is four times smaller.
    /// </remarks>
    /// <param name="date">The date from the header of the flat file.</param>
    /// <param name="nip">The taxpayer.</param>
    /// <param name="account">An account number, a masked account number, or empty for a taxpayer without accounts.</param>
    /// <param name="rounds">How many times to repeat the hash, from the header of the flat file.</param>
    public static UInt128 Compute(DateOnly date, Nip nip, string account, int rounds)
    {
        ArgumentNullException.ThrowIfNull(nip);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rounds);

        var input = string.Concat(date.ToString("yyyyMMdd", CultureInfo.InvariantCulture), nip.Digits, account);

        Span<byte> hash = stackalloc byte[SHA512.HashSizeInBytes];
        Span<byte> hex = stackalloc byte[SHA512.HashSizeInBytes * 2];
        SHA512.HashData(Encoding.ASCII.GetBytes(input), hash);

        // Every next round hashes the previous result written as lowercase hex text, not its raw bytes.
        for (var i = 1; i < rounds; i++)
        {
            Convert.TryToHexStringLower(hash, hex, out _);
            SHA512.HashData(hex, hash);
        }

        return ToKey(hash);
    }

    /// <summary>Converts a hash from the flat file (128 hex characters) to the same 16-byte form.</summary>
    /// <remarks>Takes UTF-8 bytes, because creating a string for each of 4 million hashes would be a waste.</remarks>
    /// <exception cref="FormatException">The text is not a SHA-512 hash.</exception>
    public static UInt128 Parse(ReadOnlySpan<byte> utf8Hex)
    {
        Span<byte> hash = stackalloc byte[SHA512.HashSizeInBytes];

        return utf8Hex.Length == hash.Length * 2 && Convert.FromHexString(utf8Hex, hash, out _, out _) == OperationStatus.Done
            ? ToKey(hash)
            : throw new FormatException($"'{Encoding.UTF8.GetString(utf8Hex)}' is not a SHA-512 hash.");
    }

    private static UInt128 ToKey(ReadOnlySpan<byte> hash) => BinaryPrimitives.ReadUInt128BigEndian(hash);
}
