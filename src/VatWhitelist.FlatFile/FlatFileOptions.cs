namespace VatWhitelist.FlatFile;

public sealed record FlatFileOptions
{
    /// <summary>Where the prepared lists are kept. One list takes about 60 MB.</summary>
    public required string CacheDirectory { get; init; }

    /// <summary>The folder with the daily files. The Ministry changed it in October 2026, so it can be set.</summary>
    public Uri BaseAddress { get; init; } = new("https://wykazpodatnikowvat.mf.gov.pl/plikplaski/");

    /// <summary>How long to wait before every next attempt. The number of delays is the number of retries.</summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; init; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)];

    /// <summary>How long the server can send nothing before the attempt is given up.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How many lists to keep. Older ones are deleted when a new one is added.</summary>
    public int KeptLists { get; init; } = 5;
}
