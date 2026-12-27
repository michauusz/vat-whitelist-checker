namespace VatWhitelist.FlatFile;

public enum UnavailableReason
{
    /// <summary>There is no list for this day: it is too early, or the day is older than about 30 days.</summary>
    NotPublished,

    /// <summary>The server refuses to send more files, usually until midnight.</summary>
    Refused,

    /// <summary>The server or the network fails, also after retries.</summary>
    ConnectionFailed,
}

/// <summary>The list could not be downloaded.</summary>
public sealed class FlatFileUnavailableException(
    UnavailableReason reason,
    DateOnly date,
    string message,
    Exception? innerException = null) : Exception(message, innerException)
{
    public UnavailableReason Reason { get; } = reason;

    public DateOnly Date { get; } = date;
}
