using System.Security.Cryptography;
using VatWhitelist.Core.Tests;

namespace VatWhitelist.FlatFile.Tests;

public sealed class WhitelistIndexTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    private string IndexPath => _folder["list.idx"];

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void TryLoad_SavedList_GivesTheSameList()
    {
        var original = OfficialSample.Load(OfficialSample.RealDate);

        WhitelistIndex.Save(original, IndexPath);
        var loaded = WhitelistIndex.TryLoad(IndexPath)!;

        loaded.HashRounds.Should().Be(original.HashRounds);
        loaded.ActiveHashes.ToArray().Should().Equal(original.ActiveHashes.ToArray());
        loaded.ExemptHashes.ToArray().Should().Equal(original.ExemptHashes.ToArray());
        loaded.Masks.Should().Equal(original.Masks);
        TestArchive.ShouldBeTheOfficialList(loaded);
    }

    [Fact]
    public void Save_ReplacesTheOldFileAndLeavesNothingElse()
    {
        File.WriteAllText(IndexPath, "old");

        WhitelistIndex.Save(OfficialSample.Load(OfficialSample.RealDate), IndexPath);

        _folder.FileNames.Should().Equal("list.idx");
        WhitelistIndex.TryLoad(IndexPath).Should().NotBeNull();
    }

    [Fact]
    public async Task Save_WhileAnotherProgramReadsTheOldList_DoesNotTouchItAndWaits()
    {
        await File.WriteAllTextAsync(IndexPath, "old list", TestContext.Current.CancellationToken);
        using var reader = new StreamReader(
            new FileStream(IndexPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

        var save = Task.Run(
            () => WhitelistIndex.Save(OfficialSample.Load(OfficialSample.RealDate), IndexPath),
            TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        (await reader.ReadToEndAsync(TestContext.Current.CancellationToken)).Should().Be("old list");
        reader.Dispose();
        await save;

        TestArchive.ShouldBeTheOfficialList(WhitelistIndex.TryLoad(IndexPath)!);
    }

    [Fact]
    public void TryLoad_FileBrieflyUsedByAnotherProgram_Waits()
    {
        WhitelistIndex.Save(OfficialSample.Load(OfficialSample.RealDate), IndexPath);
        var antivirus = new FileStream(IndexPath, FileMode.Open, FileAccess.Read, FileShare.None);
        using var release = new Timer(_ => antivirus.Dispose(), state: null, dueTime: 300, Timeout.Infinite);

        TestArchive.ShouldBeTheOfficialList(WhitelistIndex.TryLoad(IndexPath)!);
    }

    [Theory]
    [InlineData("list.idx")]
    [InlineData("missing-folder/list.idx")]
    public void TryLoad_MissingFile_GivesNull(string name) => WhitelistIndex.TryLoad(_folder[name]).Should().BeNull();

    [Fact]
    public void TryLoad_AnyDamagedByte_GivesNull()
    {
        WhitelistIndex.Save(OfficialSample.Load(OfficialSample.RealDate), IndexPath);
        var index = File.ReadAllBytes(IndexPath);

        for (var position = 0; position < index.Length; position++)
        {
            var damaged = index.ToArray();
            damaged[position] ^= 1;
            File.WriteAllBytes(IndexPath, damaged);

            WhitelistIndex.TryLoad(IndexPath).Should().BeNull($"byte {position} is damaged");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(200)]
    public void TryLoad_FileCutShort_GivesNull(int length)
    {
        WhitelistIndex.Save(OfficialSample.Load(OfficialSample.RealDate), IndexPath);
        File.WriteAllBytes(IndexPath, File.ReadAllBytes(IndexPath)[..length]);

        WhitelistIndex.TryLoad(IndexPath).Should().BeNull();
    }

    [Fact]
    public void TryLoad_FileOfAnotherVersion_GivesNull()
    {
        WhitelistIndex.Save(OfficialSample.Load(OfficialSample.RealDate), IndexPath);
        var index = File.ReadAllBytes(IndexPath);

        // The version is the first number. The checksum is correct, so only the version can stop it.
        index[0]++;
        SHA256.HashData(index.AsSpan(..^SHA256.HashSizeInBytes), index.AsSpan(^SHA256.HashSizeInBytes..));
        File.WriteAllBytes(IndexPath, index);

        WhitelistIndex.TryLoad(IndexPath).Should().BeNull();
    }
}
