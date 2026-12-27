using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <summary>Shows how the list is being prepared. When the output goes to a file, it writes only one line for every step.</summary>
internal sealed class ConsoleProgress(TextWriter output, bool canRewriteLine) : IProgress<ListProgress>
{
    private ListStep? _step;
    private long _percent;

    public void Report(ListProgress value)
    {
        if (_step != value.Step)
        {
            output.WriteLine(value.Step == ListStep.Downloading
                ? "Pobieram listę ministerstwa, około 250 MB. Robię to raz dla każdego dnia..."
                : "Rozpakowuję i sprawdzam listę, to potrwa do minuty...");
            _step = value.Step;
        }

        if (!canRewriteLine || value.Step != ListStep.Downloading || value.TotalBytes is not > 0)
        {
            return;
        }

        var percent = value.DownloadedBytes * 100 / value.TotalBytes.Value;
        if (percent != _percent)
        {
            _percent = percent;
            output.Write(percent == 100 ? "\r     \r" : $"\r{percent}%");
        }
    }
}
