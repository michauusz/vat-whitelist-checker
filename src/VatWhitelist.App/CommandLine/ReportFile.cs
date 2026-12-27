using System.Globalization;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <summary>Where the report goes.</summary>
/// <param name="inputPath">The file that is checked.</param>
/// <param name="chosenPath">The path given by the user, or <c>null</c> for a new file next to the input.</param>
/// <param name="date">The date of the list, a part of the default name.</param>
internal sealed class ReportFile(string inputPath, string? chosenPath, DateOnly date)
{
    /// <summary>Finds the problems that can be found before the long download.</summary>
    public void Validate()
    {
        if (chosenPath is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(chosenPath) || Directory.Exists(chosenPath))
        {
            throw new InputException("Podaj w --output nazwę pliku, na przykład raport.csv.");
        }

        var target = Path.GetFullPath(chosenPath);
        if (target.Equals(Path.GetFullPath(inputPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InputException("Raport nie może zastąpić sprawdzanego pliku. Podaj inną nazwę w --output.");
        }

        if (!Directory.Exists(Path.GetDirectoryName(target)))
        {
            throw new InputException($"Nie ma folderu na raport: {Path.GetDirectoryName(target)}");
        }
    }

    /// <summary>
    /// Writes the report under a temporary name first, so an interrupted program or a full disk cannot leave a part of it,
    /// which would look like a complete one.
    /// </summary>
    /// <returns>The full path of the report.</returns>
    public string Save(Action<Stream> write)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(chosenPath ?? inputPath))!;
        var temporaryPath = Path.Combine(folder, $"raport-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = File.Create(temporaryPath))
            {
                write(file);
            }

            return chosenPath is null ? MoveToFreeName(temporaryPath, folder) : MoveTo(temporaryPath, Path.GetFullPath(chosenPath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Nie udało się zapisać raportu w folderze {folder}. Jeśli poprzedni raport jest otwarty w Excelu, zamknij go i spróbuj ponownie.");
        }
        finally
        {
            LocalFile.TryDelete(temporaryPath);
        }
    }

    private static string MoveTo(string temporaryPath, string target) => LocalFile.WhenFree(() =>
    {
        File.Move(temporaryPath, target, overwrite: true);
        return target;
    });

    /// <summary>The program never overwrites a file on its own, because somebody could have made notes in an earlier report.</summary>
    private string MoveToFreeName(string temporaryPath, string folder)
    {
        var name = $"{Path.GetFileNameWithoutExtension(inputPath)}-raport-{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        for (var i = 1; ; i++)
        {
            var target = Path.Combine(folder, i == 1 ? $"{name}.csv" : $"{name}-{i}.csv");

            // The check is inside, because another program can take the name at any moment. Then the next try sees the file.
            var isMoved = LocalFile.WhenFree(() =>
            {
                if (File.Exists(target))
                {
                    return false;
                }

                File.Move(temporaryPath, target, overwrite: false);
                return true;
            });

            if (isMoved)
            {
                return target;
            }
        }
    }
}
