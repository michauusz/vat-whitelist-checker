using System.Text;

namespace VatWhitelist.App.Tests;

public class PaymentColumnsTests
{
    private const string Payment = "5260250274;39102055610000370202959088";
    private const string OtherAccount = "70102035709724546729803218";

    [Theory]
    [InlineData("NIP;Konto")]
    [InlineData("nip;NUMER KONTA")]
    [InlineData("NIP kontrahenta;Rachunek odbiorcy")]
    [InlineData("Nr NIP;Nr rachunku bankowego")]
    [InlineData("kontrahent_nip;IBAN")]
    [InlineData("Dostawca (NIP);NRB")]
    public void Find_UsualNames_AreRecognized(string header) =>
        Find($"{header}\n{Payment}").Should().Be(new PaymentColumns(0, 1, HeaderRow: 0, FirstDataRow: 1));

    [Fact]
    public void Find_OtherColumnsAndOrder_DoNotMatter() =>
        Find("Lp;Konto;Kwota;NIP\n1;2;3;4").Should().Be(new PaymentColumns(3, 1, HeaderRow: 0, FirstDataRow: 1));

    [Fact]
    public void Find_TitleAboveTheTable_IsSkipped()
    {
        // The lines above the table look like names of columns, but they are about the company that pays.
        var text = $"NIP: 1810004094;Konto główne\nNIP: 1810004094;Rachunek: 39102055610000370202959088\nNIP;Konto\n{Payment}";

        Find(text).Should().Be(new PaymentColumns(0, 1, HeaderRow: 2, FirstDataRow: 3));
    }

    [Theory]
    [InlineData("NIP;Rachunek nadawcy;Rachunek odbiorcy", null, 3)]
    [InlineData("NIP;Konto;Konto 2", null, 3)]
    [InlineData("NIP;Rachunek nadawcy;Nr rach. odbiorcy (26 cyfr)", null, 3)]
    [InlineData("NIP nabywcy;NIP sprzedawcy;Konto", 2, null)]
    [InlineData("NIP nabywcy;\"NIP\nsprzedawcy\";Konto", 2, null)]
    public void Find_SeveralMatchingNames_AsksInsteadOfGuessing(string header, int? exampleNip, int? exampleAccount)
    {
        var act = () => Find($"{header}\n1;2;3");

        var question = act.Should().Throw<ColumnChoiceException>().WithMessage("*kilka kolumn*").Which;
        question.ExampleNip.Should().Be(exampleNip);
        question.ExampleAccount.Should().Be(exampleAccount);
        question.Columns.Select(column => column.Number).Should().Equal(1, 2, 3);
    }

    [Theory]
    [InlineData($"NIP;Konto;Odbiorca\n{Payment};{OtherAccount}")]
    [InlineData($"NIP;Konto;Odbiorca\n{Payment};\n{Payment};{OtherAccount}")]
    [InlineData($"NIP;Konto;Odbiorca\n5260250274;;{OtherAccount}")]
    [InlineData($"NIP;Konto;Odbiorca\n{Payment};=\"{OtherAccount}\"")]
    public void Find_OtherColumnWithDifferentAccounts_AsksAlsoWhenItsNameSaysNothing(string text)
    {
        var act = () => Find(text);

        act.Should().Throw<InputException>().WithMessage("*kilka kolumn z kontem: 2 „Konto”, 3 „Odbiorca”*");
    }

    [Fact]
    public void Find_TheSameAccountsInAnotherColumn_AreNotAProblem()
    {
        // This is what an earlier report looks like.
        Find("NIP;Konto;Wynik;Sprawdzony numer\n5260250274;39102055610000370202959088;x;PL39 1020 5561 0000 3702 0295 9088")
            .AccountColumn.Should().Be(1);
    }

    [Fact]
    public void Find_OtherColumnWithNips_Asks()
    {
        var act = () => Find($"NIP;Konto;Dostawca\n{Payment};1810004094\n{Payment};\n{Payment};zagraniczny");

        act.Should().Throw<InputException>().WithMessage("*kilka kolumn z NIP-em: 1 „NIP”, 3 „Dostawca”*");
    }

    [Fact]
    public void Find_NumberThatLooksLikeANipByAccident_IsNotAProblem() =>
        Find($"NIP;Konto;Zamówienie\n{Payment};1810004094\n{Payment};1810004095\n{Payment};1810004096").NipColumn.Should().Be(0);

    [Fact]
    public void Find_ColumnChosenByTheUser_IsNotQuestioned() =>
        Find($"NIP;Konto;Odbiorca\n{Payment};{OtherAccount}", account: "2").AccountColumn.Should().Be(1);

    [Fact]
    public void Find_PaymentAboveARowThatLooksLikeNames_IsNotSkipped() =>
        Find($"A;{Payment};x\nB;{Payment};korekta\nC;{Payment};NIP;konto").Should().Be(new PaymentColumns(1, 2, HeaderRow: null, FirstDataRow: 0));

    [Fact]
    public void Find_NumbersOfThePayerInSeparateCellsAboveTheTable_Asks()
    {
        var act = () => Find($"NIP;1810004094;Rachunek;{OtherAccount}\nLp;Nazwa;NIP;Konto\n1;A;{Payment}");

        act.Should().Throw<ColumnChoiceException>();
    }

    [Theory]
    [InlineData("2", null)]
    [InlineData(null, "3")]
    public void Find_OneColumnByNumber_NeedsANameInThatPlace(string? nip, string? account)
    {
        // The first line and the last payment contain words that look like names of the other column.
        var text = $"Wyciąg z rachunku, NIP;;\nKontrahent;NIP dostawcy;Nr rach.\nA;{Payment}\nB;{Payment}\nkonto;NIP;konto";

        Find(text, nip, account).Should().Be(new PaymentColumns(1, 2, HeaderRow: 1, FirstDataRow: 2));
    }

    [Theory]
    [InlineData("Kontakt;NIP;Konto", 1, 2)]
    [InlineData("numer_konta;NIP;Kontrahent", 1, 0)]
    public void Find_SimilarWords_AreNotConfused(string header, int nip, int account) =>
        Find($"{header}\na;b;c").Should().Be(new PaymentColumns(nip, account, HeaderRow: 0, FirstDataRow: 1));

    [Fact]
    public void Describe_GivesTheNumberAndTheName()
    {
        var table = CsvTable.Read(Encoding.UTF8.GetBytes($"NIP;\"Numer\nkonta\"\n{Payment}"));
        var withoutNames = CsvTable.Read(Encoding.UTF8.GetBytes(Payment));

        PaymentColumns.Find(table).Describe(table, 1).Should().Be("2 „Numer konta”");
        PaymentColumns.Find(withoutNames).Describe(withoutNames, 1).Should().Be("2");
    }

    [Theory]
    [InlineData("rachunek ODBIORCY")]
    [InlineData("3")]
    public void Find_ColumnChosenByTheUser_ResolvesTheDoubt(string account) =>
        Find("NIP;Rachunek nadawcy;Rachunek odbiorcy\n1;2;3", account: account)
            .Should().Be(new PaymentColumns(0, 2, HeaderRow: 0, FirstDataRow: 1));

    [Theory]
    [InlineData("Firma;Numer\n1;2\n3;4", 0, 1)]
    [InlineData("Tytuł;\nFirma;Numer\n1;2", 1, 2)]
    [InlineData("Firma;Numer (26 cyfr)\n1;2", 0, 1)]
    [InlineData("Firma;Numer\n;\n3;4", 0, 1)]
    [InlineData("Tytuł;\n1;2", null, 0)]
    [InlineData("Kowalski;\n5260250274;39102055610000370202959088\na;b", null, 0)]
    [InlineData("1;2\n3;4", null, 0)]
    [InlineData("zły nip 1;\n3;4", null, 0)]
    [InlineData("brak;2\n3;4", null, 0)]
    public void Find_BothColumnsByNumber_SkipsOnlyNamesAndWhatIsAboveThem(string text, int? headerRow, int firstDataRow) =>
        Find(text, "1", "2").Should().Be(new PaymentColumns(0, 1, headerRow, firstDataRow));

    [Theory]
    [InlineData("0", "2")]
    [InlineData("1", "3")]
    [InlineData("2", "2")]
    [InlineData("Dostawca", "2")]
    public void Find_WrongChoice_IsAnError(string nip, string account)
    {
        var act = () => Find("NIP;Konto\n1;2", nip, account);

        act.Should().Throw<InputException>();
    }

    [Fact]
    public void Find_NoHeader_UsesTheFirstPayment() =>
        Find($"Firma;{Payment}\nInna;1;2").Should().Be(new PaymentColumns(1, 2, HeaderRow: null, FirstDataRow: 0));

    [Theory]
    [InlineData("Firma;Kwota\nA;1")]
    [InlineData("39102055610000370202959088;5260250274;39102055610000370202959088")]
    [InlineData("NIP;Firma\n5260250274;A")]
    public void Find_NothingObvious_ListsTheColumns(string text)
    {
        var act = () => Find(text);

        act.Should().Throw<ColumnChoiceException>().WithMessage("Nie wiem*").Which.Columns.Should().HaveCountGreaterThan(1);
    }

    [Fact]
    public void Find_ChosenColumnMissing_IsNotReplacedWithAGuess()
    {
        var act = () => Find(Payment, nip: "Dostawca");

        act.Should().Throw<InputException>();
    }

    [Fact]
    public void Find_EmptyFile_IsAnError()
    {
        var act = () => Find("\n");

        act.Should().Throw<InputException>().WithMessage("*pusty*");
    }

    private static PaymentColumns Find(string text, string? nip = null, string? account = null) =>
        PaymentColumns.Find(CsvTable.Read(Encoding.UTF8.GetBytes(text)), nip, account);
}
