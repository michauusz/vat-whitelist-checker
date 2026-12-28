using VatWhitelist.FlatFile;

namespace VatWhitelist.App;

internal static class UserMessages
{
    /// <summary>Returns <c>null</c> for errors that should not happen.</summary>
    public static string? Explain(Exception exception) => exception switch
    {
        InputException e => e.Message,
        FlatFileUnavailableException { Reason: UnavailableReason.NotPublished } e =>
            $"Ministerstwo nie ma listy na dzień {e.Date:yyyy-MM-dd}. Są tylko listy z około 30 ostatnich dni. Wybierz inny dzień.",
        FlatFileUnavailableException { Reason: UnavailableReason.Refused } =>
            "Serwer ministerstwa odmówił wysłania listy. Możliwe, że wyczerpał się dzienny limit. Spróbuj po północy.",
        FlatFileUnavailableException e =>
            $"Nie udało się pobrać listy ministerstwa. Sprawdź połączenie z internetem i spróbuj ponownie. ({e.InnerException?.Message})",
        InvalidDataException e =>
            $"Pobrana lista jest uszkodzona albo ministerstwo zmieniło jej format. Nic nie zostało sprawdzone. ({e.Message})",
        OperationCanceledException => "Przerwano. Raport nie powstał.",
        IOException or UnauthorizedAccessException => $"Nie udało się odczytać albo zapisać pliku. ({exception.Message})",
        _ => null,
    };

    /// <summary>The same, with a message also for errors that should not happen.</summary>
    public static string ExplainAny(Exception exception) => Explain(exception) ?? $"Nieoczekiwany błąd programu: {exception.Message}";
}
