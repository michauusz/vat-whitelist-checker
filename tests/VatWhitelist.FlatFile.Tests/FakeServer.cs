using System.Net;

namespace VatWhitelist.FlatFile.Tests;

/// <summary>Answers requests with the given responses, one after another.</summary>
internal sealed class FakeServer(params Func<CancellationToken, Task<HttpResponseMessage>>[] responses) : HttpMessageHandler
{
    public List<Uri> Requests { get; } = [];

    public static Func<CancellationToken, Task<HttpResponseMessage>> Sends(byte[] content) =>
        Sends(new MemoryStream(content));

    public static Func<CancellationToken, Task<HttpResponseMessage>> Sends(Stream content) =>
        _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(content) });

    public static Func<CancellationToken, Task<HttpResponseMessage>> Answers(HttpStatusCode status) =>
        _ => Task.FromResult(new HttpResponseMessage(status));

    public static async Task<HttpResponseMessage> NeverAnswers(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("Not reachable.");
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        return responses[Requests.Count - 1](cancellationToken);
    }
}

/// <summary>Sends some bytes, then breaks the connection or goes silent.</summary>
internal sealed class InterruptedStream(byte[] beginning, bool goesSilent) : MemoryStream(beginning)
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await base.ReadAsync(buffer, cancellationToken);
        if (read > 0)
        {
            return read;
        }

        if (goesSilent)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        throw new IOException("Connection reset.");
    }
}
