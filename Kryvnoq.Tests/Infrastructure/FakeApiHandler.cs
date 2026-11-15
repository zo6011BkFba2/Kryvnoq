using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Channels;

namespace Kryvnoq.Tests.Infrastructure;

internal sealed class FakeApiHandler(
    Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    private readonly Channel<ObservedRequest> _requests = Channel.CreateUnbounded<ObservedRequest>();
    private int _requestCount;

    public async Task<ObservedRequest> ReadRequestAsync(CancellationToken cancellationToken = default) =>
        await _requests.Reader.ReadAsync(cancellationToken);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        await _requests.Writer.WriteAsync(
            new ObservedRequest(
                request.RequestUri!.PathAndQuery,
                cancellationToken,
                request.Method,
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)),
            cancellationToken);
        var requestNumber = Interlocked.Increment(ref _requestCount);
        return await respond(requestNumber, request, cancellationToken);
    }

    public static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };
}

internal sealed record ObservedRequest(string Url, CancellationToken CancellationToken, HttpMethod Method, string Body);
