namespace VatWhitelist.FlatFile;

public enum ListStep
{
    /// <summary>The archive is being downloaded.</summary>
    Downloading,

    /// <summary>The archive is being unpacked, verified and saved as an index.</summary>
    Preparing,
}

/// <summary>What happens when the list is not on the disk yet. It takes from half a minute to a few minutes.</summary>
/// <param name="Step">The current step.</param>
/// <param name="DownloadedBytes">How much has been downloaded so far.</param>
/// <param name="TotalBytes">The size of the archive, when the server gives it.</param>
public readonly record struct ListProgress(ListStep Step, long DownloadedBytes = 0, long? TotalBytes = null);
