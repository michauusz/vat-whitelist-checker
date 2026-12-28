using System.Diagnostics;
using System.Globalization;
using System.Text;
using VatWhitelist.App.CommandLine;

// The messages are in Polish, so the ones that come from the libraries should be too.
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("pl-PL");
Console.OutputEncoding = Encoding.UTF8;

using var http = new HttpClient();
return await new CommandLineApp(Console.Out, Console.Error, http, TimeProvider.System, OpenBrowser).RunAsync(args);

static void OpenBrowser(Uri address) => Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true })?.Dispose();
