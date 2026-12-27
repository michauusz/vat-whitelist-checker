using System.Security.Cryptography;
using SharpCompress.Archives.SevenZip;
using VatWhitelist.Core;

namespace VatWhitelist.FlatFile;

/// <summary>Reads the downloaded 7z archive: the JSON file and its checksum.</summary>
public static class FlatFileArchive
{
    /// <summary>Unpacks the list in memory, block by block. Nothing is written to the disk.</summary>
    /// <exception cref="InvalidDataException">The archive is damaged or has unexpected content.</exception>
    public static WhitelistSnapshot Read(string path, CancellationToken cancellationToken = default)
    {
        using var file = LocalFile.WhenFree(() => File.OpenRead(path));
        if (!SevenZipArchive.IsSevenZipFile(file))
        {
            throw new InvalidDataException("The downloaded file is not a 7z archive. The server may have returned an error page.");
        }

        file.Position = 0;

        try
        {
            return Read(file, cancellationToken);
        }
        // Damaged data makes the library fail in many ways, for example with IndexOutOfRangeException.
        catch (Exception e) when (e is not (InvalidDataException or OperationCanceledException))
        {
            throw new InvalidDataException($"The archive is damaged. {e.Message}", e);
        }
    }

    internal static WhitelistSnapshot Read(Stream file, CancellationToken cancellationToken)
    {
        WhitelistSnapshot? snapshot = null;
        string? actualChecksum = null;
        string? publishedChecksum = null;

        // One pass through all entries. Opening them one by one could unpack the 500 MB twice.
        using var archive = SevenZipArchive.OpenArchive(file);
        using var reader = archive.ExtractAllEntries();
        while (reader.MoveToNextEntry())
        {
            var name = reader.Entry.Key ?? string.Empty;
            if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                using var content = reader.OpenEntryStream();
                using var sha512 = SHA512.Create();
                using var hashed = new CryptoStream(content, sha512, CryptoStreamMode.Read);
                try
                {
                    snapshot = FlatFileReader.Read(hashed, cancellationToken);
                }
                catch
                {
                    // Without this, closing the stream would first unpack the rest of the file, for up to half a minute.
                    reader.Cancel();
                    throw;
                }

                actualChecksum = Convert.ToHexString(sha512.Hash!);
            }
            else if (name.EndsWith(".sha512sum", StringComparison.OrdinalIgnoreCase))
            {
                using var content = new StreamReader(reader.OpenEntryStream());
                publishedChecksum = content.ReadToEnd();
            }
        }

        if (snapshot is null || actualChecksum is null || publishedChecksum is null)
        {
            throw new InvalidDataException("The archive should contain a JSON file and its checksum.");
        }

        return publishedChecksum.Contains(actualChecksum, StringComparison.OrdinalIgnoreCase)
            ? snapshot
            : throw new InvalidDataException("The checksum of the list does not match. The file is damaged.");
    }
}
