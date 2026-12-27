namespace VatWhitelist.FlatFile.Tests;

public class LocalFileTests
{
    [Theory]
    [InlineData(typeof(FileNotFoundException))]
    [InlineData(typeof(DirectoryNotFoundException))]
    public void WhenFree_MissingFile_DoesNotWait(Type error)
    {
        var attempts = 0;

        // Waiting would not help, and it would delay the first start of every day.
        var act = () => LocalFile.WhenFree<string>(() =>
        {
            attempts++;
            throw (Exception)Activator.CreateInstance(error)!;
        });

        act.Should().Throw<IOException>();
        attempts.Should().Be(1);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void WhenFree_FileInUse_TriesAgain(Type error)
    {
        var attempts = 0;

        var result = LocalFile.WhenFree(() =>
            ++attempts < 3 ? throw (Exception)Activator.CreateInstance(error)! : "done");

        result.Should().Be("done");
        attempts.Should().Be(3);
    }
}
