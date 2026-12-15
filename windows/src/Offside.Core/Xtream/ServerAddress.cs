namespace Offside.Core.Xtream;

public static class ServerAddress
{
    private static readonly string[] ApiFiles = ["player_api.php", "get.php", "xmltv.php"];

    /// <summary>
    /// Normaliza o que o utilizador escreve: sem esquema assume HTTP, e retira barras finais,
    /// parâmetros, <c>player_api.php</c> e <c>get.php</c> (o link M3U). Devolve <c>null</c> se não for um endereço válido.
    /// </summary>
    public static string? Normalize(string input)
    {
        var url = Parse(input);
        if (url is null) return null;

        // Os segmentos ficam como vieram, já codificados; só se comparam descodificados.
        var segments = url.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => !ApiFiles.Contains(Uri.UnescapeDataString(segment), StringComparer.Ordinal));
        var userInfo = url.UserInfo.Length > 0 ? url.UserInfo + "@" : "";
        return $"{url.Scheme}://{userInfo}{url.Authority}/{string.Join('/', segments)}".TrimEnd('/');
    }

    /// <summary>
    /// O utilizador e a password de um link M3U do fornecedor (<c>get.php</c> com os parâmetros
    /// <c>username</c> e <c>password</c>). Devolve <c>null</c> se o endereço não os tiver.
    /// </summary>
    public static (string Username, string Password)? CredentialsIn(string input)
    {
        var url = Parse(input);
        if (url is null) return null;
        var username = QueryParameter(url, "username")?.Trim() ?? "";
        var password = QueryParameter(url, "password") ?? "";
        if (username.Length == 0 || password.Length == 0) return null;
        return (username, password);
    }

    private static Uri? Parse(string input)
    {
        var trimmed = input.Trim();
        if (trimmed.Length == 0) return null;
        var withScheme = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "http://" + trimmed;
        if (!Uri.TryCreate(withScheme, UriKind.Absolute, out var url)) return null;
        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) return null;
        if (url.Host.Length == 0 || url.Host.Any(char.IsWhiteSpace)) return null;
        return url;
    }

    /// <summary>O primeiro valor do parâmetro, descodificado. O <c>+</c> conta como espaço.</summary>
    private static string? QueryParameter(Uri url, string name)
    {
        var query = url.Query;
        if (query.StartsWith('?')) query = query[1..];
        foreach (var pair in query.Split('&'))
        {
            var equals = pair.IndexOf('=');
            var key = Decode(equals < 0 ? pair : pair[..equals]);
            if (key != name) continue;
            return equals < 0 ? null : Decode(pair[(equals + 1)..]);
        }
        return null;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));
}
