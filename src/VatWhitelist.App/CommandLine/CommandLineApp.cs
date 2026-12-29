using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using VatWhitelist.App.Confirming;
using VatWhitelist.App.Csv;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <summary>Describes the commands and turns errors into messages for the user.</summary>
public sealed class CommandLineApp(TextWriter output, TextWriter error, HttpClient http, TimeProvider clock, Action<Uri> openBrowser)
{
    /// <summary>
    /// 0: every account is on the list, 1: the file could not be checked, 2: some payments need attention.
    /// Scripts can rely on it.
    /// </summary>
    public const int AllListed = 0;
    public const int Failed = 1;
    public const int NeedsAttention = 2;

    private const string NipColumnOption = "--nip-column";
    private const string AccountColumnOption = "--account-column";

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy"];

    // After Ctrl+C the library ends the program in 2 seconds, but a report that somebody looks at can need longer to be saved.
    private static readonly TimeSpan SavingTime = TimeSpan.FromSeconds(30);

    public Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        var configuration = new InvocationConfiguration { Output = output, Error = error, ProcessTerminationTimeout = SavingTime };
        return CreateRootCommand().Parse(args).InvokeAsync(configuration, cancellationToken);
    }

    private RootCommand CreateRootCommand()
    {
        var dataFolder = new Option<string>("--data-folder")
        {
            Description = "Folder na pobrane listy, około 60 MB każda, i odpowiedzi ministerstwa.",
            HelpName = "folder",
            DefaultValueFactory = _ => DefaultDataFolder(),
            Recursive = true,
        };
        var address = new Option<Uri?>("--list-address")
        {
            Description = "Adres folderu z plikami ministerstwa, gdyby się zmienił.",
            HelpName = "adres",
            CustomParser = ParseAddress,
            Recursive = true,
        };
        var apiAddress = new Option<Uri?>("--api-address")
        {
            Description = "Adres API ministerstwa, gdyby się zmienił.",
            HelpName = "adres",
            CustomParser = ParseAddress,
            Recursive = true,
        };
        var noBrowser = new Option<bool>("--no-browser") { Description = "Nie otwieraj przeglądarki, tylko pokaż adres strony." };

        WhitelistStore CreateStore(ParseResult result)
        {
            var options = new FlatFileOptions { CacheDirectory = result.GetRequiredValue(dataFolder) };
            if (result.GetValue(address) is { } otherAddress)
            {
                options = options with { BaseAddress = otherAddress };
            }

            return new WhitelistStore(new FlatFileDownloader(http, options), options);
        }

        Confirmer CreateConfirmer(ParseResult result)
        {
            var options = result.GetValue(apiAddress) is { } otherAddress ? new MinistryApiOptions { BaseAddress = otherAddress } : new MinistryApiOptions();
            var folder = result.GetRequiredValue(dataFolder);
            var limit = new DailyLimit(Path.Combine(folder, "api-usage.txt"), clock);
            return new Confirmer(new MinistryApi(http, limit, options), folder, options, clock);
        }

        var root = new RootCommand(
            "Sprawdza konta kontrahentów na białej liście podatników VAT. NIP-y i konta nie opuszczają tego komputera, chyba że poprosisz o potwierdzenia. Bez żadnej komendy otwiera stronę w przeglądarce.")
        {
            CreateCheckCommand(CreateStore, CreateConfirmer), noBrowser, dataFolder, address, apiAddress,
        };
        root.SetAction((result, cancellationToken) => ReportErrorsAsync(() =>
            new OpenPageCommand(output, CreateStore(result), CreateConfirmer(result), clock, openBrowser).RunAsync(!result.GetValue(noBrowser), cancellationToken)));
        return root;
    }

    private Command CreateCheckCommand(Func<ParseResult, WhitelistStore> createStore, Func<ParseResult, Confirmer> createConfirmer)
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
        var nipColumn = new Option<string?>(NipColumnOption)
        {
            Description = "Nazwa lub numer kolumny z NIP-em, gdy program sam jej nie znajdzie.",
            HelpName = "kolumna",
        };
        var accountColumn = new Option<string?>(AccountColumnOption)
        {
            Description = "Nazwa lub numer kolumny z kontem, gdy program sam jej nie znajdzie.",
            HelpName = "kolumna",
        };
        var confirm = new Option<bool>("--confirm")
        {
            Description = "Poproś ministerstwo o identyfikator zapytania dla każdego konta. Wysyła do niego NIP-y i numery kont z pliku.",
        };

        var check = new Command("check", "Sprawdza wszystkie konta z pliku CSV i zapisuje raport.")
        {
            file, date, report, nipColumn, accountColumn, confirm,
        };
        check.SetAction((result, cancellationToken) => ReportErrorsAsync(() =>
            new CheckCommand(output, error, createStore(result), result.GetValue(confirm) ? createConfirmer(result) : null, ShowProgress()).RunAsync(
                result.GetRequiredValue(file),
                result.GetValue(date) ?? PolishCalendar.Today(clock),
                result.GetValue(report),
                result.GetValue(nipColumn),
                result.GetValue(accountColumn),
                cancellationToken)));
        return check;
    }

    /// <summary>Errors that should not happen are not caught. They are shown with all the details.</summary>
    private async Task<int> ReportErrorsAsync(Func<Task<int>> action)
    {
        try
        {
            return await action();
        }
        catch (ColumnChoiceException e)
        {
            await error.WriteLineAsync(ExplainWithOptions(e));
            return Failed;
        }
        catch (Exception e) when (UserMessages.Explain(e) is { } message)
        {
            await error.WriteLineAsync(message);
            return Failed;
        }
    }

    private static string ExplainWithOptions(ColumnChoiceException e)
    {
        string?[] options =
        [
            e.ExampleNip is { } nip ? $"{NipColumnOption} {nip}" : null,
            e.ExampleAccount is { } account ? $"{AccountColumnOption} {account}" : null,
        ];
        var columns = string.Join(", ", e.Columns.Select(column => $"{column.Number} „{column.Name}”"));

        return $"""
            {e.Message}
            Podaj numer właściwej kolumny, na przykład: {string.Join(' ', options.OfType<string>())}
            Kolumny w pliku: {columns}
            """;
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
