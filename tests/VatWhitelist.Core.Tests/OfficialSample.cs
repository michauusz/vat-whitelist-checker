using System.Text;
using System.Text.Json;

namespace VatWhitelist.Core.Tests;

/// <summary>The flat file and the pairs published by the Ministry of Finance. See TestData/README.md.</summary>
internal static class OfficialSample
{
    /// <summary>The date the hashes were really computed for. The header has a different, wrong one.</summary>
    public static readonly DateOnly RealDate = new(2019, 11, 21);

    public static readonly IReadOnlyList<(Nip Nip, BankAccount Account)> Pairs = ReadPairs();

    public static WhitelistSnapshot Load(DateOnly date)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(PathTo("20260930.json")));
        var root = json.RootElement;

        return new WhitelistSnapshot(
            date,
            int.Parse(root.GetProperty("naglowek").GetProperty("liczbaTransformacji").GetString()!),
            Strings(root, "skrotyPodatnikowCzynnych").Select(hash => FlatFileHash.Parse(Encoding.UTF8.GetBytes(hash))),
            Strings(root, "skrotyPodatnikowZwolnionych").Select(hash => FlatFileHash.Parse(Encoding.UTF8.GetBytes(hash))),
            Strings(root, "maski").Select(VirtualAccountMask.Parse));
    }

    private static IEnumerable<string> Strings(JsonElement root, string name) =>
        root.GetProperty(name).EnumerateArray().Select(item => item.GetString()!);

    private static List<(Nip, BankAccount)> ReadPairs() =>
        [.. File.ReadLines(PathTo("dane_testowe_2026_09_30.txt"))
            .Select(line => line.Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(columns => columns.Length == 2 && char.IsAsciiDigit(columns[0][0]))
            .Select(columns => (Nip.FromTrustedDigits(columns[0]), BankAccount.FromTrustedDigits(columns[1])))];

    private static string PathTo(string fileName) => Path.Combine(AppContext.BaseDirectory, "TestData", fileName);
}
