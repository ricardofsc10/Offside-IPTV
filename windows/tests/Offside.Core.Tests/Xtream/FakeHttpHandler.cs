using System.Net;
using System.Text;

namespace Offside.Core.Tests.Xtream;

/// <summary>
/// Servidor falso para os testes. Responde pelo caminho (com ou sem parâmetros) ou, sem rota,
/// pela ordem em que as respostas foram postas na fila. Guarda todos os pedidos.
/// </summary>
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    private delegate Task<HttpResponseMessage> Responder(HttpRequestMessage request, CancellationToken ct);

    private readonly Lock gate = new();
    private readonly Queue<Responder> queue = new();
    private readonly Dictionary<string, Responder> routes = new(StringComparer.Ordinal);
    private readonly List<Uri> requests = [];

    public IReadOnlyList<Uri> Requests
    {
        get
        {
            lock (gate) return requests.ToArray();
        }
    }

    /// <summary>Um cliente com um limite de tempo curto, para os testes não ficarem à espera.</summary>
    public HttpClient Client(TimeSpan? timeout = null) =>
        new(this, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(5) };

    public FakeHttpHandler Enqueue(int status, string body = "") =>
        Add((_, _) => Task.FromResult(Response(status, body)));

    public FakeHttpHandler EnqueueError(Exception error) => Add((_, _) => Task.FromException<HttpResponseMessage>(error));

    public FakeHttpHandler EnqueueNetworkError() => EnqueueError(new HttpRequestException("connection refused"));

    /// <summary>O que o HttpClient lança quando passa o seu limite de tempo.</summary>
    public FakeHttpHandler EnqueueTimeout() =>
        EnqueueError(new TaskCanceledException("timed out", new TimeoutException()));

    /// <summary>Nunca responde: só o limite do HttpClient ou o cancelamento o param.</summary>
    public FakeHttpHandler EnqueueHang() =>
        Add(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Response(200, "");
        });

    /// <summary>Responde sempre ao mesmo caminho, como <c>/player_api.php</c> ou com os parâmetros.</summary>
    public FakeHttpHandler Route(string pathAndQuery, int status, string body = "")
    {
        lock (gate) routes[pathAndQuery] = (_, _) => Task.FromResult(Response(status, body));
        return this;
    }

    /// <summary>O primeiro valor de um parâmetro do pedido, descodificado.</summary>
    public static string? Query(Uri uri, string name)
    {
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            var key = Decode(equals < 0 ? pair : pair[..equals]);
            if (key == name) return equals < 0 ? "" : Decode(pair[(equals + 1)..]);
        }
        return null;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("pedido sem endereço");
        Responder? respond;
        lock (gate)
        {
            requests.Add(uri);
            if (!routes.TryGetValue(uri.PathAndQuery, out respond) && !routes.TryGetValue(uri.AbsolutePath, out respond))
            {
                queue.TryDequeue(out respond);
            }
        }
        return respond is null ? Task.FromResult(Response(404, "")) : respond(request, cancellationToken);
    }

    private FakeHttpHandler Add(Responder responder)
    {
        lock (gate) queue.Enqueue(responder);
        return this;
    }

    private static HttpResponseMessage Response(int status, string body) =>
        new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8) };

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));
}
