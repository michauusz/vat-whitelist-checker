using System.Diagnostics;
using System.Net;
using System.Text;
using VatWhitelist.FlatFile.Tests;

namespace VatWhitelist.App.Tests;

/// <summary>Gives the list from the official test data and answers questions about accounts.</summary>
/// <param name="answer">The answer to a question: its number, counted from 1, and its address.</param>
internal sealed class FakeMinistry(Func<int, Uri, HttpResponseMessage> answer) : HttpMessageHandler
{
    private readonly byte[] _list = TestArchive.Create();

    /// <summary>How long the server thinks about a question with this number.</summary>
    public Func<int, TimeSpan> Delay { get; init; } = _ => TimeSpan.Zero;

    /// <summary>The times of the questions.</summary>
    public List<long> Times { get; } = [];

    /// <summary>The addresses of the questions, without downloads of the list.</summary>
    public List<Uri> Questions { get; } = [];

    public static HttpResponseMessage Yes(int number) => Json(HttpStatusCode.OK, Answer("TAK", number));

    public static HttpResponseMessage No(int number) => Json(HttpStatusCode.OK, Answer("NIE", number));

    public static HttpResponseMessage Error(HttpStatusCode status, string code, string message) =>
        Json(status, $$"""{"message":"{{message}}","code":"{{code}}"}""");

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.RequestUri!.AbsolutePath.EndsWith(".7z", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(_list) };
        }

        // The program asks one question at a time.
        Times.Add(Stopwatch.GetTimestamp());
        Questions.Add(request.RequestUri);
        var number = Questions.Count;
        await Task.Delay(Delay(number), cancellationToken);
        return answer(number, request.RequestUri);
    }

    /// <summary>Copied from a real answer.</summary>
    private static string Answer(string assigned, int number) =>
        $$$"""{"result":{"accountAssigned":"{{{assigned}}}","requestDateTime":"28-12-2026 17:05:55","requestId":"c1KKk-{{{number}}}"}}""";
}
