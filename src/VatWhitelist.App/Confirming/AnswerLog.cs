using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using VatWhitelist.App.Checking;
using VatWhitelist.Core;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.Confirming;

/// <summary>
/// Writes every answer to the disk as soon as it comes. The report is created at the end, and until then a closed window,
/// a crash or a power failure would lose identifiers that nobody can ask for again.
/// </summary>
internal sealed class AnswerLog
{
    private const int MaxFiles = 3;

    private static readonly string[] Names =
        ["NIP", "Konto", "Lista z dnia", "Odpowiedź ministerstwa", "Identyfikator zapytania", "Data odpowiedzi"];

    private readonly string _folder;
    private readonly string _name;
    private int _number = 1;

    private AnswerLog(string folder, DateOnly today)
    {
        _folder = folder;
        _name = $"potwierdzenia-{today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
    }

    /// <summary>The file with the answers, or <c>null</c> when nothing has been saved yet. It can have also other answers of the same day.</summary>
    public string? SavedIn { get; private set; }

    private string FilePath => Path.Combine(_folder, _number == 1 ? $"{_name}.csv" : $"{_name}-{_number}.csv");

    /// <summary>Checks at once that the answers can be saved. Later the questions would already have used the limit.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public static AnswerLog Open(string folder, DateOnly today)
    {
        Directory.CreateDirectory(folder);
        var log = new AnswerLog(folder, today);
        log.Append();
        return log;
    }

    public void Add(Nip nip, BankAccount account, DateOnly date, Confirmation answer)
    {
        Append(
            nip.Digits,
            ReportWriter.InGroups(account),
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            answer.IsAssigned == true ? "TAK" : "NIE",
            answer.RequestId ?? string.Empty,
            answer.AnsweredAt ?? string.Empty);
        SavedIn = FilePath;
    }

    private void Append(params string[] cells)
    {
        using var file = OpenFree();
        if (file.Position == 0)
        {
            file.Write([.. Encoding.UTF8.Preamble, .. ToLine(Names)]);
        }

        if (cells.Length > 0)
        {
            file.Write(ToLine(cells));
        }

        // Without this, a power failure could still lose what the program believes to be saved.
        file.Flush(flushToDisk: true);
    }

    /// <summary>Somebody can look at the file in Excel, which locks it. Then the next answers go to another one.</summary>
    private FileStream OpenFree()
    {
        while (true)
        {
            try
            {
                return LocalFile.WhenFree(() => new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.None));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && _number < MaxFiles)
            {
                _number++;
            }
        }
    }

    private static byte[] ToLine(string[] cells)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using (var csv = new CsvWriter(text, new CsvConfiguration(CultureInfo.InvariantCulture) { Delimiter = ReportWriter.Separator }))
        {
            foreach (var cell in cells)
            {
                csv.WriteField(cell);
            }

            csv.NextRecord();
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }
}
