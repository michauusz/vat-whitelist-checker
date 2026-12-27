using System.Diagnostics;

namespace VatWhitelist.FlatFile;

/// <summary>
/// File operations that survive antivirus and backup programs, which like to open every new file for a moment.
/// </summary>
internal static class LocalFile
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(4);

    /// <summary>Runs the operation, and tries again for a few seconds when the file is in use.</summary>
    public static T WhenFree<T>(Func<T> operation)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return operation();
            }
            catch (Exception e) when (IsInUse(e) && Stopwatch.GetElapsedTime(started) < Limit)
            {
                // Random, so that programs waiting for the same file do not try all at the same moment.
                Thread.Sleep(Random.Shared.Next(20, 100));
            }
        }
    }

    /// <summary>
    /// Deletes the file if possible. It is only cleaning, so a failure must not replace the result or the error of the real work.
    /// The file stays until the next cleaning.
    /// </summary>
    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Windows reports a file in use as one of two errors, depending on the operation.</summary>
    private static bool IsInUse(Exception e) =>
        e is UnauthorizedAccessException or (IOException and not (FileNotFoundException or DirectoryNotFoundException));
}
