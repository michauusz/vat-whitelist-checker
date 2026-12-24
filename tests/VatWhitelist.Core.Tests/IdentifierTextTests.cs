namespace VatWhitelist.Core.Tests;

public class IdentifierTextTests
{
    [Fact]
    public void ToDigits_DigitsOfAnotherAlphabet_AreRejected()
    {
        // char.IsDigit accepts these, and a check digit computed from them would be meaningless.
        IdentifierText.ToDigits("١٢٣", length: 3).Should().BeNull();
    }
}
