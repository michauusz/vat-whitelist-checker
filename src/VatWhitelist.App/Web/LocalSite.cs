using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VatWhitelist.App.Checking;
using VatWhitelist.App.Confirming;
using VatWhitelist.App.Csv;
using VatWhitelist.FlatFile;

namespace VatWhitelist.App.Web;

/// <summary>
/// The page for people who do not use the console. It works only on this computer.
/// </summary>
/// <remarks>
/// Every address starts with a random key that changes with every start. The page is reachable by every program and every user
/// of the computer, also by other people on a shared Windows server and by scripts of any website open in the browser.
/// Without the key, they get only "not found".
/// </remarks>
internal sealed class LocalSite : IAsyncDisposable
{
    private const int MaxMegabytes = 50;
    private const int MaxRequestSize = (MaxMegabytes + 1) * 1024 * 1024;
    private const int KeptChecks = 10;

    // Only own files, no other websites. A name of a company that contains HTML could not run anything.
    private const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    // By default, larger files are written to the temporary folder for a moment. Payments should not be.
    private static readonly FormOptions InMemory = new() { MemoryBufferThreshold = MaxRequestSize };

    private readonly WebApplication _app;
    private readonly WhitelistStore _store;
    private readonly Confirmer _confirmer;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<Guid, CheckJob> _checks = [];
    private int _lastNumber;

    private LocalSite(WebApplication app, WhitelistStore store, Confirmer confirmer, TimeProvider clock)
    {
        _app = app;
        _store = store;
        _confirmer = confirmer;
        _clock = clock;
    }

    /// <summary>The address of the page, with the key.</summary>
    public Uri Address { get; private set; } = null!;

    public static async Task<LocalSite> StartAsync(
        WhitelistStore store,
        Confirmer confirmer,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        // The empty builder reads no settings files and no environment variables, so nothing can open the page to the network.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Services.AddRoutingCore();
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            // Port 0 means any free one.
            options.Listen(IPAddress.Loopback, 0);
            options.Limits.MaxRequestBodySize = MaxRequestSize;
            options.AddServerHeader = false;
        });

        var site = new LocalSite(builder.Build(), store, confirmer, clock);
        var key = RandomNumberGenerator.GetHexString(32, lowercase: true);
        site.Map(key);
        await site._app.StartAsync(cancellationToken);

        var server = site._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        site.Address = new Uri($"{server}/{key}/");
        return site;
    }

    public Task WaitForShutdownAsync(CancellationToken cancellationToken) => _app.WaitForShutdownAsync(cancellationToken);

    /// <summary>Waits for the running checks, so that an unfinished download does not stay on the disk.</summary>
    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await Task.WhenAll(_checks.Values.Select(check => check.Completion));
        await _app.DisposeAsync();
    }

    private void Map(string key)
    {
        _app.Use((context, next) =>
        {
            context.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            return next(context);
        });

        var site = _app.MapGroup($"/{key}");

        // Without the slash at the end, the browser would look for the styles and the script in a wrong place.
        site.MapGet("/", (HttpContext context) => context.Request.Path.Value!.EndsWith('/')
            ? Results.Content(ReadPage(), "text/html; charset=utf-8")
            : Results.Redirect($"{context.Request.Path}/"));
        site.MapGet("/app.js", () => Results.Stream(OpenPageFile("app.js"), "text/javascript; charset=utf-8"));
        site.MapGet("/style.css", () => Results.Stream(OpenPageFile("style.css"), "text/css; charset=utf-8"));

        site.MapGet("/today", () => Results.Json(PolishCalendar.Today(_clock), Json));

        RequestDelegate start = StartCheckAsync;
        site.MapPost("/checks", start);
        site.MapGet("/checks/{id:guid}", (Guid id) =>
            _checks.TryGetValue(id, out var check) ? Results.Json(check.State, Json) : Results.NotFound());
        site.MapDelete("/checks/{id:guid}", (Guid id) =>
        {
            if (!_checks.TryGetValue(id, out var check))
            {
                return Results.NotFound();
            }

            check.Cancel();
            return Results.NoContent();
        });
        site.MapGet("/checks/{id:guid}/report", (Guid id) =>
            _checks.TryGetValue(id, out var check) && check.ReportContent is { } report
                ? Results.File(report, "text/csv; charset=utf-8", check.ReportName)
                : Results.NotFound());
    }

    private async Task StartCheckAsync(HttpContext context)
    {
        try
        {
            var form = await context.Request.ReadFormAsync(InMemory, context.RequestAborted);
            if (form.Files["file"] is not { } upload)
            {
                throw new InputException("Wybierz plik CSV.");
            }

            if (!DateOnly.TryParseExact(form["date"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw new InputException("Wybierz dzień, na który sprawdzić konta.");
            }

            using var content = new MemoryStream();
            await upload.CopyToAsync(content, context.RequestAborted);
            var file = PaymentFile.Read(content.ToArray(), Choice(form, "nipColumn"), Choice(form, "accountColumn"));

            await context.Response.WriteAsJsonAsync(new { Id = Start(upload.FileName, file, date, isConfirmed: form["confirm"] == "true") }, Json);
        }
        catch (ColumnChoiceException e)
        {
            context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            var question = new { e.Message, e.Columns, ChooseNip = e.ExampleNip is not null, ChooseAccount = e.ExampleAccount is not null };
            await context.Response.WriteAsJsonAsync(question, Json);
        }
        catch (InputException e)
        {
            await RefuseAsync(context, StatusCodes.Status422UnprocessableEntity, e.Message);
        }
        catch (BadHttpRequestException e)
        {
            await RefuseAsync(context, e.StatusCode, "Nie udało się odebrać pliku. Spróbuj jeszcze raz.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await RefuseAsync(context, StatusCodes.Status500InternalServerError, UserMessages.ExplainAny(e));
        }
    }

    private static string? Choice(IFormCollection form, string name) => string.IsNullOrEmpty(form[name]) ? null : form[name].ToString();

    private static Task RefuseAsync(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { Message = message }, Json);
    }

    private Guid Start(string fileName, PaymentFile file, DateOnly date, bool isConfirmed)
    {
        // Reports are kept in memory, so the oldest ones make place for new ones. A check that is still running stays.
        var forgotten = _checks.Where(check => check.Value.Completion.IsCompleted)
            .OrderByDescending(check => check.Value.Number)
            .Skip(KeptChecks - 1);
        foreach (var (oldId, _) in forgotten)
        {
            _checks.TryRemove(oldId, out _);
        }

        var id = Guid.NewGuid();
        _checks[id] = CheckJob.Start(Interlocked.Increment(ref _lastNumber), fileName, file, date, _store, isConfirmed ? _confirmer : null, _app.Lifetime.ApplicationStopping);
        return id;
    }

    private static string ReadPage()
    {
        using var reader = new StreamReader(OpenPageFile("index.html"));
        return reader.ReadToEnd()
            .Replace("{{maxMegabytes}}", MaxMegabytes.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static Stream OpenPageFile(string name) =>
        typeof(LocalSite).Assembly.GetManifestResourceStream($"page/{name}") ?? throw new InvalidOperationException($"The page file {name} is missing.");
}
