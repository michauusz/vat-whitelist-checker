using System.Text;

namespace VatWhitelist.FlatFile.Tests;

public sealed class FlatFileArchiveTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Read_CorrectArchive_GivesTheList() => TestArchive.ShouldBeTheOfficialList(Read(TestArchive.Create()));

    [Fact]
    public void Read_ChecksumInUppercase_IsAccepted()
    {
        var checksum = TestArchive.Checksum(TestArchive.Json).ToUpperInvariant();

        TestArchive.ShouldBeTheOfficialList(Read(TestArchive.Create(TestArchive.Json, checksum)));
    }

    [Fact]
    public void Read_ChecksumOfAnotherFile_Throws() =>
        ShouldBeRejected(TestArchive.Create(TestArchive.Json, TestArchive.Checksum("other")), because: "checksum");

    [Fact]
    public void Read_NoChecksum_Throws() => ShouldBeRejected(TestArchive.Create(TestArchive.Json, checksum: null), because: "checksum");

    [Fact]
    public void Read_NoList_Throws() => ShouldBeRejected(TestArchive.Create(json: null, "abc"), because: "JSON");

    [Fact]
    public void Read_ErrorPageInsteadOfArchive_Throws() =>
        ShouldBeRejected(Encoding.UTF8.GetBytes("<html>Request unsuccessful</html>"), because: "not a 7z archive");

    [Fact]
    public void Read_EmptyFile_Throws() => ShouldBeRejected([], because: "not a 7z archive");

    [Fact]
    public void Read_ArchiveCutInTheMiddle_Throws()
    {
        var archive = TestArchive.Create();

        ShouldBeRejected(archive[..(archive.Length / 2)], because: "*");
    }

    [Fact]
    public void Read_AnyDamagedByte_NeverGivesAWrongList()
    {
        var archive = TestArchive.Create();

        // Some bytes do not matter, for example the time in the header. All the others have to be noticed.
        for (var position = 0; position < archive.Length; position += 13)
        {
            var damaged = archive.ToArray();
            damaged[position] ^= 0xFF;

            try
            {
                Read(damaged).ActiveHashes.Length.Should().Be(15, $"byte {position} is damaged");
            }
            catch (InvalidDataException)
            {
                // Expected.
            }
        }
    }

    [Fact]
    public void Read_FileBrieflyUsedByAnotherProgram_Waits()
    {
        File.WriteAllBytes(_folder["list.7z"], TestArchive.Create());
        var antivirus = new FileStream(_folder["list.7z"], FileMode.Open, FileAccess.Read, FileShare.None);
        using var release = new Timer(_ => antivirus.Dispose(), state: null, dueTime: 300, Timeout.Infinite);

        TestArchive.ShouldBeTheOfficialList(
            FlatFileArchive.Read(_folder["list.7z"], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Read_Cancelled_StopsWithoutUnpackingTheRest()
    {
        // Random hashes do not compress well, so the archive has about 1 MB.
        var random = new Random(1);
        var hashes = Enumerable.Range(0, 16_000).Select(_ => $"\"{random.GetHexString(128)}\"");
        using var archive = new MemoryStream(TestArchive.Create($"{{\"x\": [{string.Join(",", hashes)}]}}", "abc"));
        using var file = new CountingStream(archive);

        var act = () => FlatFileArchive.Read(file, new CancellationToken(canceled: true));

        act.Should().Throw<OperationCanceledException>();
        file.BytesRead.Should().BeLessThan(archive.Length / 2);
    }

    private WhitelistSnapshot Read(byte[] archive)
    {
        File.WriteAllBytes(_folder["list.7z"], archive);
        return FlatFileArchive.Read(_folder["list.7z"], TestContext.Current.CancellationToken);
    }

    private void ShouldBeRejected(byte[] archive, string because)
    {
        var act = () => Read(archive);

        act.Should().Throw<InvalidDataException>().WithMessage($"*{because}*");
    }

    private sealed class CountingStream(Stream inner) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position { get => inner.Position; set => inner.Position = value; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            BytesRead += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }
    }
}
