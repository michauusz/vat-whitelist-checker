using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using VatWhitelist.Core;

namespace VatWhitelist.FlatFile;

/// <summary>
/// The list saved in a compact form. Reading it takes a fraction of a second, reading the original archive about half a minute.
/// </summary>
/// <remarks>
/// Layout: version, date, rounds, three counts, active hashes, exempt hashes, masks, SHA-256 of everything before it.
/// Numbers are written the way the processor keeps them, because the file never leaves the computer.
/// </remarks>
public static class WhitelistIndex
{
    private const int Version = 1;
    private const int HashSize = 16;

    /// <summary>Saves the list. Other programs see the whole file or no file, never a part of it.</summary>
    public static void Save(WhitelistSnapshot snapshot, string path)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var masks = snapshot.Masks.ToList();
        int[] header =
        [
            Version,
            snapshot.Date.DayNumber,
            snapshot.HashRounds,
            snapshot.ActiveHashes.Length,
            snapshot.ExemptHashes.Length,
            masks.Count,
        ];

        var temporaryPath = $"{path}-{Guid.NewGuid():N}{WhitelistStore.TemporaryExtension}";
        try
        {
            using (var file = File.Create(temporaryPath))
            using (var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                Write(MemoryMarshal.AsBytes<int>(header));
                Write(MemoryMarshal.AsBytes(snapshot.ActiveHashes));
                Write(MemoryMarshal.AsBytes(snapshot.ExemptHashes));
                Write(Encoding.ASCII.GetBytes(string.Concat(masks.Select(mask => mask.Pattern))));
                file.Write(sha256.GetHashAndReset());

                void Write(ReadOnlySpan<byte> bytes)
                {
                    file.Write(bytes);
                    sha256.AppendData(bytes);
                }
            }

            LocalFile.WhenFree(() =>
            {
                File.Move(temporaryPath, path, overwrite: true);
                return path;
            });
        }
        finally
        {
            LocalFile.TryDelete(temporaryPath);
        }
    }

    /// <summary>
    /// Reads a saved list. Returns <c>null</c> when it is missing, damaged or saved by another version of the program:
    /// in all these cases it has to be prepared again.
    /// </summary>
    public static WhitelistSnapshot? TryLoad(string path)
    {
        byte[] file;
        try
        {
            file = LocalFile.WhenFree(() => File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        var headerSize = 6 * sizeof(int);
        if (file.Length < headerSize + SHA256.HashSizeInBytes)
        {
            return null;
        }

        var content = file.AsSpan(..^SHA256.HashSizeInBytes);
        var checksum = file.AsSpan(content.Length);
        if (!SHA256.HashData(content).AsSpan().SequenceEqual(checksum))
        {
            return null;
        }

        var header = MemoryMarshal.Cast<byte, int>(content[..headerSize]);
        if (header[0] != Version)
        {
            return null;
        }

        var activeSize = header[3] * HashSize;
        var exemptSize = header[4] * HashSize;
        var active = content.Slice(headerSize, activeSize);
        var exempt = content.Slice(headerSize + activeSize, exemptSize);
        var masks = Encoding.ASCII.GetString(content[(headerSize + activeSize + exemptSize)..]);

        return new WhitelistSnapshot(
            DateOnly.FromDayNumber(header[1]),
            header[2],
            MemoryMarshal.Cast<byte, UInt128>(active).ToArray(),
            MemoryMarshal.Cast<byte, UInt128>(exempt).ToArray(),
            masks.Chunk(BankAccount.Length).Select(pattern => VirtualAccountMask.Parse(new string(pattern))));
    }
}
