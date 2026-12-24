namespace VatWhitelist.Core.Tests;

public class VirtualAccountMaskTests
{
    [Fact]
    public void Apply_KeepsBankCodeAndClientDigits()
    {
        // The example from the specification of the flat file.
        var mask = VirtualAccountMask.Parse("XX72123370XXXXXXXYYYXXXXXX");
        var account = BankAccount.FromTrustedDigits("20721233708680000022663112");

        mask.Apply(account).Should().Be("XX72123370XXXXXXX022XXXXXX");
    }

    [Fact]
    public void Apply_AccountOfAnotherBank_Throws()
    {
        var mask = VirtualAccountMask.Parse("XX72123370XXXXXXXYYYXXXXXX");
        var account = BankAccount.FromTrustedDigits("39102055610000370202959088");

        var act = () => mask.Apply(account);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("XX72123370XXXXXXXYYYXXXXX")]
    [InlineData("XX72123370XXXXXXXYYYXXXXXXX")]
    [InlineData("0072123370XXXXXXXYYYXXXXXX")]
    [InlineData("XX7212337YXXXXXXXYYYXXXXXX")]
    [InlineData("XX72123370XXXXXXXZZZXXXXXX")]
    [InlineData("XX72123370XXXXXXX022XXXXXX")]
    public void Parse_UnknownFormat_ThrowsInsteadOfBeingSkipped(string pattern)
    {
        var act = () => VirtualAccountMask.Parse(pattern);

        act.Should().Throw<FormatException>();
    }
}
