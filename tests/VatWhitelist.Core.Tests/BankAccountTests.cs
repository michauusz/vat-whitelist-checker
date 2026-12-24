namespace VatWhitelist.Core.Tests;

public class BankAccountTests
{
    [Theory]
    [InlineData("39102055610000370202959088")]
    [InlineData("39 1020 5561 0000 3702 0295 9088")]
    [InlineData("PL39 1020 5561 0000 3702 0295 9088")]
    [InlineData("pl39102055610000370202959088")]
    [InlineData("39-1020-5561-0000-3702-0295-9088")]
    public void TryParse_UsualWaysOfWriting_GivesDigits(string text)
    {
        BankAccount.TryParse(text, out var account).Should().BeTrue();
        account!.Digits.Should().Be("39102055610000370202959088");
        account.BankCode.Should().Be("10205561");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("3910205561000037020295908")]
    [InlineData("391020556100003702029590880")]
    [InlineData("DE39102055610000370202959088")]
    [InlineData("3,91020556100004E+25")]
    [InlineData("00000000000000000000000000")]
    public void TryParse_NotAnAccount_Fails(string? text)
    {
        BankAccount.TryParse(text, out var account).Should().BeFalse();
        account.Should().BeNull();
    }

    [Theory]
    [InlineData("39102055610000370202959089")]
    [InlineData("93102055610000370202959088")]
    [InlineData("39102055610000370202950988")]
    public void TryParse_WrongDigitOrSwappedDigits_Fails(string text)
    {
        BankAccount.TryParse(text, out _).Should().BeFalse();
    }
}
