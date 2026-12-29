using VatWhitelist.App.Confirming;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <summary>Shows how the list is being prepared and how the Ministry answers. When the output goes to a file, it writes only one line for every step.</summary>
internal sealed class ConsoleProgress(TextWriter output, bool canRewriteLine) : IProgress<ListProgress>, IProgress<ConfirmingProgress>
{
    private ListStep? _step;
    private long _percent;
    private bool _isPercentVisible;
    private bool _isConfirming;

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

        ShowPercent(value.DownloadedBytes * 100 / value.TotalBytes.Value);
    }

    public void Report(ConfirmingProgress value)
    {
        if (!_isConfirming)
        {
            output.WriteLine($"Pytam ministerstwo o potwierdzenia, konta: {value.Total}. Ctrl+C kończy pytania, a raport i tak powstanie.");
            _isConfirming = true;
        }

        if (canRewriteLine)
        {
            ShowPercent((value.Done + 1L) * 100 / value.Total);
        }
    }

    /// <summary>Removes the percent left by a step that has not reached the end, so the next text does not stick to it.</summary>
    public void Clear()
    {
        if (_isPercentVisible)
        {
            output.Write("\r     \r");
            _isPercentVisible = false;
        }
    }

    private void ShowPercent(long percent)
    {
        if (percent == _percent)
        {
            return;
        }

        _percent = percent;
        if (percent == 100)
        {
            Clear();
            return;
        }

        output.Write($"\r{percent}%");
        _isPercentVisible = true;
    }
}
