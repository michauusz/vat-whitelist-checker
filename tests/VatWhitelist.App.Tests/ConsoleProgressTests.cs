using VatWhitelist.App.CommandLine;
using VatWhitelist.App.Confirming;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.Tests;

public class ConsoleProgressTests
{
    private static readonly ListProgress[] Steps =
    [
        new(ListStep.Downloading, 0, 1000),
        new(ListStep.Downloading, 500, 1000),
        new(ListStep.Downloading, 501, 1000),
        new(ListStep.Downloading, 1000, 1000),
        new(ListStep.Preparing),
    ];

    [Fact]
    public void Report_OnTheScreen_ShowsEveryPercentOnce()
    {
        Show(Steps, canRewriteLine: true).Should().MatchRegex(@"^Pobieram[^\r\n]*\r?\n\r50%\r +\rRozpakowuję[^\r\n]*\r?\n$");
    }

    [Fact]
    public void Report_ToAFile_WritesOneLineForEveryStep()
    {
        Show(Steps, canRewriteLine: false).Should().MatchRegex(@"^Pobieram[^\r\n]*\r?\nRozpakowuję[^\r\n]*\r?\n$");
    }

    [Fact]
    public void Report_UnknownSize_ShowsNoPercent()
    {
        Show([new(ListStep.Downloading, 500), new(ListStep.Downloading, 500, 0)], canRewriteLine: true).Should().NotContain("%");
    }

    [Fact]
    public void Clear_StepNotFinished_RemovesThePercent()
    {
        using var output = new StringWriter();
        var progress = new ConsoleProgress(output, canRewriteLine: true);

        progress.Report(new ConfirmingProgress(1, 4));
        progress.Clear();
        progress.Clear();

        output.ToString().Should().MatchRegex(@"\r50%\r +\r$");
    }

    private static string Show(ListProgress[] steps, bool canRewriteLine)
    {
        using var output = new StringWriter();
        var progress = new ConsoleProgress(output, canRewriteLine);
        foreach (var step in steps)
        {
            progress.Report(step);
        }

        return output.ToString();
    }
}
