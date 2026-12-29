using System.Diagnostics;
using System.Net;
using VatWhitelist.App.Confirming;
using VatWhitelist.FlatFile.Tests;

namespace VatWhitelist.App.Tests;

public sealed class ConfirmerTests : IDisposable
{
    private const string Company = "1810004094";
    private const string OtherCompany = "5260250274";
    private const string Account = "39102055610000370202959088";

    private static readonly DateOnly Today = new(2026, 12, 28);
    private static readonly MinistryApiOptions Fast = new() { Pause = TimeSpan.Zero, RetryDelay = TimeSpan.Zero };

    private readonly TemporaryFolder _folder = new();
    private readonly FixedClock _clock = new() { Now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero) };

    private string LimitPath => _folder["limit/api-usage.txt"];

    private string AnswersPath => Path.Combine(_folder["answers"], "potwierdzenia-2026-12-28.csv");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Confirm_AsksForTheDayAndKeepsTheIdentifier()
    {
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        var payment = (await ConfirmAsync(ministry, Payment(PaymentStatus.Listed))).Single();

        ministry.Questions.Should().Equal(
            new Uri($"https://wykazpodatnikowvat.mf.gov.pl/api/check/nip/{Company}/bank-account/{Account}?date=2026-12-28"));
        payment.Status.Should().Be(PaymentStatus.Listed);
        payment.Confirmation.Should().Be(new Confirmation(true, "c1KKk-1", "28-12-2026 17:05:55", null));
    }

    [Fact]
    public async Task Confirm_SameAccountTwiceAndWrongNumbers_AreNotAskedAbout()
    {
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        var payments = await ConfirmAsync(
            ministry, Payment(PaymentStatus.Listed), new CheckedPayment(new CsvRow(2, []), PaymentStatus.InvalidData, "x"), Payment(PaymentStatus.Listed));

        ministry.Questions.Should().ContainSingle();
        payments.Select(payment => payment.Confirmation?.RequestId).Should().Equal("c1KKk-1", null, "c1KKk-1");
    }

    [Theory]
    [InlineData(PaymentStatus.Listed, TaxpayerStatus.Active, true, PaymentStatus.Listed, "before")]
    [InlineData(PaymentStatus.Listed, TaxpayerStatus.Active, false, PaymentStatus.Conflicting, "*odpowiada NIE*wyszukiwarce*")]
    [InlineData(PaymentStatus.NotListed, TaxpayerStatus.Unknown, false, PaymentStatus.NotListed, "before")]
    [InlineData(PaymentStatus.NotListed, TaxpayerStatus.Unknown, true, PaymentStatus.Conflicting, "*odpowiada TAK*wyszukiwarce*")]
    [InlineData(PaymentStatus.Listed, TaxpayerStatus.Exempt, true, PaymentStatus.Listed, "before")]
    [InlineData(PaymentStatus.Listed, TaxpayerStatus.Exempt, false, PaymentStatus.Listed, "before*tylko konta podatników czynnych*")]
    [InlineData(PaymentStatus.NotListed, TaxpayerStatus.Exempt, true, PaymentStatus.Conflicting, "*odpowiada TAK*")]
    public async Task Confirm_DifferentAnswerThanTheList_IsNeverHidden(
        PaymentStatus before, TaxpayerStatus taxpayer, bool isAssigned, PaymentStatus after, string explanation)
    {
        var ministry = new FakeMinistry((number, _) => isAssigned ? FakeMinistry.Yes(number) : FakeMinistry.No(number));

        var payment = (await ConfirmAsync(ministry, Payment(before, taxpayer: taxpayer))).Single();

        payment.Status.Should().Be(after);
        payment.Explanation.Should().Match(explanation);
    }

    [Fact]
    public async Task Confirm_QuestionRefused_ShowsTheReasonAndAsksAboutTheNextOne()
    {
        var ministry = new FakeMinistry((number, _) => number == 1
            ? FakeMinistry.Error(HttpStatusCode.BadRequest, "WL-118", "Data sprzed zakresu rejestru.")
            : FakeMinistry.Yes(number));

        var payments = await ConfirmAsync(ministry, Payment(PaymentStatus.Listed), Payment(PaymentStatus.Listed, OtherCompany));

        payments[0].Status.Should().Be(PaymentStatus.Listed);
        payments[0].Confirmation!.Problem.Should().Be("Data sprzed zakresu rejestru. (WL-118)");
        payments[1].Confirmation!.IsAssigned.Should().BeTrue();

        // A refusal is not an answer, so it is not saved as one.
        File.ReadAllLines(AnswersPath).Should().HaveCount(2);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Confirm_LimitUsedUp_StopsAtOnceAndKeepsWhatItHas(HttpStatusCode status)
    {
        var ministry = new FakeMinistry((number, _) => number == 2
            ? FakeMinistry.Error(status, "WL-191", "Limit żądań dla tego adresu IP został na dziś wyczerpany.")
            : FakeMinistry.Yes(number));

        var payments = await ConfirmAsync(ministry, ManyPayments(5));

        ministry.Questions.Should().HaveCount(2);
        payments[0].Confirmation!.RequestId.Should().Be("c1KKk-1");
        payments.Skip(1).Should().OnlyContain(payment => payment.Confirmation!.Problem!.Contains("po północy"));
    }

    [Theory]
    [InlineData("""{"result":{"accountAssigned":"MOŻE","requestDateTime":"x","requestId":"y"}}""")]
    [InlineData("""{"result":{"accountAssigned":"TAK","requestDateTime":"x"}}""")]
    [InlineData("""{"result":{}}""")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("<html>Request unsuccessful</html>")]
    public async Task Confirm_UnknownAnswer_IsNeitherYesNorNo(string body)
    {
        var ministry = new FakeMinistry((_, _) => FakeMinistry.Json(HttpStatusCode.OK, body));

        var payments = await ConfirmAsync(ministry, ManyPayments(3));

        ministry.Questions.Should().ContainSingle();
        payments.Should().OnlyContain(payment =>
            payment.Status == PaymentStatus.Listed && payment.Confirmation!.IsAssigned == null && payment.Confirmation.Problem!.Contains("nieznany format"));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "WL-100")]
    [InlineData(HttpStatusCode.BadRequest, "WL-195")]
    [InlineData(HttpStatusCode.BadRequest, "WL-196")]
    public async Task Confirm_TemporaryError_IsAskedAgain(HttpStatusCode status, string code)
    {
        var ministry = new FakeMinistry((number, _) => number == 1 ? FakeMinistry.Error(status, code, "x") : FakeMinistry.Yes(number));

        var payment = (await ConfirmAsync(ministry, Payment(PaymentStatus.Listed))).Single();

        payment.Confirmation!.RequestId.Should().Be("c1KKk-2");
    }

    [Fact]
    public async Task Confirm_SingleFailures_DoNotStopTheOthers()
    {
        var ministry = new FakeMinistry((number, _) => number is 1 or 2 or 4 or 5 or 7 or 8 ? throw new HttpRequestException() : FakeMinistry.Yes(number));

        var payments = await ConfirmAsync(ministry, ManyPayments(6));

        payments.Select(payment => payment.Confirmation!.IsAssigned).Should().Equal(null, true, null, true, null, true);
    }

    [Fact]
    public async Task Confirm_ServerNotAnswering_GivesUpAfterThreeAccounts()
    {
        var ministry = new FakeMinistry((_, _) => throw new HttpRequestException());

        var payments = await ConfirmAsync(ministry, ManyPayments(10));

        ministry.Questions.Should().HaveCount(6);
        payments.Should().OnlyContain(payment => payment.Confirmation!.Problem == "Serwer ministerstwa nie odpowiada.");
    }

    [Fact]
    public async Task Confirm_Cancelled_KeepsTheAnswersReceivedSoFar()
    {
        using var cancellation = new CancellationTokenSource();
        var ministry = new FakeMinistry((number, _) =>
        {
            if (number == 2)
            {
                cancellation.Cancel();
            }

            return FakeMinistry.Yes(number);
        });

        var payments = await ConfirmAsync(ministry, ManyPayments(5), Fast, cancellationToken: cancellation.Token);

        ministry.Questions.Should().HaveCount(2);
        payments[0].Confirmation!.RequestId.Should().Be("c1KKk-1");
        payments[4].Confirmation!.Problem.Should().StartWith("Przerwano");
    }

    [Fact]
    public async Task Confirm_ListForTomorrow_IsNotAskedAbout()
    {
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        var payment = (await ConfirmAsync(ministry, [Payment(PaymentStatus.Listed)], Fast, Today.AddDays(1))).Single();

        ministry.Questions.Should().BeEmpty();
        payment.Confirmation!.Problem.Should().Contain("najwcześniej w dniu");
        File.Exists(LimitPath).Should().BeFalse();
    }

    [Fact]
    public async Task Confirm_LimitOfTheProgram_AllowsOnlyTheRest()
    {
        SaveUsed("2026-12-28", DailyLimit.Requests - 2);
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        var payments = await ConfirmAsync(ministry, ManyPayments(4));

        ministry.Questions.Should().HaveCount(2);
        payments[1].Confirmation!.IsAssigned.Should().BeTrue();
        payments[2].Confirmation!.Problem.Should().Contain("4500 zapytań");
    }

    [Fact]
    public async Task Confirm_RepeatedRequests_UseTheLimitToo()
    {
        SaveUsed("2026-12-28", DailyLimit.Requests - 3);
        var ministry = new FakeMinistry((number, _) => number % 2 == 1 ? throw new HttpRequestException() : FakeMinistry.Yes(number));

        var payments = await ConfirmAsync(ministry, ManyPayments(5));

        ministry.Questions.Should().HaveCount(3);
        payments.Select(payment => payment.Confirmation!.IsAssigned).Should().Equal(true, null, null, null, null);
        payments[1].Confirmation!.Problem.Should().Contain("4500 zapytań");
    }

    [Fact]
    public async Task Confirm_AfterMidnight_CountsForTheNewDay()
    {
        _clock.Now = new DateTimeOffset(2026, 12, 28, 22, 59, 0, TimeSpan.Zero);
        SaveUsed("2026-12-28", 100);
        var ministry = new FakeMinistry((number, _) =>
        {
            _clock.Now = number == 2 ? _clock.Now.AddMinutes(2) : _clock.Now;
            return FakeMinistry.Yes(number);
        });

        await ConfirmAsync(ministry, ManyPayments(5));

        File.ReadAllText(LimitPath).Should().Be("2026-12-29 0003");
    }

    [Fact]
    public async Task Confirm_ServerNotAnswering_LeavesTheRestOfTheLimit()
    {
        await ConfirmAsync(new FakeMinistry((_, _) => throw new HttpRequestException()), ManyPayments(1000));

        File.ReadAllText(LimitPath).Should().Be("2026-12-28 0006");
    }

    [Fact]
    public async Task Confirm_LimitCannotBeSaved_DoesNotAskAndDoesNotFail()
    {
        Directory.CreateDirectory(LimitPath);
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        var payment = (await ConfirmAsync(ministry, Payment(PaymentStatus.Listed))).Single();

        ministry.Questions.Should().BeEmpty();
        payment.Confirmation!.Problem.Should().Contain("dzienny limit");
    }

    [Fact]
    public async Task Confirm_ManyFilesAndRetries_KeepOnePace()
    {
        var pause = TimeSpan.FromMilliseconds(100);
        var ministry = new FakeMinistry((number, _) => number is 2 or 3 ? throw new HttpRequestException() : FakeMinistry.Yes(number));
        using var http = new HttpClient(ministry);
        var confirmer = CreateConfirmer(http, new MinistryApiOptions { Pause = pause, RetryDelay = TimeSpan.Zero });

        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            confirmer.ConfirmAsync(ManyPayments(2), Today, progress: null, TestContext.Current.CancellationToken)));

        ministry.Times.Should().HaveCount(8);

        // The system can end a wait a little too early, so there is a margin.
        ministry.Times.Zip(ministry.Times.Skip(1), Stopwatch.GetElapsedTime).Should().OnlyContain(time => time > pause * 0.8);
    }

    [Fact]
    public async Task Confirm_BeforeTheRetry_Waits()
    {
        var ministry = new FakeMinistry((number, _) => number == 1 ? throw new HttpRequestException() : FakeMinistry.Yes(number));

        await ConfirmAsync(ministry, ManyPayments(1), new MinistryApiOptions { Pause = TimeSpan.Zero, RetryDelay = TimeSpan.FromMilliseconds(300) });

        Stopwatch.GetElapsedTime(ministry.Times[0], ministry.Times[1]).Should().BeGreaterThan(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Confirm_AnswerTooLate_IsAskedAgain()
    {
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number))
        {
            Delay = number => number == 1 ? Timeout.InfiniteTimeSpan : TimeSpan.Zero,
        };

        var payments = await ConfirmAsync(ministry, ManyPayments(1), Fast with { Timeout = TimeSpan.FromMilliseconds(200), MaxDuration = TimeSpan.FromSeconds(10) });

        payments[0].Confirmation!.RequestId.Should().Be("c1KKk-2");
    }

    [Fact]
    public async Task Confirm_ServerHardlyWorking_EndsAndKeepsTheAnswers()
    {
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number)) { Delay = number => number == 1 ? TimeSpan.Zero : Timeout.InfiniteTimeSpan };

        var payments = await ConfirmAsync(ministry, ManyPayments(5), Fast with { MaxDuration = TimeSpan.FromSeconds(1) });

        payments[0].Confirmation!.IsAssigned.Should().BeTrue();
        payments.Skip(1).Should().OnlyContain(payment => payment.Confirmation!.Problem!.Contains("zbyt wolno"));
    }

    [Fact]
    public async Task Confirm_UnknownEncodingInTheHeader_DoesNotMatter()
    {
        var ministry = new FakeMinistry((number, _) =>
        {
            var answer = FakeMinistry.Yes(number);
            answer.Content.Headers.Remove("Content-Type");
            answer.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=utf8x");
            return answer;
        });

        (await ConfirmAsync(ministry, ManyPayments(1)))[0].Confirmation!.IsAssigned.Should().BeTrue();
    }

    [Fact]
    public async Task Confirm_AnswerWithASignature_IsUnderstood()
    {
        var ministry = new FakeMinistry((_, _) => FakeMinistry.Json(
            HttpStatusCode.OK, "\uFEFF" + """{"result":{"accountAssigned":"TAK","requestDateTime":"x","requestId":"y"}}"""));

        (await ConfirmAsync(ministry, ManyPayments(1)))[0].Confirmation!.IsAssigned.Should().BeTrue();
    }

    [Fact]
    public async Task Confirm_TaxpayersWithoutHistory_DoNotStopTheOthers()
    {
        var ministry = new FakeMinistry((number, _) => number <= 4
            ? FakeMinistry.Error(HttpStatusCode.InternalServerError, "WL-197", "Brak statusu na ten dzień.")
            : FakeMinistry.Yes(number));

        var payments = await ConfirmAsync(ministry, ManyPayments(6));

        ministry.Questions.Should().HaveCount(6);
        payments[0].Confirmation!.Problem.Should().Be("Brak statusu na ten dzień. (WL-197)");
        payments.Skip(4).Should().OnlyContain(payment => payment.Confirmation!.IsAssigned == true);
    }

    [Theory]
    [InlineData("""{"code":"WL-100","message":"Awaria."}""", "Awaria. (WL-100)")]
    [InlineData("<html>", "Serwer ministerstwa zgłosił błąd 503.")]
    public async Task Confirm_ServerError_GivesTheRealReason(string body, string expected)
    {
        var ministry = new FakeMinistry((_, _) => FakeMinistry.Json(HttpStatusCode.ServiceUnavailable, body));

        var payments = await ConfirmAsync(ministry, ManyPayments(5));

        ministry.Questions.Should().HaveCount(6);
        payments.Should().OnlyContain(payment => payment.Confirmation!.Problem == expected);
    }

    [Fact]
    public async Task Confirm_EveryAnswer_IsOnTheDiskBeforeTheNextQuestion()
    {
        var linesBefore = new List<int>();
        var ministry = new FakeMinistry((number, _) =>
        {
            linesBefore.Add(File.ReadAllLines(AnswersPath).Length);
            return number == 2 ? FakeMinistry.No(number) : FakeMinistry.Yes(number);
        });

        await ConfirmAsync(ministry, ManyPayments(3));

        linesBefore.Should().Equal(1, 2, 3);
        File.ReadAllBytes(AnswersPath).Should().StartWith([0xEF, 0xBB, 0xBF]);
        File.ReadAllLines(AnswersPath).Should().Equal(
            "NIP;Konto;Lista z dnia;Odpowiedź ministerstwa;Identyfikator zapytania;Data odpowiedzi",
            "1000000000;PL39 1020 5561 0000 3702 0295 9088;2026-12-28;TAK;c1KKk-1;28-12-2026 17:05:55",
            "1000000001;PL39 1020 5561 0000 3702 0295 9088;2026-12-28;NIE;c1KKk-2;28-12-2026 17:05:55",
            "1000000002;PL39 1020 5561 0000 3702 0295 9088;2026-12-28;TAK;c1KKk-3;28-12-2026 17:05:55");
    }

    [Fact]
    public async Task Confirm_SecondFileOnTheSameDay_AddsToTheSameAnswers()
    {
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        await ConfirmAsync(ministry, ManyPayments(2));
        await ConfirmAsync(ministry, ManyPayments(1));

        File.ReadAllLines(AnswersPath).Should().HaveCount(4);
    }

    [Fact]
    public async Task Confirm_AnswersOpenInExcel_GoToAnotherFile()
    {
        Directory.CreateDirectory(_folder["answers"]);
        using var excel = new FileStream(AnswersPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var http = new HttpClient(new FakeMinistry((number, _) => FakeMinistry.Yes(number)));

        var confirmed = await CreateConfirmer(http, Fast).ConfirmAsync(ManyPayments(1), Today, progress: null, TestContext.Current.CancellationToken);

        confirmed.SavedIn.Should().Be(Path.Combine(_folder["answers"], "potwierdzenia-2026-12-28-2.csv"));
        File.ReadAllLines(confirmed.SavedIn!).Should().HaveCount(2);
    }

    [Fact]
    public async Task Confirm_AnswersCannotBeSaved_DoesNotAsk()
    {
        File.WriteAllText(_folder["answers"], "a file in place of the folder");
        var ministry = new FakeMinistry((number, _) => FakeMinistry.Yes(number));

        var payments = await ConfirmAsync(ministry, ManyPayments(2));

        ministry.Questions.Should().BeEmpty();
        payments.Should().OnlyContain(payment => payment.Confirmation!.Problem!.Contains("nie może zapisywać odpowiedzi"));
    }

    [Fact]
    public async Task Confirm_SavingBreaksInTheMiddle_StopsAndKeepsTheAnswer()
    {
        var ministry = new FakeMinistry((number, _) =>
        {
            Directory.Delete(_folder["answers"], recursive: true);
            return FakeMinistry.Yes(number);
        });

        var payments = await ConfirmAsync(ministry, ManyPayments(3));

        ministry.Questions.Should().ContainSingle();
        payments[0].Confirmation!.RequestId.Should().Be("c1KKk-1");
        payments[2].Confirmation!.Problem.Should().Contain("nie może zapisywać odpowiedzi");
    }

    [Fact]
    public void TryTake_CountsUntilTheEndOfTheDayInPoland()
    {
        SaveUsed("2026-12-28", DailyLimit.Requests - 1);

        new DailyLimit(LimitPath, _clock).TryTake().Should().BeTrue();
        new DailyLimit(LimitPath, _clock).TryTake().Should().BeFalse();
        _clock.Now = new DateTimeOffset(2026, 12, 28, 23, 1, 0, TimeSpan.Zero);
        new DailyLimit(LimitPath, _clock).TryTake().Should().BeTrue();
        File.ReadAllText(LimitPath).Should().Be("2026-12-29 0001");
    }

    [Fact]
    public async Task TryTake_ManyProgramsAtOnce_LoseNoRequest()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 25; i++)
            {
                new DailyLimit(LimitPath, _clock).TryTake().Should().BeTrue();
            }
        })));

        File.ReadAllText(LimitPath).Should().Be("2026-12-28 0100");
    }

    [Theory]
    [InlineData("")]
    [InlineData("damaged and much longer than usual")]
    [InlineData("2026-12-28 many")]
    [InlineData("2026-12-28 -5000")]
    public void TryTake_DamagedFile_StartsFromTheBeginning(string content)
    {
        Directory.CreateDirectory(_folder["limit"]);
        File.WriteAllText(LimitPath, content);

        new DailyLimit(LimitPath, _clock).TryTake().Should().BeTrue();
        File.ReadAllText(LimitPath).Should().Be("2026-12-28 0001");
    }

    [Fact]
    public async Task Summary_CountsAnswersThatNothingElseShows()
    {
        var ministry = new FakeMinistry((number, _) => number == 3 ? FakeMinistry.Error(HttpStatusCode.BadRequest, "WL-118", "Za stara data.") : FakeMinistry.No(number));

        var payments = await ConfirmAsync(
            ministry,
            Payment(PaymentStatus.Listed, "1000000000", TaxpayerStatus.Exempt),
            Payment(PaymentStatus.NotListed, "1000000001", TaxpayerStatus.Exempt),
            Payment(PaymentStatus.Listed, "1000000002"),
            new CheckedPayment(new CsvRow(2, []), PaymentStatus.InvalidData, "x"));

        ConfirmationSummary.Create(payments, "answers.csv").Should().BeEquivalentTo(
            new ConfirmationSummary(3, 2, 1, ["Za stara data. (WL-118)"], "answers.csv"));
        ConfirmationSummary.Create([payments[3]], savedIn: null).Should().BeNull();
    }

    private static CheckedPayment[] ManyPayments(int count) =>
        [.. Enumerable.Range(0, count).Select(i => Payment(PaymentStatus.Listed, $"{1000000000 + i}"))];

    private static CheckedPayment Payment(PaymentStatus status, string nip = Company, TaxpayerStatus taxpayer = TaxpayerStatus.Active) =>
        new(new CsvRow(1, []), status, "before", Nip.FromTrustedDigits(nip), BankAccount.FromTrustedDigits(Account), taxpayer);

    private void SaveUsed(string day, int count)
    {
        Directory.CreateDirectory(_folder["limit"]);
        File.WriteAllText(LimitPath, $"{day} {count}");
    }

    private Task<IReadOnlyList<CheckedPayment>> ConfirmAsync(FakeMinistry ministry, params CheckedPayment[] payments) =>
        ConfirmAsync(ministry, payments, Fast);

    private async Task<IReadOnlyList<CheckedPayment>> ConfirmAsync(
        FakeMinistry ministry,
        CheckedPayment[] payments,
        MinistryApiOptions options,
        DateOnly? date = null,
        CancellationToken? cancellationToken = null)
    {
        using var http = new HttpClient(ministry, disposeHandler: false);
        var confirmed = await CreateConfirmer(http, options)
            .ConfirmAsync(payments, date ?? Today, progress: null, cancellationToken ?? TestContext.Current.CancellationToken);
        return confirmed.Payments;
    }

    private Confirmer CreateConfirmer(HttpClient http, MinistryApiOptions options) =>
        new(new MinistryApi(http, new DailyLimit(LimitPath, _clock), options), _folder["answers"], options, _clock);

    private sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
