using System.Text;
using System.Text.Json.Nodes;
using VatWhitelist.Core.Tests;

namespace VatWhitelist.FlatFile.Tests;

public class FlatFileReaderTests
{
    private static readonly string Hash = new('a', 128);

    [Fact]
    public void Read_OfficialFile_GivesTheWholeContent()
    {
        // The sample is loaded in a different, simpler way, so this compares two independent readers.
        var expected = OfficialSample.Load(new DateOnly(2026, 9, 7));

        var snapshot = Read(TestArchive.OfficialJson);

        snapshot.Date.Should().Be(expected.Date);
        snapshot.HashRounds.Should().Be(5000);
        snapshot.ActiveHashes.ToArray().Should().Equal(expected.ActiveHashes.ToArray()).And.NotBeEmpty();
        snapshot.ExemptHashes.ToArray().Should().Equal(expected.ExemptHashes.ToArray()).And.NotBeEmpty();
        snapshot.Masks.Should().Equal(expected.Masks).And.NotBeEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void Read_StreamGivingFewBytesAtATime_GivesTheSameContent(int bytesAtATime)
    {
        using var stream = new SlowStream(Encoding.UTF8.GetBytes(TestArchive.Json), bytesAtATime);

        TestArchive.ShouldBeTheOfficialList(FlatFileReader.Read(stream, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Read_FileLargerThanTheBuffer_KeepsEveryHash()
    {
        // About 650 KB, so the buffer is refilled several times, in the middle of a hash.
        var hashes = Enumerable.Range(0, 5000).Select(i => i.ToString("x32") + new string('0', 96)).ToList();

        var snapshot = Read(Json(active: string.Join(",", hashes.Select(hash => $"\"{hash}\""))));

        snapshot.ActiveHashes.ToArray().Should().Equal(Enumerable.Range(0, 5000).Select(i => (UInt128)i));
    }

    [Theory]
    [InlineData("5000")]
    [InlineData("\"12\"")]
    public void Read_NumberOfRounds_IsTakenFromTheHeader(string rounds)
    {
        Read(Json(rounds: rounds)).HashRounds.Should().Be(int.Parse(rounds.Trim('"')));
    }

    [Fact]
    public void Read_UnknownSection_IsIgnored()
    {
        var json = Json().Replace("\"maski\"", $"\"nowaSekcja\": [\"{Hash}\", {{\"a\": 1}}], \"maski\"", StringComparison.Ordinal);

        Read(json).ActiveHashes.Length.Should().Be(1);
    }

    [Theory]
    [InlineData("skrotyPodatnikowCzynnych")]
    [InlineData("skrotyPodatnikowZwolnionych")]
    [InlineData("maski")]
    public void Read_RenamedSection_Throws(string section)
    {
        ShouldBeRejected(Json().Replace(section, "innaNazwa", StringComparison.Ordinal), because: section);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"2026-12-24\"")]
    [InlineData("\"20261324\"")]
    public void Read_WrongDate_Throws(string date) => ShouldBeRejected(Json(date: date), because: "date");

    [Theory]
    [InlineData("\"0\"")]
    [InlineData("\"-5\"")]
    [InlineData("\"many\"")]
    public void Read_WrongNumberOfRounds_Throws(string rounds) => ShouldBeRejected(Json(rounds: rounds), because: "rounds");

    [Fact]
    public void Read_MissingHeader_Throws() =>
        ShouldBeRejected(Json().Replace("naglowek", "inny", StringComparison.Ordinal), because: "date");

    [Theory]
    [InlineData("skrotyPodatnikowCzynnych")]
    [InlineData("skrotyPodatnikowZwolnionych")]
    [InlineData("maski")]
    public void Read_SectionWithoutAFullListOfTexts_Throws(string section)
    {
        string[] values = ["[]", "null", "{}", "\"text\"", "[null]", "[1]", "[[]]", "[{\"a\": \"b\"}]"];

        foreach (var value in values)
        {
            var json = JsonNode.Parse(Json())!;
            json[section] = JsonNode.Parse(value);

            ShouldBeRejected(json.ToJsonString(), because: section);
        }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("{}")]
    public void Read_OddEntryAmongCorrectOnes_Throws(string entry) =>
        ShouldBeRejected(Json(active: $"\"{Hash}\", {entry}, \"{Hash}\""), because: "skrotyPodatnikowCzynnych");

    [Fact]
    public void Read_DamagedHash_Throws() => ShouldBeRejected(Json(active: "\"abc\""), because: "abc");

    [Fact]
    public void Read_UnknownMaskFormat_Throws() => ShouldBeRejected(Json(masks: "\"ZZ10205561YYYY\""), because: "ZZ10205561YYYY");

    [Fact]
    public void Read_FileCutInTheMiddle_Throws() => ShouldBeRejected(TestArchive.Json[..2000], because: "format");

    [Fact]
    public void Read_Cancelled_Stops()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(TestArchive.Json));

        var act = () => FlatFileReader.Read(stream, new CancellationToken(canceled: true));

        act.Should().Throw<OperationCanceledException>();
    }

    private static string Json(
        string date = "\"20261224\"",
        string rounds = "\"5000\"",
        string? active = null,
        string masks = "\"XX10205561YYYYXXXXXXXXXXXX\"") =>
        $$"""
        {
          "naglowek": { "dataGenerowaniaDanych": {{date}}, "liczbaTransformacji": {{rounds}}, "schemat": "x" },
          "skrotyPodatnikowCzynnych": [{{active ?? $"\"{Hash}\""}}],
          "skrotyPodatnikowZwolnionych": ["{{Hash}}"],
          "maski": [{{masks}}]
        }
        """;

    private static WhitelistSnapshot Read(string json) => FlatFileReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    private static void ShouldBeRejected(string json, string because)
    {
        var act = () => Read(json);

        act.Should().Throw<InvalidDataException>().WithMessage($"*{because}*");
    }

    private sealed class SlowStream(byte[] content, int bytesAtATime) : MemoryStream(content)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, bytesAtATime));
    }
}
