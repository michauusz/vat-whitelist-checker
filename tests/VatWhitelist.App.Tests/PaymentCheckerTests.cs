using System.Text;

namespace VatWhitelist.App.Tests;

public class PaymentCheckerTests
{
    private const string Company = "1810004094";
    private const string OtherCompany = "5260250274";
    private const string Account = "39102055610000370202959088";

    private static readonly DateOnly Date = new(2026, 12, 27);

    [Fact]
    public void Check_ActiveAndExemptTaxpayers_AreExplained()
    {
        Check(Company, Account, active: Account).Should().Match<CheckedPayment>(payment =>
            payment.Status == PaymentStatus.Listed && payment.Explanation == "Podatnik VAT czynny." && payment.Account!.Digits == Account);
        Check(Company, Account, exempt: Account).Should().Match<CheckedPayment>(payment =>
            payment.Status == PaymentStatus.Listed && payment.Explanation == "Podatnik VAT zwolniony." && payment.Taxpayer == TaxpayerStatus.Exempt);
    }

    [Fact]
    public void Check_VirtualAccount_IsExplained()
    {
        var mask = VirtualAccountMask.Parse("XX10205561YYYYXXXXXXXXXXXX");
        Assert.True(BankAccount.TryParse(Account, out var account));

        var payment = Check(Company, Account, active: mask.Apply(account), mask: mask);

        payment.Status.Should().Be(PaymentStatus.Listed);
        payment.Explanation.Should().Contain("rachunek wirtualny");
    }

    [Fact]
    public void Check_UnknownPair_SaysThatTheReasonIsNotKnown()
    {
        var payment = Check(OtherCompany, Account, active: Account);

        payment.Status.Should().Be(PaymentStatus.NotListed);
        payment.Explanation.Should().Contain("nie ma tego konta dla tego NIP-u").And.Contain("nie mówi dlaczego");
    }

    [Fact]
    public void Check_TaxpayerWithoutAccounts_IsNotListed()
    {
        var payment = Check(Company, Account, active: string.Empty);

        payment.Status.Should().Be(PaymentStatus.NotListed);
        payment.Explanation.Should().Contain("żadnego konta");
    }

    [Theory]
    [InlineData("1810004095", Account, "NIP jest błędny*")]
    [InlineData("", Account, "Brak NIP-u.")]
    [InlineData(Company, "", "Brak numeru konta.")]
    [InlineData(Company, "39102055610000370202959089", "Numer konta jest błędny*")]
    [InlineData(Company, "1,02056E+25", "Excel skrócił*")]
    [InlineData(Company, "3.9102E+25", "Excel skrócił*")]
    [InlineData(Company, "4E+25", "Excel skrócił*")]
    [InlineData(Company, "39102055610000300000000000", "Excel skrócił*")]
    [InlineData(Company, "9 102 055 610 000 300 000 000 000", "Excel skrócił*")]
    [InlineData("1,81E+09", Account, "Excel skrócił NIP*")]
    [InlineData(Company, "DE89370400440532013000", "To nie jest polski numer konta.")]
    [InlineData(Company, "PL39102055610000370202959089", "Numer konta jest błędny*")]
    [InlineData("x", "y", "NIP jest błędny*Numer konta jest błędny*")]
    [InlineData("", "", "Brak NIP-u. Brak numeru konta.")]
    public void Check_WrongNumbers_AreExplained(string nip, string account, string explanation)
    {
        var payment = Check(nip, account, active: Account);

        payment.Status.Should().Be(PaymentStatus.InvalidData);
        payment.Explanation.Should().Match(explanation);
    }

    [Theory]
    [InlineData(" 181-000-40-94 ", "PL 39 1020 5561 0000 3702 0295 9088")]
    [InlineData("PL1810004094", "39-1020-5561-0000-3702-0295-9088")]
    [InlineData("'1810004094", "'39102055610000370202959088")]
    public void Check_NumbersWrittenInOtherWays_AreRecognized(string nip, string account) =>
        Check(nip, account, active: Account).Status.Should().Be(PaymentStatus.Listed);

    [Fact]
    public void Check_NumbersProtectedAgainstExcel_AreRecognized()
    {
        var table = CsvTable.Read(Encoding.UTF8.GetBytes($"NIP;Konto\n=\"{Company}\";=\"{Account}\"\n\"=\"\"{Company}\"\"\";\"=\"\"{Account}\"\"\"\n"));

        var payments = PaymentChecker.Check(
            table, PaymentColumns.Find(table), Whitelist([Hash(Account)]), TestContext.Current.CancellationToken);

        payments.Should().HaveCount(2).And.OnlyContain(payment => payment.Status == PaymentStatus.Listed);
    }

    [Fact]
    public void Check_ManyPayments_KeepsTheirOrder()
    {
        var rows = Enumerable.Range(0, 2000).Select(i => i % 3 == 0 ? $"{Company};{Account}" : $"{OtherCompany};{Account}");
        var table = CsvTable.Read(Encoding.UTF8.GetBytes($"NIP;Konto\n{string.Join('\n', rows)}"));

        var payments = PaymentChecker.Check(
            table, PaymentColumns.Find(table), Whitelist([Hash(Account)]), TestContext.Current.CancellationToken);

        payments.Select(payment => payment.Row.LineNumber).Should().Equal(Enumerable.Range(2, 2000));
        payments.Index().Should().OnlyContain(payment => (payment.Item.Status == PaymentStatus.Listed) == (payment.Index % 3 == 0));
    }

    private static CheckedPayment Check(
        string nip,
        string account,
        string? active = null,
        string? exempt = null,
        VirtualAccountMask? mask = null)
    {
        var row = new CsvRow(1, [nip, account]);
        var whitelist = Whitelist(active is null ? [] : [Hash(active)], exempt is null ? [] : [Hash(exempt)], mask is null ? [] : [mask]);

        return PaymentChecker.Check(
            new CsvTable(';', [row]),
            new PaymentColumns(0, 1, HeaderRow: null, FirstDataRow: 0),
            whitelist,
            TestContext.Current.CancellationToken).Single();
    }

    // One round instead of 5000 keeps the tests fast. The real number is covered by CommandLineAppTests.
    private static WhitelistSnapshot Whitelist(UInt128[] active, UInt128[]? exempt = null, VirtualAccountMask[]? masks = null) =>
        new(Date, hashRounds: 1, active, exempt ?? [], masks ?? []);

    private static UInt128 Hash(string account) =>
        FlatFileHash.Compute(Date, Nip.FromTrustedDigits(Company), account, rounds: 1);
}
