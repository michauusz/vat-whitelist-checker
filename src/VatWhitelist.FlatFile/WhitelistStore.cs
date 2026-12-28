using System.Globalization;
using VatWhitelist.Core;

namespace VatWhitelist.FlatFile;

/// <summary>Gives the list for a day: from the disk when it is there, otherwise from the Ministry's server.</summary>
public sealed class WhitelistStore(FlatFileDownloader downloader, FlatFileOptions options)
{
    internal const string TemporaryExtension = ".part";

    private const string Prefix = "whitelist-";
    private const string IndexExtension = ".idx";

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    /// <exception cref="FlatFileUnavailableException">The list could not be downloaded.</exception>
    /// <exception cref="InvalidDataException">The downloaded list is damaged or has an unknown format.</exception>
    public async Task<WhitelistSnapshot> GetAsync(
        DateOnly date,
        CancellationToken cancellationToken = default,
        IProgress<ListProgress>? progress = null)
    {
        // A list that is ready does not have to wait for another one that is being downloaded.
        Directory.CreateDirectory(options.CacheDirectory);
        if (TryLoad(date) is { } ready)
        {
            return ready;
        }

        await _oneAtATime.WaitAsync(cancellationToken);
        try
        {
            // When two checks need the same list, the second one has waited for the first and finds it on the disk.
            return TryLoad(date) ?? await PrepareAsync(date, progress, cancellationToken);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private async Task<WhitelistSnapshot> PrepareAsync(
        DateOnly date,
        IProgress<ListProgress>? progress,
        CancellationToken cancellationToken)
    {
        // The random part lets two running programs prepare the same day without breaking each other's files.
        var archivePath = PathFor(date, $"-{Guid.NewGuid():N}{TemporaryExtension}");
        try
        {
            await downloader.DownloadAsync(date, archivePath, cancellationToken, progress);
            progress?.Report(new ListProgress(ListStep.Preparing));
            var snapshot = FlatFileArchive.Read(archivePath, cancellationToken);

            // The date is a part of every hash. With a wrong one, no account would be found.
            if (snapshot.Date != date)
            {
                throw new InvalidDataException($"The list for {date:yyyy-MM-dd} says it is for {snapshot.Date:yyyy-MM-dd}.");
            }

            var indexPath = PathFor(date, IndexExtension);
            WhitelistIndex.Save(snapshot, indexPath);
            DeleteOldFiles(except: indexPath);
            return snapshot;
        }
        finally
        {
            LocalFile.TryDelete(archivePath);
        }
    }

    private WhitelistSnapshot? TryLoad(DateOnly date) =>
        WhitelistIndex.TryLoad(PathFor(date, IndexExtension)) is { } saved && saved.Date == date ? saved : null;

    private string PathFor(DateOnly date, string suffix) =>
        Path.Combine(options.CacheDirectory, $"{Prefix}{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}{suffix}");

    private void DeleteOldFiles(string except)
    {
        // The name contains the date, so the order of names is the order of days.
        var oldLists = Directory.GetFiles(options.CacheDirectory, $"{Prefix}*{IndexExtension}")
            .Where(path => path != except)
            .OrderDescending(StringComparer.Ordinal)
            .Skip(options.KeptLists - 1);

        // Left by a program that was killed. Fresh ones may belong to a program that is still running.
        var abandoned = Directory.GetFiles(options.CacheDirectory, $"{Prefix}*{TemporaryExtension}")
            .Where(path => File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-1));

        foreach (var path in oldLists.Concat(abandoned))
        {
            LocalFile.TryDelete(path);
        }
    }
}
