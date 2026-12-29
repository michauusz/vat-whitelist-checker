using VatWhitelist.App.Checking;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <param name="Path">The full path of the report.</param>
/// <param name="IsElsewhere">Whether the chosen file could not be replaced, so the report has another name.</param>
internal readonly record struct SavedReport(string Path, bool IsElsewhere);

/// <summary>Where the report goes.</summary>
/// <param name="inputPath">The file that is checked.</param>
/// <param name="chosenPath">The path given by the user, or <c>null</c> for a new file next to the input.</param>
/// <param name="date">The date of the list, a part of the default name.</param>
internal sealed class ReportFile(string inputPath, string? chosenPath, DateOnly date)
{
    /// <summary>Finds the problems that can be found before the long download and the questions to the Ministry.</summary>
    public void Validate()
    {
        if (chosenPath is not null)
        {
            ValidateChosenPath(chosenPath);
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(chosenPath ?? inputPath))!;
        var probePath = TemporaryPath(folder);
        try
        {
            File.Create(probePath).Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Nie można zapisać raportu w folderze {folder}. Wskaż w --output plik w innym folderze.");
        }
        finally
        {
            LocalFile.TryDelete(probePath);
        }
    }

    /// <summary>
    /// Writes the report under a temporary name first, so an interrupted program or a full disk cannot leave a part of it,
    /// which would look like a complete one.
    /// </summary>
    public SavedReport Save(Action<Stream> write)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(chosenPath ?? inputPath))!;
        var temporaryPath = TemporaryPath(folder);
        try
        {
            using (var file = File.Create(temporaryPath))
            {
                write(file);
            }

            return chosenPath is null
                ? new SavedReport(MoveToFreeName(temporaryPath, folder, number => ReportWriter.DefaultFileName(inputPath, date, number)), IsElsewhere: false)
                : MoveToChosenPath(temporaryPath, folder, Path.GetFullPath(chosenPath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Nie udało się zapisać raportu w folderze {folder}. ({e.Message})");
        }
        finally
        {
            LocalFile.TryDelete(temporaryPath);
        }
    }

    private static string TemporaryPath(string folder) => Path.Combine(folder, $"raport-{Guid.NewGuid():N}.tmp");

    private void ValidateChosenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Directory.Exists(path))
        {
            throw new InputException("Podaj w --output nazwę pliku, na przykład raport.csv.");
        }

        var target = Path.GetFullPath(path);
        if (target.Equals(Path.GetFullPath(inputPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InputException("Raport nie może zastąpić sprawdzanego pliku. Podaj inną nazwę w --output.");
        }

        if (!Directory.Exists(Path.GetDirectoryName(target)))
        {
            throw new InputException($"Nie ma folderu na raport: {Path.GetDirectoryName(target)}");
        }

        if (File.Exists(target))
        {
            ValidateReplacing(target);
        }
    }

    private static void ValidateReplacing(string target)
    {
        try
        {
            LocalFile.WhenFree(() => new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)).Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Nie można zastąpić pliku {target}. Jeśli jest otwarty w Excelu, zamknij go i spróbuj ponownie.");
        }
    }

    /// <summary>
    /// The file was free at the beginning, but somebody could have opened it since then. Another name is better than no report,
    /// because the answers of the Ministry took many minutes and a part of the daily limit.
    /// </summary>
    private static SavedReport MoveToChosenPath(string temporaryPath, string folder, string target)
    {
        try
        {
            LocalFile.WhenFree(() =>
            {
                File.Move(temporaryPath, target, overwrite: true);
                return target;
            });
            return new SavedReport(target, IsElsewhere: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var name = Path.GetFileNameWithoutExtension(target);
            var extension = Path.GetExtension(target);
            return new SavedReport(MoveToFreeName(temporaryPath, folder, number => $"{name}-{number + 1}{extension}"), IsElsewhere: true);
        }
    }

    /// <summary>The program never overwrites a file on its own, because somebody could have made notes in an earlier report.</summary>
    /// <returns>The full path of the report.</returns>
    private static string MoveToFreeName(string temporaryPath, string folder, Func<int, string> nameWithNumber)
    {
        for (var i = 1; ; i++)
        {
            var target = Path.Combine(folder, nameWithNumber(i));

            // The check is inside, because another program can take the name at any moment. Then the next try sees the file.
            var isMoved = LocalFile.WhenFree(() =>
            {
                if (Path.Exists(target))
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
