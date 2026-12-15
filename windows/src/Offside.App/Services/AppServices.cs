using System.Net;
using System.Net.Http.Headers;
using Offside.App.Player;
using Offside.Core.Accounts;
using Offside.Core.Settings;
using Offside.Core.Xtream;

namespace Offside.App.Services;

/// <summary>O que dura enquanto a app está aberta, partilhado por todos os ecrãs.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices()
    {
        Paths = new AppPaths();
        Api = NewClient(TimeSpan.FromSeconds(30));
        // Um direto não acaba: o limite de espera é por leitura, no LivePlayback.
        Live = NewClient(Timeout.InfiniteTimeSpan);
        Images = NewClient(TimeSpan.FromSeconds(20));
        Client = new XtreamClient(Api);
        Settings = new SettingsStore(Paths.Settings);
        Accounts = new AccountStore(Paths.Accounts, new DpapiProtector());
    }

    public AppPaths Paths { get; }
    public HttpClient Api { get; }
    public HttpClient Live { get; }
    public HttpClient Images { get; }
    public XtreamClient Client { get; }
    public SettingsStore Settings { get; }
    public AccountStore Accounts { get; }

    /// <summary>Criado pela janela principal, quando a janela do vídeo já existe.</summary>
    public MpvHost? Mpv { get; set; }

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            // Os painéis Xtream redirecionam o stream para outro servidor, às vezes de https para http.
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            UseCookies = false,
        };
        var client = new HttpClient(handler) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("okhttp", "5.5.1"));
        return client;
    }

    public void Dispose()
    {
        Mpv?.Dispose();
        Api.Dispose();
        Live.Dispose();
        Images.Dispose();
    }
}
