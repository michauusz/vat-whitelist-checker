using System.Net;
using VatWhitelist.Core.Tests;

namespace VatWhitelist.FlatFile.Tests;

public sealed class WhitelistStoreTests : IDisposable
{
    private const string OfficialIndex = "whitelist-20191121.idx";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Get_FirstTime_DownloadsAndKeepsOnlyTheIndex()
    {
        var server = new FakeServer(FakeServer.Sends(TestArchive.Create()));

        TestArchive.ShouldBeTheOfficialList(await GetAsync(server));

        _folder.FileNames.Should().Equal(OfficialIndex);
    }

    [Fact]
    public async Task Get_SecondTime_DoesNotDownload()
    {
        var server = new FakeServer(FakeServer.Sends(TestArchive.Create()));
        await GetAsync(server);

        TestArchive.ShouldBeTheOfficialList(await GetAsync(server));

        server.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Get_DamagedIndex_DownloadsAgain()
    {
        File.WriteAllText(_folder[OfficialIndex], "damaged");
        var server = new FakeServer(FakeServer.Sends(TestArchive.Create()));

        TestArchive.ShouldBeTheOfficialList(await GetAsync(server));

        WhitelistIndex.TryLoad(_folder[OfficialIndex]).Should().NotBeNull();
    }

    [Fact]
    public async Task Get_IndexOfAnotherDayUnderThisName_IsNotUsed()
    {
        WhitelistIndex.Save(OfficialSample.Load(OfficialSample.RealDate.AddDays(1)), _folder[OfficialIndex]);
        var server = new FakeServer(FakeServer.Sends(TestArchive.Create()));

        TestArchive.ShouldBeTheOfficialList(await GetAsync(server));
    }

    [Fact]
    public async Task Get_ListWithAnotherDateInside_ThrowsAndSavesNothing()
    {
        var json = TestArchive.OfficialJson;
        var server = new FakeServer(FakeServer.Sends(TestArchive.Create(json, TestArchive.Checksum(json))));

        var act = () => GetAsync(server);

        await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*2019-11-21*2026-09-07*");
        _folder.FileNames.Should().BeEmpty();
    }

    [Fact]
    public async Task Get_FailedDownload_LeavesNoFiles()
    {
        var server = new FakeServer(
            FakeServer.Sends(new InterruptedStream(new byte[1000], goesSilent: false)),
            FakeServer.Answers(HttpStatusCode.NotFound));

        var act = () => GetAsync(server);

        await act.Should().ThrowAsync<FlatFileUnavailableException>();
        _folder.FileNames.Should().BeEmpty();
    }

    [Fact]
    public async Task Get_NewList_DeletesTheOldestOnes()
    {
        CreateFiles("whitelist-20191118.idx", "whitelist-20191119.idx", "whitelist-20191120.idx");

        await GetAsync(new FakeServer(FakeServer.Sends(TestArchive.Create())), keptLists: 2);

        _folder.FileNames.Should().BeEquivalentTo("whitelist-20191120.idx", OfficialIndex);
    }

    [Fact]
    public async Task Get_ListOlderThanAllOthers_IsKept()
    {
        CreateFiles("whitelist-20261222.idx", "whitelist-20261223.idx", "whitelist-20261224.idx");

        await GetAsync(new FakeServer(FakeServer.Sends(TestArchive.Create())), keptLists: 2);

        _folder.FileNames.Should().BeEquivalentTo("whitelist-20261224.idx", OfficialIndex);
    }

    [Fact]
    public async Task Get_NewList_DeletesOnlyItsOwnAbandonedFiles()
    {
        CreateFiles("whitelist-20191120-old.part", "whitelist-20191120-fresh.part", "film.part", "notes.idx");
        File.SetLastWriteTimeUtc(_folder["whitelist-20191120-old.part"], DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(_folder["film.part"], DateTime.UtcNow.AddDays(-2));

        await GetAsync(new FakeServer(FakeServer.Sends(TestArchive.Create())), keptLists: 1);

        _folder.FileNames.Should().BeEquivalentTo("whitelist-20191120-fresh.part", "film.part", "notes.idx", OfficialIndex);
    }

    [Fact]
    public async Task Get_OldListInUse_DoesNotFail()
    {
        CreateFiles("whitelist-20191120.idx");
        using var inUse = File.Open(_folder["whitelist-20191120.idx"], FileMode.Open, FileAccess.Read, FileShare.Read);

        TestArchive.ShouldBeTheOfficialList(await GetAsync(new FakeServer(FakeServer.Sends(TestArchive.Create())), keptLists: 1));
    }

    [Fact]
    public async Task Get_CleaningFails_StillReportsTheRealError()
    {
        // Without the folder, deleting the unfinished download fails too.
        var server = new FakeServer(_ =>
        {
            Directory.Delete(_folder.Path, recursive: true);
            return FakeServer.Answers(HttpStatusCode.NotFound)(CancellationToken.None);
        });

        var act = () => GetAsync(server);

        await act.Should().ThrowAsync<FlatFileUnavailableException>();
        Directory.CreateDirectory(_folder.Path);
    }

    [Fact]
    public async Task Get_SameDayManyTimesAtOnce_AlwaysSucceeds()
    {
        var archive = TestArchive.Create();

        var lists = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => GetAsync(new FakeServer(FakeServer.Sends(archive))), TestContext.Current.CancellationToken)));

        lists.Should().HaveCount(8);
        _folder.FileNames.Should().Equal(OfficialIndex);
    }

    [Fact]
    public async Task Get_ListOnTheDisk_DoesNotWaitForAnotherDownload()
    {
        await GetAsync(new FakeServer(FakeServer.Sends(TestArchive.Create())));
        var options = new FlatFileOptions { CacheDirectory = _folder.Path, RetryDelays = [] };
        using var http = new HttpClient(new FakeServer(FakeServer.NeverAnswers));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var store = new WhitelistStore(new FlatFileDownloader(http, options), options);
        var download = store.GetAsync(OfficialSample.RealDate.AddDays(1), stop.Token);

        var ready = await store.GetAsync(OfficialSample.RealDate, stop.Token).WaitAsync(TimeSpan.FromSeconds(30), stop.Token);

        TestArchive.ShouldBeTheOfficialList(ready);
        download.IsCompleted.Should().BeFalse();
        await stop.CancelAsync();
        await FluentActions.Awaiting(() => download).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Get_Progress_CoversTheWholeDownloadAndThePreparation()
    {
        var archive = TestArchive.Create();
        var progress = new ProgressLog();

        await GetAsync(new FakeServer(FakeServer.Sends(archive)), progress: progress);
        await GetAsync(new FakeServer(), progress: progress);

        progress.Reports.Should().Equal(
            new ListProgress(ListStep.Downloading, 0, archive.Length),
            new ListProgress(ListStep.Downloading, archive.Length, archive.Length),
            new ListProgress(ListStep.Preparing));
    }

    private async Task<WhitelistSnapshot> GetAsync(FakeServer server, int keptLists = 5, IProgress<ListProgress>? progress = null)
    {
        var options = new FlatFileOptions
        {
            CacheDirectory = _folder.Path,
            RetryDelays = [TimeSpan.Zero],
            KeptLists = keptLists,
        };
        using var http = new HttpClient(server, disposeHandler: false);

        return await new WhitelistStore(new FlatFileDownloader(http, options), options)
            .GetAsync(OfficialSample.RealDate, TestContext.Current.CancellationToken, progress);
    }

    private void CreateFiles(params string[] names)
    {
        foreach (var name in names)
        {
            File.WriteAllText(_folder[name], string.Empty);
        }
    }

    private sealed class ProgressLog : IProgress<ListProgress>
    {
        public List<ListProgress> Reports { get; } = [];

        public void Report(ListProgress value) => Reports.Add(value);
    }
}
