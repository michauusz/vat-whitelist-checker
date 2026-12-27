using System.Security.Cryptography;
using System.Text;
using SharpCompress.Writers.SevenZip;
using VatWhitelist.Core.Tests;

namespace VatWhitelist.FlatFile.Tests;

/// <summary>Builds archives like the ones published by the Ministry, from the official test data.</summary>
internal static class TestArchive
{
    /// <summary>The official file with the wrong date in the header replaced by the real one.</summary>
    public static readonly string Json = OfficialJson.Replace("20260907", "20191121", StringComparison.Ordinal);

    public static string OfficialJson => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "20260930.json"));

    public static byte[] Create() => Create(Json, Checksum(Json));

    public static byte[] Create(string? json, string? checksum)
    {
        using var archive = new MemoryStream();
        using (var writer = new SevenZipWriter(archive, new SevenZipWriterOptions { LeaveStreamOpen = true }))
        {
            Add("20191121.json", json);
            Add("20191121.json.sha512sum", checksum);

            void Add(string name, string? content)
            {
                if (content is not null)
                {
                    writer.Write(name, new MemoryStream(Encoding.UTF8.GetBytes(content)), modificationTime: null);
                }
            }
        }

        return archive.ToArray();
    }

    public static string Checksum(string json) =>
        $"{Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes(json)))}  20191121.json\n";

    public static void ShouldBeTheOfficialList(WhitelistSnapshot snapshot)
    {
        snapshot.Date.Should().Be(OfficialSample.RealDate);
        OfficialSample.Pairs.Should().OnlyContain(pair => snapshot.Check(pair.Nip, pair.Account).IsAccountListed);
    }
}
