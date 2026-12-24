namespace VatWhitelist.Core.Tests;

public class NipTests
{
    [Theory]
    [InlineData("1810004094")]
    [InlineData("181-000-40-94")]
    [InlineData(" 181 000 40 94 ")]
    [InlineData("PL1810004094")]
    [InlineData("pl 181-000-40-94")]
    [InlineData("181\u00a0000\u00a040\u00a094")]
    public void TryParse_UsualWaysOfWriting_GivesDigits(string text)
    {
        Nip.TryParse(text, out var nip).Should().BeTrue();
        nip!.Digits.Should().Be("1810004094");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("181000409")]
    [InlineData("18100040940")]
    [InlineData("181000409A")]
    [InlineData("DE1810004094")]
    [InlineData("0000000000")]
    public void TryParse_NotANip_Fails(string? text)
    {
        Nip.TryParse(text, out var nip).Should().BeFalse();
        nip.Should().BeNull();
    }

    [Theory]
    [InlineData("1810004095")]
    [InlineData("8110004094")]
    public void TryParse_WrongDigitOrSwappedDigits_Fails(string text)
    {
        Nip.TryParse(text, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void TryParse_RemainderOfTen_FailsForEveryLastDigit(int lastDigit)
    {
        // 4 * 6 + 1 * 5 + 1 * 3 = 32, and 32 % 11 = 10, which no check digit can match.
        Nip.TryParse($"410010000{lastDigit}", out _).Should().BeFalse();
    }
}
