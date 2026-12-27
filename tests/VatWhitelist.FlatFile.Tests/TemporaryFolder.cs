namespace VatWhitelist.FlatFile.Tests;

internal sealed class TemporaryFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("vat-whitelist-tests-").FullName;

    public IEnumerable<string> FileNames => Directory.GetFiles(Path).Select(path => System.IO.Path.GetFileName(path));

    public string this[string fileName] => System.IO.Path.Combine(Path, fileName);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
