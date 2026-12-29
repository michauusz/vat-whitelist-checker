using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using VatWhitelist.Core;

namespace VatWhitelist.App.Confirming;

/// <summary>The API does not answer the question.</summary>
/// <param name="message">What happened, in Polish, for the user.</param>
/// <param name="isTemporary">Whether asking again in a moment makes sense.</param>
/// <param name="innerException">The cause, if there is one.</param>
internal sealed class MinistryApiException(string message, bool isTemporary, Exception? innerException = null)
    : Exception(message, innerException)
{
    public bool IsTemporary { get; } = isTemporary;
}

/// <summary>
/// Asks the Ministry's API about one account. This is the only place that sends numbers from the user's file anywhere,
/// so it also guards the pace and the daily limit: no request can go around them.
/// </summary>
internal sealed class MinistryApi(HttpClient http, DailyLimit limit, MinistryApiOptions options)
{
    private const string UnknownFormat = "Odpowiedź ministerstwa ma nieznany format. Możliwe, że API się zmieniło albo sieć zasłania stronę ministerstwa.";

    // The Ministry does not know the past of this one taxpayer. It comes as a server error, but asking again would not help.
    private const string NoHistoryCode = "WL-197";

    // The register is being updated, or has just been.
    private static readonly string[] TemporaryCodes = ["WL-195", "WL-196"];

    // Several files can be checked at once, and for the Ministry they are all one computer.
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private long? _lastRequest;

    /// <exception cref="MinistryApiException">There is no answer, and the reason is not this particular payment.</exception>
    public async Task<Confirmation> CheckAsync(Nip nip, BankAccount account, DateOnly date, CancellationToken cancellationToken)
    {
        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var address = new Uri($"{options.BaseAddress.AbsoluteUri.TrimEnd('/')}/check/nip/{nip.Digits}/bank-account/{account.Digits}?date={day}");

        await _oneAtATime.WaitAsync(cancellationToken);
        try
        {
            if (_lastRequest is { } last && options.Pause - Stopwatch.GetElapsedTime(last) is var pause && pause > TimeSpan.Zero)
            {
                await Task.Delay(pause, cancellationToken);
            }

            TakeFromLimit();
            _lastRequest = Stopwatch.GetTimestamp();
            return await SendAsync(address, cancellationToken);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private void TakeFromLimit()
    {
        try
        {
            if (!limit.TryTake())
            {
                throw new MinistryApiException(
                    $"Program wysłał już dziś ministerstwu {DailyLimit.Requests} zapytań. Więcej mogłoby zablokować dostęp do północy.", isTemporary: false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new MinistryApiException(
                "Program nie może zapisać liczby wysłanych zapytań, a bez tego mógłby przekroczyć dzienny limit.", isTemporary: false, e);
        }
    }

    private async Task<Confirmation> SendAsync(Uri address, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Timeout);
        try
        {
            using var response = await http.GetAsync(address, timeout.Token);

            // JSON is always UTF-8. Reading it as text would trust the encoding from the header, and fail when nobody knows it.
            var body = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(timeout.Token)).TrimStart('\uFEFF');
            return Read(response.StatusCode, body);
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new MinistryApiException("Serwer ministerstwa nie odpowiada.", isTemporary: true, e);
        }
    }

    private static Confirmation Read(HttpStatusCode status, string body) => status switch
    {
        HttpStatusCode.OK => ReadAnswer(body),
        HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden =>
            throw new MinistryApiException("Ministerstwo nie przyjmuje dziś więcej zapytań z tego komputera. Spróbuj po północy.", isTemporary: false),
        _ => ReadError(status, body),
    };

    private static Confirmation ReadAnswer(string body)
    {
        var result = Parse<AnswerDto>(body)?.Result;
        bool? isAssigned = result?.AccountAssigned switch
        {
            "TAK" => true,
            "NIE" => false,
            _ => null,
        };

        // Anything else must not be taken for a "no", and even less for a "yes".
        return isAssigned is not null && !string.IsNullOrWhiteSpace(result!.RequestId)
            ? new Confirmation(isAssigned, result.RequestId, result.RequestDateTime, Problem: null)
            : throw new MinistryApiException(UnknownFormat, isTemporary: false);
    }

    /// <summary>
    /// Tells apart a refusal of this one question, for example because the date is too old, and a problem of the whole server.
    /// The Ministry explains both in Polish.
    /// </summary>
    private static Confirmation ReadError(HttpStatusCode status, string body)
    {
        var isRefusal = status == HttpStatusCode.BadRequest;
        if (Parse<ErrorDto>(body) is not { Code: { } code, Message: { } message })
        {
            throw isRefusal
                ? new MinistryApiException(UnknownFormat, isTemporary: false)
                : new MinistryApiException($"Serwer ministerstwa zgłosił błąd {(int)status}.", isTemporary: true);
        }

        var explanation = $"{message} ({code})";
        return code == NoHistoryCode || (isRefusal && !TemporaryCodes.Contains(code))
            ? Confirmation.Missing(explanation)
            : throw new MinistryApiException(explanation, isTemporary: true);
    }

    private static T? Parse<T>(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private sealed record AnswerDto(ResultDto? Result);

    private sealed record ResultDto(string? AccountAssigned, string? RequestId, string? RequestDateTime);

    private sealed record ErrorDto(string? Code, string? Message);
}
