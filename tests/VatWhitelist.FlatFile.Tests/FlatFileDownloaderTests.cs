using System.Diagnostics;
using System.Net;

namespace VatWhitelist.FlatFile.Tests;

public sealed class FlatFileDownloaderTests : IDisposable
{
    private static readonly DateOnly Date = new(2026, 12, 24);
    private static readonly byte[] Archive = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i % 251))];

    private readonly TemporaryFolder _folder = new();

    private string Target => _folder["list.7z"];

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Download_SavesTheFileOfTheDay()
    {
        var server = new FakeServer(FakeServer.Sends(Archive));

        await DownloadAsync(server);

        server.Requests.Should().Equal(new Uri("https://wykazpodatnikowvat.mf.gov.pl/plikplaski/20261224.7z"));
        (await ReadTargetAsync()).Should().Equal(Archive);
    }

    [Theory]
    [InlineData("https://example.test/lists")]
    [InlineData("https://example.test/lists/")]
    public async Task Download_OtherAddress_IsUsedWithAndWithoutSlash(string address)
    {
        var server = new FakeServer(FakeServer.Sends(Archive));

        await DownloadAsync(server, options => options with { BaseAddress = new Uri(address) });

        server.Requests.Should().Equal(new Uri("https://example.test/lists/20261224.7z"));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, UnavailableReason.NotPublished)]
    [InlineData(HttpStatusCode.Forbidden, UnavailableReason.Refused)]
    [InlineData(HttpStatusCode.TooManyRequests, UnavailableReason.Refused)]
    public async Task Download_FinalAnswer_IsNotRetried(HttpStatusCode status, UnavailableReason reason)
    {
        var server = new FakeServer(FakeServer.Answers(status), FakeServer.Sends(Archive));

        var act = () => DownloadAsync(server);

        var exception = (await act.Should().ThrowAsync<FlatFileUnavailableException>()).Which;
        exception.Reason.Should().Be(reason);
        exception.Date.Should().Be(Date);
        server.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Download_ServerErrors_AreRetried()
    {
        var server = new FakeServer(
            FakeServer.Answers(HttpStatusCode.ServiceUnavailable),
            FakeServer.Answers(HttpStatusCode.InternalServerError),
            FakeServer.Sends(Archive));

        await DownloadAsync(server);

        server.Requests.Should().HaveCount(3);
        (await ReadTargetAsync()).Should().Equal(Archive);
    }

    [Fact]
    public async Task Download_NoAnswer_IsRetried()
    {
        var server = new FakeServer(FakeServer.NeverAnswers, FakeServer.Sends(Archive));

        await DownloadAsync(server, clientTimeout: TimeSpan.FromSeconds(1));

        server.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task Download_LongerThanTheTimeoutOfTheClient_Succeeds()
    {
        var server = new FakeServer(FakeServer.Sends(new SlowStream(Archive, TimeSpan.FromMilliseconds(400))));

        await DownloadAsync(server, options => options with { RetryDelays = [] }, clientTimeout: TimeSpan.FromSeconds(1));

        (await ReadTargetAsync()).Should().Equal(Archive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Download_InterruptedInTheMiddle_StartsFromTheBeginning(bool goesSilent)
    {
        // The first part is longer than the whole file, so leftovers would be visible.
        var firstPart = new byte[Archive.Length + 1000];
        var server = new FakeServer(FakeServer.Sends(new InterruptedStream(firstPart, goesSilent)), FakeServer.Sends(Archive));

        await DownloadAsync(server, options => options with { StallTimeout = TimeSpan.FromSeconds(1) });

        (await ReadTargetAsync()).Should().Equal(Archive);
    }

    [Fact]
    public async Task Download_BeforeTheNextAttempt_Waits()
    {
        var server = new FakeServer(FakeServer.Answers(HttpStatusCode.ServiceUnavailable), FakeServer.Sends(Archive));
        var started = Stopwatch.GetTimestamp();

        await DownloadAsync(server, options => options with { RetryDelays = [TimeSpan.FromMilliseconds(500)] });

        Stopwatch.GetElapsedTime(started).Should().BeGreaterThan(TimeSpan.FromMilliseconds(400));
    }

    [Fact]
    public async Task Copy_DiskFull_IsNotTreatedAsANetworkError()
    {
        var act = () => FlatFileDownloader.CopyAsync(
            new MemoryStream(Archive),
            new TargetStream(() => throw new IOException("There is not enough space on the disk.")),
            stallTimeout: TimeSpan.FromSeconds(30),
            onProgress: _ => { },
            TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<IOException>().WithMessage("*not enough space*");
    }

    [Fact]
    public async Task Copy_SlowDisk_IsNotTakenForASilentServer()
    {
        var act = () => FlatFileDownloader.CopyAsync(
            new MemoryStream(Archive[..1000]),
            new TargetStream(() => Task.Delay(1500)),
            stallTimeout: TimeSpan.FromSeconds(1),
            onProgress: _ => { },
            TestContext.Current.CancellationToken);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Download_ServerStillFailing_GivesUpAfterAllRetries()
    {
        var error = FakeServer.Answers(HttpStatusCode.InternalServerError);
        var server = new FakeServer(error, error, error, FakeServer.Sends(Archive));

        var act = () => DownloadAsync(server);

        var exception = (await act.Should().ThrowAsync<FlatFileUnavailableException>()).Which;
        exception.Reason.Should().Be(UnavailableReason.ConnectionFailed);
        exception.InnerException.Should().BeOfType<HttpRequestException>();
        server.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task Download_CancelledByTheUser_StopsAtOnce()
    {
        using var cancellation = new CancellationTokenSource();
        var server = new FakeServer(
            token =>
            {
                cancellation.Cancel();
                return FakeServer.NeverAnswers(token);
            },
            FakeServer.Sends(Archive));

        // Without retries, so that waiting for the next attempt cannot hide a wrong reaction.
        var act = () => DownloadAsync(server, options => options with { RetryDelays = [] }, cancellationToken: cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        server.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Download_CannotSaveTheFile_IsNotTreatedAsANetworkError()
    {
        var server = new FakeServer(FakeServer.Sends(Archive), FakeServer.Sends(Archive));

        var act = () => DownloadAsync(server, target: _folder["missing-folder/list.7z"]);

        await act.Should().ThrowAsync<IOException>();
        server.Requests.Should().ContainSingle();
    }

    private async Task DownloadAsync(
        FakeServer server,
        Func<FlatFileOptions, FlatFileOptions>? change = null,
        string? target = null,
        TimeSpan? clientTimeout = null,
        CancellationToken? cancellationToken = null)
    {
        var options = new FlatFileOptions
        {
            CacheDirectory = _folder.Path,
            RetryDelays = [TimeSpan.Zero, TimeSpan.Zero],
        };
        using var http = new HttpClient(server) { Timeout = clientTimeout ?? TimeSpan.FromSeconds(100) };

        // Some mistakes in the code would wait forever. The limit makes the test fail instead.
        await new FlatFileDownloader(http, change?.Invoke(options) ?? options)
            .DownloadAsync(Date, target ?? Target, cancellationToken ?? TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
    }

    private Task<byte[]> ReadTargetAsync() => File.ReadAllBytesAsync(Target, TestContext.Current.CancellationToken);

    /// <summary>Gives the content in three parts, with a break before each of them.</summary>
    private sealed class SlowStream(byte[] content, TimeSpan pause) : MemoryStream(content)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(pause, cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class TargetStream(Func<Task> beforeWrite) : MemoryStream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            await beforeWrite();
    }
}
