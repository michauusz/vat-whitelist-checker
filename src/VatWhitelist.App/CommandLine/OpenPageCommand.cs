using System.ComponentModel;
using VatWhitelist.App.Confirming;
using VatWhitelist.App.Web;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.CommandLine;

/// <summary>Starts the page and keeps it working until the window is closed.</summary>
internal sealed class OpenPageCommand(TextWriter output, WhitelistStore store, Confirmer confirmer, TimeProvider clock, Action<Uri> openBrowser)
{
    public async Task<int> RunAsync(bool shouldOpenBrowser, CancellationToken cancellationToken)
    {
        await using var site = await LocalSite.StartAsync(store, confirmer, clock, cancellationToken);

        output.WriteLine("Strona działa tylko na tym komputerze, pod adresem:");
        output.WriteLine($"  {site.Address}");
        output.WriteLine();
        output.WriteLine("Zostaw to okno otwarte. Żeby zakończyć program, zamknij je albo naciśnij Ctrl+C.");

        if (shouldOpenBrowser)
        {
            try
            {
                openBrowser(site.Address);
            }
            catch (Exception e) when (e is Win32Exception or PlatformNotSupportedException or FileNotFoundException)
            {
                output.WriteLine("Nie udało się otworzyć przeglądarki. Skopiuj do niej adres podany wyżej.");
            }
        }

        await site.WaitForShutdownAsync(cancellationToken);
        return 0;
    }
}
