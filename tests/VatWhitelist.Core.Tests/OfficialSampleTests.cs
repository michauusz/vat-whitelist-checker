namespace VatWhitelist.Core.Tests;

public class OfficialSampleTests
{
    [Fact]
    public void Check_EveryOfficialPair_IsListed()
    {
        var snapshot = OfficialSample.Load(OfficialSample.RealDate);

        var results = OfficialSample.Pairs.Select(pair => snapshot.Check(pair.Nip, pair.Account)).ToList();

        results.Should().HaveCount(17).And.OnlyContain(result => result.IsAccountListed);
        results.Count(result => result.Taxpayer == TaxpayerStatus.Active).Should().Be(15);
        results.Count(result => result.Taxpayer == TaxpayerStatus.Exempt).Should().Be(2);
    }

    [Theory]
    [InlineData("17102055612150976534289857")]
    [InlineData("19102055612143765789973554")]
    [InlineData("29102055614444789887664831")]
    public void Check_OfficialVirtualAccount_IsFoundThroughItsMask(string account)
    {
        var snapshot = OfficialSample.Load(OfficialSample.RealDate);

        var result = snapshot.Check(Nip.FromTrustedDigits("1810004094"), BankAccount.FromTrustedDigits(account));

        result.IsAccountListed.Should().BeTrue();
        result.MatchedMask!.Pattern.Should().Be("XX10205561YYYYXXXXXXXXXXXX");
    }

    [Fact]
    public void Check_AccountOfAnotherTaxpayer_IsNotListed()
    {
        var snapshot = OfficialSample.Load(OfficialSample.RealDate);
        var (nip, _) = OfficialSample.Pairs[0];
        var (_, someoneElsesAccount) = OfficialSample.Pairs[1];

        snapshot.Check(nip, someoneElsesAccount).Should().Be(new WhitelistCheck(false, TaxpayerStatus.Unknown));
    }

    [Fact]
    public void Check_ListFromAnotherDay_FindsNothing()
    {
        var snapshot = OfficialSample.Load(OfficialSample.RealDate.AddDays(1));

        OfficialSample.Pairs.Should().OnlyContain(pair => !snapshot.Check(pair.Nip, pair.Account).IsAccountListed);
    }
}
