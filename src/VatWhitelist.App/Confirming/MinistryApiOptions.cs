namespace VatWhitelist.App.Confirming;

public sealed record MinistryApiOptions
{
    public Uri BaseAddress { get; init; } = new("https://wykazpodatnikowvat.mf.gov.pl/api/");

    /// <summary>
    /// The time from one request to the next. The Ministry blocks programs that ask too fast, but does not say how fast that is.
    /// </summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>How long to wait before the only retry.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The time for all the questions about one file. The whole daily limit needs about 19 minutes, so only a server that hardly works
    /// needs more. Without this, a server that answers just before every timeout could keep the program busy for days.
    /// </summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromHours(2);
}
