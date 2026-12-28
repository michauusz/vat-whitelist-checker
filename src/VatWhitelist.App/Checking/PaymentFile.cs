using VatWhitelist.App.Csv;

namespace VatWhitelist.App.Checking;

/// <summary>A file with payments, ready to be checked.</summary>
public sealed record PaymentFile(CsvTable Table, PaymentColumns Columns)
{
    /// <summary>The number of payments in the file.</summary>
    public int Count => Table.Rows.Count - Columns.FirstDataRow;

    /// <param name="content">The CSV file.</param>
    /// <param name="nipColumn">The name or number of the column with NIPs, or <c>null</c> to find it.</param>
    /// <param name="accountColumn">The same for the bank account.</param>
    /// <exception cref="InputException">The user has to change the file or choose the columns.</exception>
    public static PaymentFile Read(byte[] content, string? nipColumn = null, string? accountColumn = null)
    {
        var table = CsvTable.Read(content);
        var file = new PaymentFile(table, PaymentColumns.Find(table, nipColumn, accountColumn));
        return file.Count > 0 ? file : throw new InputException("W pliku nie ma żadnych przelewów.");
    }
}
