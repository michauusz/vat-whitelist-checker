namespace VatWhitelist.Core.Tests;

public class WhitelistSnapshotTests
{
    // One round keeps these tests fast. The real number of rounds is covered by the official samples.
    private const int Rounds = 1;

    private static readonly DateOnly Date = new(2026, 12, 24);
    private static readonly Nip Company = ParseNip("1810004094");
    private static readonly BankAccount Account = ParseAccount("39102055610000370202959088");
    private static readonly VirtualAccountMask ShortMask = VirtualAccountMask.Parse("XX10205561YYXXXXXXXXXXXXXX");
    private static readonly VirtualAccountMask LongMask = VirtualAccountMask.Parse("XX10205561YYYYYYYYXXXXXXXX");

    [Fact]
    public void Check_ExemptTaxpayer_IsListedAsExempt()
    {
        var snapshot = Snapshot(exempt: [Hash(Account.Digits)]);

        snapshot.Check(Company, Account).Should().Be(new WhitelistCheck(true, TaxpayerStatus.Exempt));
    }

    [Fact]
    public void Check_UnsortedHashes_FindsEveryOne()
    {
        var accounts = OfficialSample.Pairs.Select(pair => pair.Account).Distinct().ToList();
        var hashes = accounts.Select(account => Hash(account.Digits)).OrderDescending();
        var snapshot = Snapshot(active: hashes);

        accounts.Should().OnlyContain(account => snapshot.Check(Company, account).IsAccountListed);
    }

    [Fact]
    public void Check_BankWithSeveralMasks_TriesAllOfThem()
    {
        var snapshot = Snapshot(active: [Hash(LongMask.Apply(Account))], masks: [ShortMask, LongMask]);

        snapshot.Check(Company, Account).Should().Be(new WhitelistCheck(true, TaxpayerStatus.Active, LongMask));
    }

    [Fact]
    public void Check_ExemptTaxpayerWithVirtualAccount_IsListedAsExempt()
    {
        var snapshot = Snapshot(exempt: [Hash(ShortMask.Apply(Account))], masks: [ShortMask]);

        snapshot.Check(Company, Account).Should().Be(new WhitelistCheck(true, TaxpayerStatus.Exempt, ShortMask));
    }

    [Fact]
    public void Check_MasksOfOtherBanks_AreIgnored()
    {
        var snapshot = Snapshot(active: [Hash("anything")], masks: [VirtualAccountMask.Parse("XX72123370XXXXXXXYYYXXXXXX")]);

        snapshot.Check(Company, Account).Should().Be(new WhitelistCheck(false, TaxpayerStatus.Unknown));
    }

    [Theory]
    [InlineData(true, TaxpayerStatus.Active)]
    [InlineData(false, TaxpayerStatus.Exempt)]
    public void Check_TaxpayerWithoutAccounts_IsKnownButAccountIsNotListed(bool isActive, TaxpayerStatus expected)
    {
        UInt128[] nipOnly = [Hash(string.Empty)];
        var snapshot = isActive ? Snapshot(active: nipOnly) : Snapshot(exempt: nipOnly);

        snapshot.Check(Company, Account).Should().Be(new WhitelistCheck(false, expected));
    }

    [Fact]
    public void Check_EmptyList_FindsNothing()
    {
        Snapshot().Check(Company, Account).Should().Be(new WhitelistCheck(false, TaxpayerStatus.Unknown));
    }

    [Fact]
    public void Constructor_NoRounds_Throws()
    {
        var act = () => new WhitelistSnapshot(Date, hashRounds: 0, [], [], []);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static WhitelistSnapshot Snapshot(
        IEnumerable<UInt128>? active = null,
        IEnumerable<UInt128>? exempt = null,
        IEnumerable<VirtualAccountMask>? masks = null) =>
        new(Date, Rounds, active ?? [], exempt ?? [], masks ?? []);

    private static UInt128 Hash(string account) => FlatFileHash.Compute(Date, Company, account, Rounds);

    private static Nip ParseNip(string text) => Nip.TryParse(text, out var nip) ? nip : throw new FormatException(text);

    private static BankAccount ParseAccount(string text) =>
        BankAccount.TryParse(text, out var account) ? account : throw new FormatException(text);
}
