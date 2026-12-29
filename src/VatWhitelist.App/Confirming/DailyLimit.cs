using System.Globalization;
using System.Text;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.Confirming;

/// <summary>
/// Counts the requests sent today. The Ministry accepts 5000 a day, and after that it can block not only the API
/// but also its search page until midnight, so the program stops earlier.
/// </summary>
internal sealed class DailyLimit(string path, TimeProvider clock)
{
    /// <summary>Leaves something for other programs that use the same internet connection.</summary>
    public const int Requests = 4500;

    /// <summary>
    /// Counts one request. It has to be called right before every request, also a repeated one. Taking more in advance would lose
    /// the unused part after a failure, and after midnight it would count for the wrong day.
    /// </summary>
    /// <returns><c>false</c> when the limit is used up.</returns>
    public bool TryTake()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        // Nobody else can open the file at the same time, so two running programs cannot take the same request.
        using var file = LocalFile.WhenFree(() => new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        var today = PolishCalendar.Today(clock).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var used = ReadUsed(file, today);
        if (used >= Requests)
        {
            return false;
        }

        // The text always has the same length, so the old one is replaced and there is no moment when the file is empty.
        file.Position = 0;
        file.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{today} {used + 1:D4}")));
        file.SetLength(file.Position);
        return true;
    }

    /// <summary>A file from another day, or a damaged one, means that nothing is known about today.</summary>
    private static int ReadUsed(FileStream file, string today)
    {
        using var reader = new StreamReader(file, leaveOpen: true);
        return reader.ReadToEnd().Split(' ') is [var day, var count]
            && day == today
            && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var used)
                ? used
                : 0;
    }
}
