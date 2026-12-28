using System.Text;

namespace VatWhitelist.App.Tests;

public class CsvTableTests
{
    private const string Polish = "Nazwa;NIP\nŻółta Łódź;1\n";

    public static TheoryData<string, byte[]> Encodings => new()
    {
        { "UTF-8", Encoding.UTF8.GetBytes(Polish) },
        { "UTF-8 with a signature", [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(Polish)] },
        { "UTF-16", [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(Polish)] },
        { "UTF-16 big-endian", [.. Encoding.BigEndianUnicode.Preamble, .. Encoding.BigEndianUnicode.GetBytes(Polish)] },
        { "Windows-1250", CodePagesEncodingProvider.Instance.GetEncoding(1250)!.GetBytes(Polish) },
    };

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Read_PolishLetters_AreCorrectInEveryEncoding(string name, byte[] file)
    {
        var table = CsvTable.Read(file);

        table.Rows[0].Cells.Should().Equal(["Nazwa", "NIP"], name);
        table.Rows[1].Cells.Should().Equal(["Żółta Łódź", "1"], name);
    }

    [Theory]
    [InlineData("a;b;c\n1;2;3", ';')]
    [InlineData("a,b,c\n1,2,3", ',')]
    [InlineData("a\tb\tc\n1\t2\t3", '\t')]
    [InlineData("a|b|c\n1|2|3", '|')]
    [InlineData("Kwota;NIP;Konto\n1,50;1;2\n2,50;1;2", ';')]
    [InlineData("Raport, wersja 2, z dnia, dzisiaj\na;b;c\n1;2;3", ';')]
    [InlineData("a;b\n\"x, y, z\";2", ';')]
    [InlineData("NIP;Konto;Kwota;Adres\n1;2;1234,50;ul. Długa 5, lok. 3, 00-001 Warszawa, mazowieckie", ';')]
    [InlineData("5260250274;39102055610000370202959088;1,5;a, b, c, d, e", ';')]
    public void Read_Separator_IsRecognized(string text, char expected) => Read(text).Separator.Should().Be(expected);

    [Theory]
    [InlineData("sep=,\na,b;c\n1,2;3")]
    [InlineData("SEP=,\r\na,b;c\r\n1,2;3")]
    public void Read_SeparatorGivenInTheFirstLine_IsUsedAndNotTreatedAsData(string text)
    {
        var table = Read(text);

        table.Separator.Should().Be(',');
        table.Rows.Select(row => row.LineNumber).Should().Equal(2, 3);
        table.Rows[0].Cells.Should().Equal("a", "b;c");
    }

    [Theory]
    [InlineData("sep=\"\na;b")]
    [InlineData("sep= \na;b")]
    [InlineData("sep=x\na;b")]
    public void Read_ImpossibleSeparatorInTheFirstLine_IsAnOrdinaryRow(string text) => Read(text).Rows[^1].Cells.Should().Equal("a", "b");

    [Fact]
    public void Read_LineNumbers_PointToTheBeginningOfTheRow()
    {
        var table = Read("a;b\n\n\"two\nlines\";1\n;;\n  ; \nc;2\n\"x\r\ny\";3\nd;4");

        table.Rows.Select(row => (row.LineNumber, row[0])).Should().Equal((1, "a"), (3, "two\nlines"), (7, "c"), (8, "x\r\ny"), (10, "d"));
    }

    [Fact]
    public void Read_QuotesInsideAName_AreFine()
    {
        var table = Read("Nazwa;NIP\nP.H.U. \"Kowalski\" s.c.;1\n\"Zakład \"\"Iskra\"\"; Łódź\";2\n");

        table.Rows.Select(row => row[0]).Should().Equal("Nazwa", "P.H.U. \"Kowalski\" s.c.", "Zakład \"Iskra\"; Łódź");
    }

    [Theory]
    [InlineData("Nazwa;NIP\nA;1\n\"Kowalski;2\nB;3\nC;4\n")]
    [InlineData("Nazwa;NIP\nA;1\n\"Kowalski;2\nB;3\n\"C\";4\nD;5\n")]
    [InlineData("Nazwa;NIP;Opis\nA;1;x\n\"Kowalski;2;y\nP.H.U. \"Nowak\" s.c.;3;\"z\" 1\n")]
    [InlineData("Nazwa;NIP\nA;1\n\"Kowalski;2\nZakład Iskra\";3\n")]
    [InlineData("Nazwa;NIP;Opis\nA;1;x\nB;2;\"y\nC;3;z\nD;4;w\"\n")]
    [InlineData("Nazwa;NIP;Opis\nA;1;x\nB;2;\"y\nC;3\n")]
    [InlineData("Nazwa;NIP;Opis;Uwagi\nA;1;x;y\nB;2;\"x\nC \"c\";ok \"y\"\n")]
    [InlineData("Nazwa;NIP\rA;1\r\"Kowalski;2\rB;3\r")]
    public void Read_QuotationMarkThatIsNotClosed_IsAnErrorBecauseItHidesRows(string text)
    {
        var act = () => Read(text);

        act.Should().Throw<InputException>().WithMessage("*wierszu 3*");
    }

    [Fact]
    public void Read_AddressInSeveralLines_IsFine()
    {
        var table = Read("Nazwa,Adres,NIP\nA,\"ul. Długa 5, lok. 3\n00-001 Warszawa\",1\n");

        table.Rows[1].Cells.Should().Equal("A", "ul. Długa 5, lok. 3\n00-001 Warszawa", "1");
    }

    [Theory]
    [InlineData(new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14 })]
    [InlineData(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1 })]
    public void Read_ExcelWorkbook_ExplainsWhatToDo(byte[] file)
    {
        var act = () => CsvTable.Read(file);

        act.Should().Throw<InputException>().WithMessage("*Excel*CSV*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n;;\n")]
    public void Read_NothingInside_GivesNoRows(string text) => Read(text).Rows.Should().BeEmpty();

    [Fact]
    public void Cell_RowTooShort_IsEmpty() => Read("a;b;c\n1").Rows[1][2].Should().BeEmpty();

    private static CsvTable Read(string text) => CsvTable.Read(Encoding.UTF8.GetBytes(text));
}
