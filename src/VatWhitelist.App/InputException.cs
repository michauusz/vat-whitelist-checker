namespace VatWhitelist.App;

/// <summary>A problem that the user can fix. The message is shown to them, so it is in Polish.</summary>
public sealed class InputException(string message) : Exception(message);
