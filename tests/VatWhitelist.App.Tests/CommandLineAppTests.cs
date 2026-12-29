using System.Net;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using VatWhitelist.App.CommandLine;
using VatWhitelist.Core.Tests;
using VatWhitelist.FlatFile;
using VatWhitelist.FlatFile.Tests;

namespace VatWhitelist.App.Tests;

/// <summary>The whole program, with the official test data and a fake server instead of the Ministry's one.</summary>
public sealed class CommandLineAppTests : IDisposable
{
    private const string SampleDay = "2019-11-21";
    private const string DefaultReport = $"przelewy-raport-{SampleDay}.csv";

    private static readonly List<(Nip Nip, BankAccount Account)> CorrectPairs =
        [.. OfficialSample.Pairs.Where(pair => Nip.TryParse(pair.Nip.Digits, out _) && BankAccount.TryParse(pair.Account.Digits, out _))];

    private readonly TemporaryFolder _folder = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Check_EveryAccountListed_ReturnsZero()
    {
        SaveFile($"NIP;Konto\n{string.Join('\n', CorrectPairs.Select(pair => $"{pair.Nip};{pair.Account}"))}");

        (await RunAsync()).Should().Be(0);

        CorrectPairs.Should().HaveCountGreaterThan(10);
        _output.ToString().Should().MatchRegex($@"NA LIŚCIE\s+{CorrectPairs.Count}\s").And.NotContain("Do wyjaśnienia");
        _error.ToString().Should().BeEmpty();
    }

    [Fact]
    public async Task Check_MixedFile_ReturnsTwoAndExplainsEveryRowInTheReport()
    {
        var (nip, account) = CorrectPairs[0];
        SaveFile($"Zestawienie\nNazwa;NIP;Konto\n\"Łódź; oddział\";{nip};{account}\nŹle;{nip};39102055610000370202959089\nBrak;5260250274;{account};uwaga\n");

        (await RunAsync()).Should().Be(2);

        var groups = $"PL{account.Digits[..2]} {account.Digits[2..6]} {account.Digits[6..10]} {account.Digits[10..14]} {account.Digits[14..18]} {account.Digits[18..22]} {account.Digits[22..]}";
        var report = await ReadAsync(DefaultReport);
        report.Should().HaveCount(5);
        report[0].Should().Be("Zestawienie;;;");
        report[1].Should().Be("Nazwa;NIP;Konto;;Wynik;Wyjaśnienie;Sprawdzony numer;Lista z dnia");
        report[2].Should().Be($"\"Łódź; oddział\";{nip};{account};;NA LIŚCIE;Podatnik VAT czynny.;{groups};{SampleDay}");
        report[3].Should().Be($"Źle;{nip};39102055610000370202959089;;BŁĘDNE DANE;Numer konta jest błędny (literówka albo zła długość).;;{SampleDay}");
        report[4].Should().StartWith($"Brak;5260250274;{account};uwaga;BRAK NA LIŚCIE;").And.EndWith($";{groups};{SampleDay}");
        _output.ToString().Should().Contain("wiersz 4:").And.Contain("wiersz 5:").And.NotContain("wiersz 3:");
    }

    [Theory]
    [InlineData("NIP,Konto\n1,2")]
    [InlineData("NIP\tKonto\n1\t2")]
    public async Task Check_Report_IsAlwaysReadableInPolishExcel(string file)
    {
        SaveFile(file);

        await RunAsync();

        (await ReadAsync(DefaultReport))[0].Should().StartWith("NIP;Konto;Wynik;");
    }

    [Fact]
    public async Task Check_Summary_ShowsTheNumberOfPaymentsAndTheColumns()
    {
        SaveFile("NIP;Rachunek nadawcy;Rachunek odbiorcy\n1;2;3\n1;2;3\n1;2;3");

        await RunAsync(["--account-column", "3"]);

        _output.ToString().Should().Contain("sprawdzone przelewy: 3\n".ReplaceLineEndings()).And.Contain("NIP 1 „NIP”, konto 3 „Rachunek odbiorcy”");
    }

    [Fact]
    public async Task Check_FileOpenInExcel_IsRead()
    {
        SaveFile("NIP;Konto\n1;2");
        using var excel = new FileStream(_folder["przelewy.csv"], FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

        (await RunAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Check_FileLockedCompletely_IsExplainedInPolish()
    {
        SaveFile("NIP;Konto\n1;2");
        using var other = new FileStream(_folder["przelewy.csv"], FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        (await RunAsync()).Should().Be(1);

        _error.ToString().Should().Contain("otwarty w innym programie");
    }

    [Fact]
    public async Task Check_ReportCreatedInTheMeantime_IsNotOverwritten()
    {
        SaveFile("NIP;Konto\n1;2");
        var server = new FakeServer(token =>
        {
            File.WriteAllText(_folder[DefaultReport], "somebody else");
            return FakeServer.Sends(TestArchive.Create())(token);
        });

        await RunAsync(server: server);

        (await ReadAsync(DefaultReport)).Should().Equal("somebody else");
        _folder.FileNames.Should().BeEquivalentTo("przelewy.csv", DefaultReport, $"przelewy-raport-{SampleDay}-2.csv");
    }

    [Fact]
    public async Task Check_ChosenReport_ReplacesTheOldOne()
    {
        SaveFile("NIP;Konto\n1;2");
        await File.WriteAllTextAsync(_folder["wynik.csv"], "old", TestContext.Current.CancellationToken);

        await RunAsync(["--output", _folder["wynik.csv"]]);

        (await ReadAsync("wynik.csv")).Should().HaveCount(2);
    }

    [Fact]
    public async Task Check_ChosenReportTakenInTheMeantime_IsSavedUnderAnotherNameAndIsAFailure()
    {
        SaveFile("NIP;Konto\n1;2");
        var server = new FakeServer(token =>
        {
            // A folder with this name cannot be replaced by a file. It works the same on Windows and Linux.
            Directory.CreateDirectory(_folder["wynik.csv"]);
            return FakeServer.Sends(TestArchive.Create())(token);
        });

        (await RunAsync(["--output", _folder["wynik.csv"]], server)).Should().Be(1);

        _error.ToString().Should().Contain("Nie udało się zastąpić pliku").And.Contain(_folder["wynik-2.csv"]);
        _output.ToString().Should().Contain(_folder["wynik-2.csv"]);
        _folder.FileNames.Should().BeEquivalentTo("przelewy.csv", "wynik-2.csv");
    }

    [Fact]
    public async Task Check_ReportCannotBeWritten_TellsWhereTheAnswersAre()
    {
        var (nip, account) = CorrectPairs[0];
        SaveFile($"NIP;Konto\n{nip};{account}");
        Directory.CreateDirectory(_folder["raporty"]);
        var ministry = new FakeMinistry((number, _) =>
        {
            Directory.Delete(_folder["raporty"]);
            return FakeMinistry.Yes(number);
        });

        (await RunAsync(["--confirm", "--output", _folder["raporty/wynik.csv"]], ministry)).Should().Be(1);

        _error.ToString().Should().Contain("Nie udało się zapisać raportu").And.Contain("nie przepadły");
        File.ReadAllText(Directory.GetFiles(_folder["lists"], "potwierdzenia-*.csv").Single()).Should().Contain("c1KKk-1");
    }

    [Fact]
    public async Task Check_OldReportOpenInExcel_IsExplainedBeforeTheDownload()
    {
        SaveFile("NIP;Konto\n1;2");
        using var excel = new FileStream(_folder["wynik.csv"], FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var server = new FakeServer();

        (await RunAsync(["--output", _folder["wynik.csv"]], server)).Should().Be(1);

        _error.ToString().Should().Contain("Nie można zastąpić pliku").And.Contain("Excelu");
        server.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    public async Task Check_OutputThatIsNotAFile_IsExplainedBeforeTheDownload(string path)
    {
        SaveFile("NIP;Konto\n1;2");
        var server = new FakeServer();

        (await RunAsync(["--output", path], server)).Should().Be(1);

        _error.ToString().Should().Contain("--output");
        server.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Check_Report_HasASignatureSoThatExcelShowsPolishLetters()
    {
        SaveFile("NIP;Konto\n1;2");

        await RunAsync();

        var report = await File.ReadAllBytesAsync(_folder[DefaultReport], TestContext.Current.CancellationToken);
        report.Should().StartWith([0xEF, 0xBB, 0xBF]);
    }

    [Fact]
    public async Task Check_SecondTime_KeepsTheFirstReportAndDoesNotDownloadAgain()
    {
        SaveFile("NIP;Konto\n1;2");
        await RunAsync();
        await File.WriteAllTextAsync(_folder[DefaultReport], "my notes", TestContext.Current.CancellationToken);

        await RunAsync(server: new FakeServer());

        (await ReadAsync(DefaultReport)).Should().Equal("my notes");
        (await ReadAsync($"przelewy-raport-{SampleDay}-2.csv")).Should().HaveCount(2);
    }

    [Fact]
    public async Task Check_ChosenReportAndColumns_AreUsed()
    {
        var (nip, account) = CorrectPairs[0];
        SaveFile($"NIP;Konto nadawcy;Konto odbiorcy\n{nip};1;{account}");

        var code = await RunAsync(["--output", _folder["wynik.csv"], "--account-column", "Konto odbiorcy"]);

        code.Should().Be(0);
        _folder.FileNames.Should().Contain("wynik.csv").And.NotContain(DefaultReport);
    }

    [Fact]
    public async Task Check_ReportInPlaceOfTheFile_IsRefused()
    {
        SaveFile("NIP;Konto\n1;2");

        (await RunAsync(["--output", _folder["przelewy.csv"]])).Should().Be(1);

        (await ReadAsync("przelewy.csv")).Should().Equal("NIP;Konto", "1;2");
    }

    [Fact]
    public async Task Check_MissingFolderForTheReport_IsReportedBeforeTheDownload()
    {
        SaveFile("NIP;Konto\n1;2");
        var server = new FakeServer();

        (await RunAsync(["--output", _folder["missing/raport.csv"]], server)).Should().Be(1);

        _error.ToString().Should().StartWith("Nie ma folderu na raport");
        server.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Firma;Kwota\nA;1", "*Nie wiem, w których kolumnach*")]
    [InlineData("NIP;Konto\n", "*nie ma żadnych przelewów*")]
    [InlineData("", "*pusty*")]
    public async Task Check_WrongFile_IsReportedBeforeTheDownload(string file, string message)
    {
        SaveFile(file);
        var server = new FakeServer();

        (await RunAsync(server: server)).Should().Be(1);

        _error.ToString().Should().Match(message);
        server.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("NIP;Konto;Konto 2\n1;2;3", "--account-column 3", "--nip-column")]
    [InlineData("NIP 1;NIP 2;Konto\n1;2;3", "--nip-column 2", "--account-column")]
    [InlineData("Firma;Kwota\nA;1", "--nip-column 2 --account-column 3", "zzz")]
    public async Task Check_ColumnsNotObvious_SaysWhichOptionToUse(string file, string option, string notNeeded)
    {
        SaveFile(file);

        (await RunAsync()).Should().Be(1);

        _error.ToString().Should().Contain(option).And.Contain("Kolumny w pliku: 1 „").And.NotContain(notNeeded);
    }

    [Fact]
    public async Task Check_WithoutConfirm_SendsNothingFromTheFile()
    {
        var (nip, account) = CorrectPairs[0];
        SaveFile($"NIP;Konto\n{nip};{account}");
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        (await RunAsync(server: ministry)).Should().Be(0);

        ministry.Questions.Should().BeEmpty();
        (await ReadAsync(DefaultReport))[0].Should().EndWith(";Lista z dnia");
        _output.ToString().Should().NotContain("Odpowiedzi ministerstwa");
    }

    [Fact]
    public async Task Check_WithConfirm_AddsTheAnswersToTheReport()
    {
        var (nip, account) = CorrectPairs[0];
        SaveFile($"NIP;Konto\n{nip};{account}\n1;2");
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        (await RunAsync(["--confirm", "--api-address", "https://example.test/api"], ministry)).Should().Be(2);

        ministry.Questions.Single().AbsoluteUri.Should().StartWith("https://example.test/api/check/nip/");
        var report = await ReadAsync(DefaultReport);
        report[0].Should().EndWith(";Lista z dnia;Odpowiedź ministerstwa;Identyfikator zapytania;Data odpowiedzi");
        report[1].Should().EndWith($";{SampleDay};TAK;c1KKk-1;28-12-2026 17:05:55");
        report[2].Should().EndWith($";{SampleDay};;;");
        _output.ToString().Should().Contain("Odpowiedzi ministerstwa: 1 z 1").And.MatchRegex(@"w pliku .*potwierdzenia-\d{4}-\d\d-\d\d\.csv").And.Contain("Zachowaj raport").And.NotContain("RÓŻNE");
    }

    [Fact]
    public async Task Check_ConfirmationMissing_ReturnsTwoAndGivesTheReason()
    {
        var (nip, account) = CorrectPairs[0];
        SaveFile($"NIP;Konto\n{nip};{account}");
        var ministry = new FakeMinistry((_, _) => FakeMinistry.Error(HttpStatusCode.TooManyRequests, "WL-191", "x"));

        (await RunAsync(["--confirm"], ministry)).Should().Be(2);

        (await ReadAsync(DefaultReport))[1].Should().Contain(";NA LIŚCIE;").And.Contain(";BRAK: Ministerstwo nie przyjmuje");
        _output.ToString().Should().Contain("0 z 1").And.Contain("Bez odpowiedzi: Ministerstwo nie przyjmuje").And.Contain("Nie zastępuje potwierdzenia").And.NotContain("Identyfikatory zapytań");
    }

    [Fact]
    public async Task Check_MinistrySaysNo_IsShownAsAConflict()
    {
        var (nip, account) = CorrectPairs[0];
        SaveFile($"NIP;Konto\n{nip};{account}");

        (await RunAsync(["--confirm"], new FakeMinistry((number, _) => FakeMinistry.No(number)))).Should().Be(2);

        _output.ToString().Should().MatchRegex(@"RÓŻNE ODPOWIEDZI\s+1").And.Contain("odpowiada NIE");
    }

    [Fact]
    public async Task Check_CancelledWhileConfirming_StillWritesTheReport()
    {
        SaveFile($"NIP;Konto\n{string.Join('\n', CorrectPairs.Select(pair => $"{pair.Nip};{pair.Account}"))}");
        using var cancellation = new CancellationTokenSource();
        var ministry = new FakeMinistry((number, _) =>
        {
            if (number == 2)
            {
                cancellation.Cancel();
            }

            return FakeMinistry.Yes(number);
        });

        (await RunAsync(["--confirm"], ministry, cancellationToken: cancellation.Token)).Should().Be(2);

        var report = await ReadAsync(DefaultReport);
        report[1].Should().Contain(";TAK;c1KKk-1;");
        report[^1].Should().Contain("BRAK: Przerwano");
    }

    [Fact]
    public async Task Check_InterruptedStep_LeavesNoPercentOnTheScreen()
    {
        SaveFile("NIP;Konto\n1;2");
        var options = new FlatFileOptions { CacheDirectory = _folder["lists"], RetryDelays = [] };
        using var http = new HttpClient(new FakeServer(FakeServer.Answers(HttpStatusCode.NotFound)));
        var store = new WhitelistStore(new FlatFileDownloader(http, options), options);
        var progress = new ConsoleProgress(_output, canRewriteLine: true);
        ((IProgress<ListProgress>)progress).Report(new ListProgress(ListStep.Downloading, 38, 100));
        var command = new CheckCommand(_output, _error, store, confirmer: null, progress);

        var check = () => command.RunAsync(_folder["przelewy.csv"], new DateOnly(2019, 11, 21), null, null, null, TestContext.Current.CancellationToken);

        await check.Should().ThrowAsync<FlatFileUnavailableException>();
        _output.ToString().Should().Contain("38%").And.EndWith("\r     \r");
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Check_FolderNotWritable_IsExplainedBeforeTheDownload()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses Windows permissions.");
        SaveFile("NIP;Konto\n1;2");
        var folder = Directory.CreateDirectory(_folder["archiwum"]);
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        var access = folder.GetAccessControl();
        access.AddAccessRule(deny);
        folder.SetAccessControl(access);
        var server = new FakeServer();

        (await RunAsync(["--output", Path.Combine(folder.FullName, "raport.csv")], server)).Should().Be(1);

        _error.ToString().Should().Contain("Nie można zapisać raportu w folderze").And.Contain("--output");
        server.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Check_MissingFile_IsExplained()
    {
        (await RunAsync()).Should().Be(1);

        _error.ToString().Should().StartWith("Nie ma takiego pliku");
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "*nie ma listy na dzień 2019-11-21*")]
    [InlineData(HttpStatusCode.Forbidden, "*odmówił*")]
    public async Task Check_ListNotAvailable_IsExplainedAndGivesNoReport(HttpStatusCode status, string message)
    {
        SaveFile("NIP;Konto\n1;2");

        (await RunAsync(server: new FakeServer(FakeServer.Answers(status)))).Should().Be(1);

        _error.ToString().Should().Match(message);
        _folder.FileNames.Should().Equal("przelewy.csv");
    }

    [Fact]
    public async Task Check_DamagedList_IsExplainedAndGivesNoReport()
    {
        SaveFile("NIP;Konto\n1;2");

        (await RunAsync(server: new FakeServer(FakeServer.Sends("<html>"u8.ToArray())))).Should().Be(1);

        _error.ToString().Should().Contain("Nic nie zostało sprawdzone");
        _folder.FileNames.Should().Equal("przelewy.csv");
    }

    [Theory]
    [InlineData("21.11.2019")]
    [InlineData("2019-11-21")]
    public async Task Check_PolishAndIsoDates_AreAccepted(string date)
    {
        SaveFile("NIP;Konto\n1;2");
        var server = CreateServer();

        await RunAsync(server: server, date: date);

        server.Requests.Single().AbsolutePath.Should().EndWith("/20191121.7z");
    }

    [Theory]
    [InlineData("11/21/2019")]
    [InlineData("jutro")]
    [InlineData("2019-02-30")]
    public async Task Check_OtherDates_AreRefused(string date)
    {
        SaveFile("NIP;Konto\n1;2");
        var server = CreateServer();

        (await RunAsync(server: server, date: date)).Should().Be(1);

        _error.ToString().Should().Contain("to nie jest data");
        server.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("2019-11-20T22:59:00Z", "20191120")]
    [InlineData("2019-11-20T23:01:00Z", "20191121")]
    [InlineData("2019-07-01T22:01:00Z", "20190702")]
    public async Task Check_WithoutDate_UsesTodayInPoland(string now, string expected)
    {
        SaveFile("NIP;Konto\n1;2");
        var server = new FakeServer(FakeServer.Answers(HttpStatusCode.NotFound));

        await RunAsync(server: server, date: null, clock: new FixedClock(DateTimeOffset.Parse(now)));

        server.Requests.Single().AbsolutePath.Should().EndWith($"/{expected}.7z");
    }

    [Fact]
    public async Task Check_OtherAddress_IsUsed()
    {
        SaveFile("NIP;Konto\n1;2");
        var server = CreateServer();

        await RunAsync(["--list-address", "https://example.test/lists"], server);

        server.Requests.Should().Equal(new Uri("https://example.test/lists/20191121.7z"));
    }

    [Fact]
    public async Task Check_LongListOfProblems_IsShortenedOnTheScreenOnly()
    {
        SaveFile($"NIP;Konto\n{string.Join('\n', Enumerable.Repeat("1;2", 25))}");

        await RunAsync();

        _output.ToString().Should().Contain("wiersz 21:").And.NotContain("wiersz 22:").And.Contain("jeszcze 5");
        (await ReadAsync(DefaultReport)).Should().HaveCount(26);
    }

    [Fact]
    public async Task Check_Cancelled_GivesNoReport()
    {
        SaveFile("NIP;Konto\n1;2");
        using var cancellation = new CancellationTokenSource();
        var server = new FakeServer(token =>
        {
            cancellation.Cancel();
            return FakeServer.NeverAnswers(token);
        });

        (await RunAsync(server: server, cancellationToken: cancellation.Token)).Should().Be(1);

        _error.ToString().Should().StartWith("Przerwano");
        _folder.FileNames.Should().Equal("przelewy.csv");
    }

    private static FakeServer CreateServer() => new(FakeServer.Sends(TestArchive.Create()));

    private async Task<int> RunAsync(
        string[]? options = null,
        HttpMessageHandler? server = null,
        string? date = SampleDay,
        TimeProvider? clock = null,
        CancellationToken? cancellationToken = null)
    {
        using var http = new HttpClient(server ?? CreateServer(), disposeHandler: false);
        string[] dateOption = date is null ? [] : ["--date", date];

        return await new CommandLineApp(_output, _error, http, clock ?? TimeProvider.System, _ => { }).RunAsync(
            ["check", _folder["przelewy.csv"], "--data-folder", _folder["lists"], .. dateOption, .. options ?? []],
            cancellationToken ?? TestContext.Current.CancellationToken);
    }

    private void SaveFile(string text) => File.WriteAllText(_folder["przelewy.csv"], text, Encoding.UTF8);

    private Task<string[]> ReadAsync(string name) => File.ReadAllLinesAsync(_folder[name], TestContext.Current.CancellationToken);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
