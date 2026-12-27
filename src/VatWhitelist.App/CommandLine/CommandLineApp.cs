using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <summary>Describes the commands and turns errors into messages for the user.</summary>
public sealed class CommandLineApp(TextWriter output, TextWriter error, HttpClient http, TimeProvider clock)
{
    /// <summary>
    /// 0: every account is on the list, 1: the file could not be checked, 2: some payments need attention.
    /// Scripts can rely on it.
    /// </summary>
    public const int AllListed = 0;
    public const int Failed = 1;
    public const int NeedsAttention = 2;

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy"];

    public Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        var configuration = new InvocationConfiguration { Output = output, Error = error };
        return CreateRootCommand().Parse(args).InvokeAsync(configuration, cancellationToken);
    }

    private RootCommand CreateRootCommand()
    {
        var file = new Argument<string>("plik.csv") { Description = "Plik z NIP-ami i numerami kont." };
        var date = new Option<DateOnly?>("--date")
        {
            Description = "Dzień, na który sprawdzić konta, np. 2026-12-24. Domyślnie dzisiaj.",
            HelpName = "data",
            CustomParser = ParseDate,
        };
        var report = new Option<string?>("--output")
        {
            Description = "Gdzie zapisać raport. Domyślnie obok pliku.",
            HelpName = "raport.csv",
        };
        var nipColumn = new Option<string?>("--nip-column")
        {
            Description = "Nazwa lub numer kolumny z NIP-em, gdy program sam jej nie znajdzie.",
            HelpName = "kolumna",
        };
        var accountColumn = new Option<string?>("--account-column")
        {
            Description = "Nazwa lub numer kolumny z kontem, gdy program sam jej nie znajdzie.",
            HelpName = "kolumna",
        };
        var dataFolder = new Option<string>("--data-folder")
        {
            Description = "Folder na pobrane listy, około 60 MB każda.",
            HelpName = "folder",
            DefaultValueFactory = _ => DefaultDataFolder(),
        };
        var address = new Option<Uri?>("--list-address")
        {
            Description = "Adres folderu z plikami ministerstwa, gdyby się zmienił.",
            HelpName = "adres",
            CustomParser = ParseAddress,
        };

        var check = new Command("check", "Sprawdza wszystkie konta z pliku CSV i zapisuje raport.")
        {
            file, date, report, nipColumn, accountColumn, dataFolder, address,
        };
        check.SetAction((result, cancellationToken) => ReportErrorsAsync(() =>
        {
            var options = new FlatFileOptions { CacheDirectory = result.GetRequiredValue(dataFolder) };
            if (result.GetValue(address) is { } otherAddress)
            {
                options = options with { BaseAddress = otherAddress };
            }

            var command = new CheckCommand(output, new WhitelistStore(new FlatFileDownloader(http, options), options), ShowProgress());
            return command.RunAsync(
                result.GetRequiredValue(file),
                result.GetValue(date) ?? TodayInPoland(),
                result.GetValue(report),
                result.GetValue(nipColumn),
                result.GetValue(accountColumn),
                cancellationToken);
        }));

        return new RootCommand("Sprawdza konta kontrahentów na białej liście podatników VAT. NIP-y i konta nie opuszczają tego komputera.")
        {
            check,
        };
    }

    private async Task<int> ReportErrorsAsync(Func<Task<int>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception e) when (Explain(e) is { } message)
        {
            await error.WriteLineAsync(message);
            return Failed;
        }
    }

    /// <summary>Returns <c>null</c> for errors that should not happen. Those are shown with all the details.</summary>
    private static string? Explain(Exception exception) => exception switch
    {
        InputException e => e.Message,
        FlatFileUnavailableException { Reason: UnavailableReason.NotPublished } e =>
            $"Ministerstwo nie ma listy na dzień {e.Date:yyyy-MM-dd}. Są tylko listy z około 30 ostatnich dni. Inny dzień wybierzesz przez --date.",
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

    /// <summary>The list is valid for a day in Poland, also when the computer is somewhere else.</summary>
    private DateOnly TodayInPoland()
    {
        var poland = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), poland).DateTime);
    }

    private ConsoleProgress ShowProgress() => new(output, canRewriteLine: output == Console.Out && !Console.IsOutputRedirected);

    private static string DefaultDataFolder() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
            "vat-whitelist-checker");

    /// <summary>Only two formats, because 03.04.2026 means April in Poland and March on a computer with American settings.</summary>
    private static DateOnly? ParseDate(ArgumentResult result)
    {
        if (DateOnly.TryParseExact(result.Tokens[0].Value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        result.AddError($"„{result.Tokens[0].Value}” to nie jest data. Wpisz ją tak: 2026-12-24.");
        return null;
    }

    private static Uri? ParseAddress(ArgumentResult result)
    {
        if (Uri.TryCreate(result.Tokens[0].Value, UriKind.Absolute, out var address) && address.Scheme is "https" or "http")
        {
            return address;
        }

        result.AddError($"„{result.Tokens[0].Value}” to nie jest adres internetowy.");
        return null;
    }
}
