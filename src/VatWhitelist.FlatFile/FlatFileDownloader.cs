using System.Globalization;
using System.Net;

namespace VatWhitelist.FlatFile;

/// <summary>Downloads the archive with the list for one day, about 250 MB.</summary>
public sealed class FlatFileDownloader(HttpClient http, FlatFileOptions options)
{
    /// <summary>Saves the archive under the given path. Temporary failures are retried from the beginning.</summary>
    /// <exception cref="FlatFileUnavailableException">The list is not there, or the server does not want to send it.</exception>
    public async Task DownloadAsync(
        DateOnly date,
        string path,
        CancellationToken cancellationToken = default,
        IProgress<ListProgress>? progress = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await DownloadOnceAsync(date, path, progress, cancellationToken);
                return;
            }
            catch (Exception e) when (IsTemporary(e, cancellationToken))
            {
                if (attempt == options.RetryDelays.Count)
                {
                    throw new FlatFileUnavailableException(
                        UnavailableReason.ConnectionFailed,
                        date,
                        $"The list for {date:yyyy-MM-dd} could not be downloaded. {e.Message}",
                        e);
                }
            }

            await Task.Delay(options.RetryDelays[attempt], cancellationToken);
        }
    }

    private async Task DownloadOnceAsync(
        DateOnly date,
        string path,
        IProgress<ListProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(AddressOf(date), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        switch (response.StatusCode)
        {
            case HttpStatusCode.NotFound:
                throw new FlatFileUnavailableException(
                    UnavailableReason.NotPublished,
                    date,
                    $"There is no list for {date:yyyy-MM-dd}. Lists are kept for about 30 days.");

            // According to the specification, the block lasts until about midnight, so trying again would not help.
            case HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests:
                throw new FlatFileUnavailableException(
                    UnavailableReason.Refused,
                    date,
                    "The server refused to send the list. The daily limit may be used up, try again after midnight.");
        }

        response.EnsureSuccessStatusCode();

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var target = LocalFile.WhenFree(() => File.Create(path));
        var total = response.Content.Headers.ContentLength;
        await CopyAsync(
            source,
            target,
            options.StallTimeout,
            downloaded => progress?.Report(new ListProgress(ListStep.Downloading, downloaded, total)),
            cancellationToken);
    }

    /// <summary>
    /// Copies the content and gives up when nothing comes for too long. HttpClient.Timeout does not cover this part,
    /// so without it a broken connection could hang forever.
    /// </summary>
    internal static async Task CopyAsync(
        Stream source,
        Stream target,
        TimeSpan stallTimeout,
        Action<long> onProgress,
        CancellationToken cancellationToken)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var buffer = new byte[80 * 1024];
        var copied = 0L;
        onProgress(copied);

        while (true)
        {
            int read;
            try
            {
                stall.CancelAfter(stallTimeout);
                read = await source.ReadAsync(buffer, stall.Token);

                // A slow disk is not a silent server, so the time of the write below does not count.
                stall.CancelAfter(Timeout.InfiniteTimeSpan);
            }
            catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"The server sent nothing for {stallTimeout.TotalSeconds:0} seconds.", e);
            }
            catch (IOException e)
            {
                // Only a failed read is worth a retry. A failed write means a full disk, and that must not look like a network error.
                throw new HttpRequestException("The connection was broken.", e);
            }

            if (read == 0)
            {
                return;
            }

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            copied += read;
            onProgress(copied);
        }
    }

    private Uri AddressOf(DateOnly date) =>
        new($"{options.BaseAddress.AbsoluteUri.TrimEnd('/')}/{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.7z");

    /// <summary>HttpClient reports its own timeout as a cancellation, so the token tells who has cancelled.</summary>
    private static bool IsTemporary(Exception e, CancellationToken cancellationToken) =>
        e is HttpRequestException or TimeoutException
        || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested);
}
