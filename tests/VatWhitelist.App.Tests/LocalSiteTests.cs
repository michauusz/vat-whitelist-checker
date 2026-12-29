using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using VatWhitelist.App.CommandLine;
using VatWhitelist.App.Confirming;
using VatWhitelist.App.Web;
using VatWhitelist.Core.Tests;
using VatWhitelist.FlatFile;
using VatWhitelist.FlatFile.Tests;

namespace VatWhitelist.App.Tests;

/// <summary>The real local server, with a fake server instead of the Ministry's one.</summary>
public sealed class LocalSiteTests : IDisposable
{
    private const string SampleDay = "2019-11-21";
    private const string WrongPayments = "NIP;Konto\n1;2\n3;4";

    private static readonly (Nip Nip, BankAccount Account) Pair =
        OfficialSample.Pairs.First(pair => Nip.TryParse(pair.Nip.Digits, out _) && BankAccount.TryParse(pair.Account.Digits, out _));

    private readonly TemporaryFolder _folder = new();
    private readonly HttpClient _browser = new();

    public void Dispose()
    {
        _browser.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task Page_HasEverythingItNeeds()
    {
        await using var site = await StartAsync();

        var page = await _browser.GetStringAsync(site.Address, TestContext.Current.CancellationToken);

        page.Should().Contain("data-max-megabytes=\"50\"").And.NotContain("{{");
        (await GetAsync(site, "app.js")).Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
        (await GetAsync(site, "style.css")).Content.Headers.ContentType!.MediaType.Should().Be("text/css");
    }

    [Fact]
    public async Task Today_ChangesWhileTheProgramIsRunning()
    {
        var clock = new ChangeableClock { Now = new DateTimeOffset(2026, 12, 27, 22, 30, 0, TimeSpan.Zero) };
        await using var site = await StartAsync(clock: clock);

        (await TodayAsync()).Should().Be("2026-12-27");
        clock.Now = clock.Now.AddHours(1);
        (await TodayAsync()).Should().Be("2026-12-28");

        async Task<string?> TodayAsync() =>
            await _browser.GetFromJsonAsync<string>(new Uri(site.Address, "today"), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Page_AddressWithoutTheLastSlash_IsCorrected()
    {
        await using var site = await StartAsync();

        var page = await _browser.GetAsync(site.Address.AbsoluteUri.TrimEnd('/'), TestContext.Current.CancellationToken);

        page.RequestMessage!.RequestUri.Should().Be(site.Address);
    }

    [Fact]
    public async Task Check_LargerFile_IsNotWrittenToTheTemporaryFolder()
    {
        await using var site = await StartAsync();
        var created = new List<string?>();
        using var watcher = new FileSystemWatcher(Path.GetTempPath(), "ASPNETCORE_*");
        watcher.Created += (_, change) => created.Add(change.Name);
        watcher.EnableRaisingEvents = true;

        await WaitAsync(site, await StartCheckAsync(site, $"{WrongPayments}\n{new string('x', 2_000_000)};1"));
        await Task.Delay(200, TestContext.Current.CancellationToken);

        created.Should().BeEmpty();
    }

    [Fact]
    public async Task Check_Cancelled_StopsTheDownloadAndSaysSo()
    {
        await using var site = await StartAsync(new FakeServer(FakeServer.Sends(new InterruptedStream(new byte[1000], goesSilent: true))));
        var id = await StartCheckAsync(site, WrongPayments);
        await WaitAsync(site, id, state => state.GetProperty("step").GetString() == "downloading");

        var answer = await _browser.DeleteAsync(new Uri(site.Address, $"checks/{id}"), TestContext.Current.CancellationToken);
        var state = await WaitAsync(site, id);

        answer.StatusCode.Should().Be(HttpStatusCode.NoContent);
        state.GetProperty("step").GetString().Should().Be("failed");
        state.GetProperty("error").GetString().Should().StartWith("Przerwano");
        (await _browser.DeleteAsync(new Uri(site.Address, $"checks/{Guid.NewGuid()}"), TestContext.Current.CancellationToken)).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Program_StoppedDuringADownload_LeavesNoUnfinishedFile()
    {
        var site = await StartAsync(new FakeServer(FakeServer.Sends(new InterruptedStream(new byte[1000], goesSilent: true))));
        await WaitAsync(site, await StartCheckAsync(site, WrongPayments), state => state.GetProperty("step").GetString() == "downloading");
        Directory.GetFiles(_folder["lists"]).Should().ContainSingle();

        await site.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Directory.GetFiles(_folder["lists"]).Should().BeEmpty();
    }

    [Fact]
    public async Task Address_IsLocalAndDifferentEveryTime()
    {
        await using var first = await StartAsync();
        await using var second = await StartAsync();

        first.Address.Host.Should().Be("127.0.0.1");
        first.Address.AbsolutePath.Should().MatchRegex("^/[0-9a-f]{32}/$").And.NotBe(second.Address.AbsolutePath);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/app.js")]
    [InlineData("/checks")]
    [InlineData("/00000000000000000000000000000000/")]
    public async Task Request_WithoutTheKey_FindsNothing(string path)
    {
        await using var site = await StartAsync();

        (await _browser.GetAsync(new Uri(site.Address, path), TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _browser.PostAsync(new Uri(site.Address, path), null, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Answers_ForbidOtherWebsitesAndCaching()
    {
        await using var site = await StartAsync();

        var headers = (await GetAsync(site, string.Empty)).Headers;

        headers.GetValues("Content-Security-Policy").Single().Should().Contain("default-src 'none'").And.NotContain("unsafe");
        headers.GetValues("Referrer-Policy").Should().Equal("no-referrer");
        headers.CacheControl!.NoStore.Should().BeTrue();
        headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task Check_CorrectFile_GivesTheResultAndTheReport()
    {
        await using var site = await StartAsync();
        var file = $"Firma;NIP;Konto\nA;{Pair.Nip};{Pair.Account}\n<b>B</b>;5260250274;{Pair.Account}\nC;x;";

        var id = await StartCheckAsync(site, file);
        var state = await WaitAsync(site, id);

        state.GetProperty("step").GetString().Should().Be("done");
        state.GetProperty("fileName").GetString().Should().Be("przelewy.csv");
        var result = state.GetProperty("result");
        result.GetProperty("listDate").GetString().Should().Be(SampleDay);
        Numbers(result).Should().Be((3, 1, 1, 1));
        result.GetProperty("nipColumn").GetString().Should().Be("2 „NIP”");
        result.GetProperty("accountColumn").GetString().Should().Be("3 „Konto”");
        result.GetProperty("problems").EnumerateArray().Select(problem => (problem.GetProperty("line").GetInt32(), problem.GetProperty("status").GetString()))
            .Should().Equal((3, "notListed"), (4, "invalidData"));

        var report = await GetAsync(site, $"checks/{id}/report");
        report.Content.Headers.ContentDisposition!.FileName.Should().Be($"przelewy-raport-{SampleDay}.csv");
        var text = await report.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        text.Should().Contain("Firma;NIP;Konto;Wynik").And.Contain("NA LIŚCIE;Podatnik VAT czynny.");
    }

    [Fact]
    public async Task Check_SeveralAccountColumns_AsksAndAcceptsTheAnswer()
    {
        await using var site = await StartAsync();
        var file = $"NIP;Rachunek nadawcy;Rachunek odbiorcy\n{Pair.Nip};1;{Pair.Account}";

        var answer = await PostAsync(site, file);
        var question = await answer.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        answer.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        question.GetProperty("message").GetString().Should().Contain("kilka kolumn z kontem").And.NotContain("--");
        question.GetProperty("chooseNip").GetBoolean().Should().BeFalse();
        question.GetProperty("chooseAccount").GetBoolean().Should().BeTrue();
        question.GetProperty("columns").EnumerateArray().Select(column => (column.GetProperty("number").GetInt32(), column.GetProperty("name").GetString()))
            .Should().Equal((1, "NIP"), (2, "Rachunek nadawcy"), (3, "Rachunek odbiorcy"));

        var state = await WaitAsync(site, await StartCheckAsync(site, file, ("accountColumn", "3")));
        Numbers(state.GetProperty("result")).Should().Be((1, 1, 0, 0));
    }

    [Fact]
    public async Task Check_NipColumnChosen_IsUsed()
    {
        await using var site = await StartAsync();

        var id = await StartCheckAsync(site, $"NIP nabywcy;NIP sprzedawcy;Konto\n1;{Pair.Nip};{Pair.Account}", ("nipColumn", "2"), ("accountColumn", ""));

        Numbers((await WaitAsync(site, id)).GetProperty("result")).Should().Be((1, 1, 0, 0));
    }

    [Theory]
    [InlineData("", "pusty")]
    [InlineData("NIP;Konto\n", "nie ma żadnych przelewów")]
    [InlineData("PK\u0003\u0004", "plik Excela")]
    public async Task Check_WrongFile_IsExplainedWithoutADownload(string file, string message)
    {
        var ministry = new FakeServer();
        await using var site = await StartAsync(ministry);

        var answer = await PostAsync(site, file);

        answer.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await MessageAsync(answer)).Should().Contain(message);
        ministry.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("21.11.2019")]
    [InlineData("11/21/2019")]
    public async Task Check_WrongDate_IsExplained(string date)
    {
        await using var site = await StartAsync();

        (await MessageAsync(await PostAsync(site, WrongPayments, date))).Should().Contain("Wybierz dzień");
    }

    [Fact]
    public async Task Check_VeryLargeFile_IsNotAccepted()
    {
        await using var site = await StartAsync();

        // The server may answer or just break the connection, both are fine.
        try
        {
            (await PostAsync(site, new string('a', 52 * 1024 * 1024))).StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        }
        catch (HttpRequestException)
        {
        }
    }

    [Fact]
    public async Task Check_NoFile_IsExplained()
    {
        await using var site = await StartAsync();
        using var form = new MultipartFormDataContent { { new StringContent(SampleDay), "date" } };

        var answer = await _browser.PostAsync(new Uri(site.Address, "checks"), form, TestContext.Current.CancellationToken);

        (await MessageAsync(answer)).Should().Contain("Wybierz plik");
    }

    [Fact]
    public async Task Check_ListNotAvailable_FailsWithAnExplanationAndNoReport()
    {
        await using var site = await StartAsync(new FakeServer(FakeServer.Answers(HttpStatusCode.NotFound)));

        var id = await StartCheckAsync(site, WrongPayments);
        var state = await WaitAsync(site, id);

        state.GetProperty("step").GetString().Should().Be("failed");
        state.GetProperty("error").GetString().Should().Contain("nie ma listy");
        (await GetAsync(site, $"checks/{id}/report")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Check_UnexpectedError_DoesNotLeaveThePageWaiting()
    {
        await using var site = await StartAsync(new FakeServer(_ => throw new NotSupportedException("surprise")));

        var state = await WaitAsync(site, await StartCheckAsync(site, WrongPayments));

        state.GetProperty("error").GetString().Should().Contain("Nieoczekiwany błąd").And.Contain("surprise");
    }

    [Fact]
    public async Task Check_WhileTheListIsDownloaded_ShowsProgressAndSharesTheDownload()
    {
        var archive = TestArchive.Create();
        var ministry = new FakeServer(FakeServer.Sends(new PausedStream(archive, archive.Length / 2)));
        await using var site = await StartAsync(ministry);

        var first = await StartCheckAsync(site, WrongPayments);
        var progress = await WaitAsync(site, first, state => state.GetProperty("percent").ValueKind == JsonValueKind.Number && state.GetProperty("percent").GetInt32() > 0);
        var second = await StartCheckAsync(site, WrongPayments);

        progress.GetProperty("step").GetString().Should().Be("downloading");
        progress.GetProperty("percent").GetInt32().Should().BeInRange(45, 50);
        (await GetAsync(site, $"checks/{first}/report")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await StateAsync(site, second)).GetProperty("step").GetString().Should().Be("waiting");

        PausedStream.Continue();
        (await WaitAsync(site, first)).GetProperty("step").GetString().Should().Be("done");
        (await WaitAsync(site, second)).GetProperty("step").GetString().Should().Be("done");
        ministry.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Check_LongListOfProblems_ShowsTheBeginningAndTheRealNumber()
    {
        await using var site = await StartAsync();

        var id = await StartCheckAsync(site, $"NIP;Konto\n{string.Join('\n', Enumerable.Repeat("1;2", 250))}");
        var result = (await WaitAsync(site, id)).GetProperty("result");

        result.GetProperty("invalidData").GetInt32().Should().Be(250);
        result.GetProperty("problems").GetArrayLength().Should().Be(200);
    }

    [Fact]
    public async Task Check_ManyOneAfterAnother_ForgetsTheOldest()
    {
        await using var site = await StartAsync();
        var ids = new List<string>();
        for (var i = 0; i < 11; i++)
        {
            ids.Add(await StartCheckAsync(site, WrongPayments));
            await WaitAsync(site, ids[^1]);
        }

        (await GetAsync(site, $"checks/{ids[0]}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await GetAsync(site, $"checks/{ids[1]}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetAsync(site, $"checks/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Check_StillRunning_IsNotForgotten()
    {
        await using var site = await StartAsync(new FakeServer(FakeServer.Sends(new InterruptedStream(new byte[1000], goesSilent: true))));
        var running = await StartCheckAsync(site, WrongPayments);
        await WaitAsync(site, running, state => state.GetProperty("step").GetString() == "downloading");

        for (var i = 0; i < 12; i++)
        {
            var other = await StartCheckAsync(site, WrongPayments);
            await _browser.DeleteAsync(new Uri(site.Address, $"checks/{other}"), TestContext.Current.CancellationToken);
            await WaitAsync(site, other);
        }

        (await StateAsync(site, running)).GetProperty("step").GetString().Should().Be("downloading");
    }

    [Theory]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("on")]
    public async Task Check_WithoutConsent_SendsNothingFromTheFile(string confirm)
    {
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));
        await using var site = await StartAsync(ministry);

        var state = await WaitAsync(site, await StartCheckAsync(site, $"NIP;Konto\n{Pair.Nip};{Pair.Account}", ("confirm", confirm)));

        ministry.Questions.Should().BeEmpty();
        state.GetProperty("result").GetProperty("confirmations").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Check_WithConsent_ShowsTheAnswers()
    {
        await using var site = await StartAsync(new FakeMinistry((number, _) => number == 1 ? FakeMinistry.No(number) : FakeMinistry.Error(HttpStatusCode.TooManyRequests, "WL-191", "x")));
        var second = OfficialSample.Pairs.Last(pair => Nip.TryParse(pair.Nip.Digits, out _) && BankAccount.TryParse(pair.Account.Digits, out _));

        var id = await StartCheckAsync(site, $"NIP;Konto\n{Pair.Nip};{Pair.Account}\n{second.Nip};{second.Account}", ("confirm", "true"));
        var result = (await WaitAsync(site, id)).GetProperty("result");

        result.GetProperty("conflicting").GetInt32().Should().Be(1);
        result.GetProperty("problems")[0].GetProperty("status").GetString().Should().Be("conflicting");
        var confirmations = result.GetProperty("confirmations");
        confirmations.GetProperty("asked").GetInt32().Should().Be(2);
        confirmations.GetProperty("answered").GetInt32().Should().Be(1);
        confirmations.GetProperty("reasons").EnumerateArray().Single().GetString().Should().Contain("po północy");
        confirmations.GetProperty("savedIn").GetString().Should().StartWith(_folder["answers"]);
    }

    [Fact]
    public async Task Check_CancelledWhileConfirming_StillGivesTheReport()
    {
        await using var site = await StartAsync(new FakeMinistry((number, _) => FakeMinistry.No(number)));
        var id = await StartCheckAsync(site, $"NIP;Konto\n{string.Join('\n', ManyCorrectNips(500).Select(nip => $"{nip};{Pair.Account}"))}", ("confirm", "true"));
        var progress = await WaitAsync(site, id, state => state.GetProperty("step").GetString() == "confirming" && state.GetProperty("percent").GetInt32() > 0);

        await _browser.DeleteAsync(new Uri(site.Address, $"checks/{id}"), TestContext.Current.CancellationToken);
        var state = await WaitAsync(site, id);

        progress.GetProperty("percent").GetInt32().Should().BeLessThan(50);
        state.GetProperty("step").GetString().Should().Be("done");
        state.GetProperty("result").GetProperty("confirmations").GetProperty("answered").GetInt32().Should().BeInRange(1, 499);
        (await GetAsync(site, $"checks/{id}/report")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Program_WithoutACommand_OpensThePageAndStopsWhenAsked()
    {
        var opened = new TaskCompletionSource<Uri>();
        using var stop = new CancellationTokenSource();
        using var output = new StringWriter();
        var app = new CommandLineApp(output, output, _browser, TimeProvider.System, opened.SetResult);

        var program = app.RunAsync(["--data-folder", _folder["lists"]], stop.Token);
        var address = await opened.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        (await _browser.GetAsync(address, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        await stop.CancelAsync();

        (await program.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)).Should().Be(0);
        output.ToString().Should().Contain(address.AbsoluteUri);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Program_BrowserNotAvailableOrNotWanted_ShowsTheAddress(bool isWanted)
    {
        using var stop = new CancellationTokenSource();
        using var output = new SignallingWriter(isWanted ? "Nie udało się otworzyć przeglądarki" : "Ctrl+C");
        var isBrowserCalled = false;
        var app = new CommandLineApp(output, output, _browser, TimeProvider.System, _ =>
        {
            isBrowserCalled = true;
            throw new System.ComponentModel.Win32Exception();
        });

        var program = app.RunAsync(["--data-folder", _folder["lists"], .. isWanted ? Array.Empty<string>() : ["--no-browser"]], stop.Token);
        await output.Expected.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await stop.CancelAsync();
        await program.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        output.ToString().Should().Contain("http://127.0.0.1:");
        isBrowserCalled.Should().Be(isWanted);
    }

    private static (int Total, int Listed, int NotListed, int Invalid) Numbers(JsonElement result) =>
        (result.GetProperty("total").GetInt32(), result.GetProperty("listed").GetInt32(), result.GetProperty("notListed").GetInt32(), result.GetProperty("invalidData").GetInt32());

    private static IEnumerable<string> ManyCorrectNips(int count) =>
        Enumerable.Range(0, int.MaxValue).Select(i => $"{1234500000L + i}").Where(text => Nip.TryParse(text, out _)).Take(count);

    private static async Task<string?> MessageAsync(HttpResponseMessage answer) =>
        (await answer.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("message").GetString();

    private Task<LocalSite> StartAsync(HttpMessageHandler? ministry = null, TimeProvider? clock = null)
    {
        var options = new FlatFileOptions { CacheDirectory = _folder["lists"], RetryDelays = [] };
        var http = new HttpClient(ministry ?? new FakeServer(FakeServer.Sends(TestArchive.Create())));
        var apiOptions = new MinistryApiOptions { Pause = TimeSpan.FromMilliseconds(20) };
        var limit = new DailyLimit(_folder["api-usage.txt"], TimeProvider.System);
        return LocalSite.StartAsync(
            new WhitelistStore(new FlatFileDownloader(http, options), options),
            new Confirmer(new MinistryApi(http, limit, apiOptions), _folder["answers"], apiOptions, TimeProvider.System),
            clock ?? TimeProvider.System,
            TestContext.Current.CancellationToken);
    }

    private async Task<HttpResponseMessage> PostAsync(LocalSite site, string file, string date = SampleDay, params (string Name, string Value)[] choices)
    {
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(file)), "file", "przelewy.csv" },
            { new StringContent(date), "date" },
        };
        foreach (var (name, value) in choices)
        {
            form.Add(new StringContent(value), name);
        }

        return await _browser.PostAsync(new Uri(site.Address, "checks"), form, TestContext.Current.CancellationToken);
    }

    private async Task<string> StartCheckAsync(LocalSite site, string file, params (string Name, string Value)[] choices)
    {
        var answer = await PostAsync(site, file, SampleDay, choices);
        answer.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("id").GetString()!;
    }

    private async Task<HttpResponseMessage> GetAsync(LocalSite site, string path) =>
        await _browser.GetAsync(new Uri(site.Address, path), TestContext.Current.CancellationToken);

    private async Task<JsonElement> StateAsync(LocalSite site, string id) =>
        await _browser.GetFromJsonAsync<JsonElement>(new Uri(site.Address, $"checks/{id}"), TestContext.Current.CancellationToken);

    /// <summary>Asks like the page does, until the check is finished or in the wanted state.</summary>
    private async Task<JsonElement> WaitAsync(LocalSite site, string id, Func<JsonElement, bool>? isWanted = null)
    {
        isWanted ??= state => state.GetProperty("step").GetString() is "done" or "failed";
        for (var i = 0; i < 1000; i++)
        {
            var state = await StateAsync(site, id);
            if (isWanted(state))
            {
                return state;
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("The check has not reached the expected state.");
    }

    private sealed class ChangeableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Tells when the program has written the expected text.</summary>
    private sealed class SignallingWriter(string expected) : StringWriter
    {
        private readonly TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Expected => _written.Task;

        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            if (value?.Contains(expected, StringComparison.Ordinal) == true)
            {
                _written.TrySetResult();
            }
        }
    }

    /// <summary>Gives the first part of the content and waits before the rest.</summary>
    private sealed class PausedStream(byte[] content, int pauseAt) : MemoryStream(content)
    {
        private static readonly TaskCompletionSource Released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static void Continue() => Released.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position < pauseAt)
            {
                return await base.ReadAsync(buffer[..Math.Min(buffer.Length, pauseAt - (int)Position)], cancellationToken);
            }

            await Released.Task.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
}
