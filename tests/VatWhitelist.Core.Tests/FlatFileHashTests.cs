using System.Globalization;
using System.Text;

namespace VatWhitelist.Core.Tests;

public class FlatFileHashTests
{
    private static readonly DateOnly SpecificationDate = new(2019, 10, 18);

    // Both examples come from the specification of the flat file, version 2026-09-30.
    [Theory]
    [InlineData(
        "1435721230",
        "34102012221314181237774212",
        "f8b915776eab735fdd10266b2e66068447904852b82c30eeb6de30703a087eb17ea4c4a37630494607194ddb9354c1211bd984fb5f4d9cff95f5a24ed52065e7")]
    [InlineData(
        "1134679109",
        "XX72123370XXXXXXX022XXXXXX",
        "d3dfed802034d198b484c9f19e43c1b7540c3a7808503d01a5ccedbb169012bee6a77979ed46b27f5de2bee0d22eb7c7ca9522dfa92e465999e68e9906e01425")]
    public void Compute_SpecificationExample_GivesTheDocumentedHash(string nip, string account, string expected)
    {
        var hash = FlatFileHash.Compute(SpecificationDate, Nip.FromTrustedDigits(nip), account, rounds: 5000);

        hash.Should().Be(FlatFileHash.Parse(Encoding.UTF8.GetBytes(expected)));
    }

    [Fact]
    public void Compute_CultureWithAnotherCalendar_GivesTheSameHash()
    {
        var nip = Nip.FromTrustedDigits("1435721230");
        var expected = FlatFileHash.Compute(SpecificationDate, nip, string.Empty, rounds: 1);
        var original = CultureInfo.CurrentCulture;

        try
        {
            // The Thai Buddhist calendar would write 2019 as 2562.
            CultureInfo.CurrentCulture = new CultureInfo("th-TH");
            FlatFileHash.Compute(SpecificationDate, nip, string.Empty, rounds: 1).Should().Be(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Compute_NoRounds_Throws(int rounds)
    {
        var act = () => FlatFileHash.Compute(SpecificationDate, Nip.FromTrustedDigits("1435721230"), string.Empty, rounds);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Parse_KeepsTheFirst16Bytes()
    {
        var hex = "000102030405060708090a0b0c0d0e0f" + new string('f', 96);

        FlatFileHash.Parse(Encoding.UTF8.GetBytes(hex)).Should().Be(new UInt128(0x0001020304050607, 0x08090a0b0c0d0e0f));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abcd")]
    public void Parse_WrongLength_Throws(string hex)
    {
        var act = () => FlatFileHash.Parse(Encoding.UTF8.GetBytes(hex));

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Parse_NotHex_Throws()
    {
        var act = () => FlatFileHash.Parse(Encoding.UTF8.GetBytes(new string('g', 128)));

        act.Should().Throw<FormatException>();
    }
}
