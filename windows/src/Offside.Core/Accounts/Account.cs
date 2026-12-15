using System.Text.Json.Serialization;
using Offside.Core.Xtream;

namespace Offside.Core.Accounts;

/// <summary>
/// Uma conta do fornecedor, com a sua própria base de dados: canais, favoritos, progresso, categorias
/// escondidas e guia não se misturam entre contas.
/// </summary>
/// <param name="EpgUrl">Endereço XMLTV do guia. Pode ter credenciais, por isso nunca vai para os registos.</param>
/// <param name="DatabaseName">Nome do ficheiro da base de dados. Vazio usa o nome da conta, como <see cref="AccountRules.DatabaseName"/>.</param>
/// <param name="HideNewCategories">As categorias que aparecem pela primeira vez ficam escondidas, para mostrar só as escolhidas.</param>
public sealed record Account(
    string Id,
    string Name,
    string Server,
    string Username,
    string Password,
    string EpgUrl = "",
    string DatabaseName = "",
    bool HideNewCategories = false)
{
    public string DatabaseName { get; init; } =
        string.IsNullOrEmpty(DatabaseName) ? AccountRules.DatabaseName(Id) : DatabaseName;

    [JsonIgnore]
    public XtreamCredentials Credentials => new(Server, Username, Password);

    // Evita que as credenciais apareçam em registos ou em mensagens de erro.
    public override string ToString() => $"Account({Id})";
}

public sealed record AccountList
{
    [JsonConstructor]
    public AccountList(IReadOnlyList<Account>? accounts = null, string? activeId = null)
    {
        Accounts = accounts ?? [];
        ActiveId = activeId;
    }

    public IReadOnlyList<Account> Accounts { get; init; }

    public string? ActiveId { get; init; }

    [JsonIgnore]
    public Account? Active => Accounts.FirstOrDefault(a => a.Id == ActiveId) ?? Accounts.FirstOrDefault();

    public override string ToString() => $"AccountList({Accounts.Count}, active={ActiveId})";
}

/// <summary>Regras puras da lista de contas, sem Windows, para se poderem testar em qualquer sistema.</summary>
public static class AccountRules
{
    public static string DatabaseName(string id) => $"library-{id}.db";

    /// <summary>Sem nome escrito, a conta fica com o nome do servidor, sem esquema nem porta.</summary>
    public static string DefaultName(string server)
    {
        if (Uri.TryCreate(server, UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            && url.Host.Length > 0)
        {
            return url.HostNameType == UriHostNameType.IPv6 ? url.DnsSafeHost : url.Host;
        }
        var rest = server;
        var scheme = rest.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) rest = rest[(scheme + 3)..];
        var slash = rest.IndexOf('/');
        if (slash >= 0) rest = rest[..slash];
        var colon = rest.IndexOf(':');
        return colon >= 0 ? rest[..colon] : rest;
    }

    public static string DisplayName(string typed, string server)
    {
        var name = typed.Trim();
        return name.Length > 0 ? name : DefaultName(server);
    }

    /// <summary>Acrescenta ou substitui a conta com o mesmo ID, e torna-a a ativa.</summary>
    public static AccountList UpsertAndActivate(AccountList list, Account account)
    {
        var exists = list.Accounts.Any(a => a.Id == account.Id);
        List<Account> accounts = exists
            ? list.Accounts.Select(a => a.Id == account.Id ? account : a).ToList()
            : [.. list.Accounts, account];
        return new AccountList(accounts, account.Id);
    }

    /// <summary>Só substitui, sem mudar a conta ativa.</summary>
    public static AccountList Update(AccountList list, Account account) =>
        list with { Accounts = list.Accounts.Select(a => a.Id == account.Id ? account : a).ToList() };

    public static AccountList Activate(AccountList list, string id) =>
        list.Accounts.Any(a => a.Id == id) ? list with { ActiveId = id } : list;

    /// <summary>Ao remover a conta ativa, passa a ativa a primeira que sobrar.</summary>
    public static AccountList Remove(AccountList list, string id)
    {
        var accounts = list.Accounts.Where(a => a.Id != id).ToList();
        var activeId = list.ActiveId == id || accounts.All(a => a.Id != list.ActiveId)
            ? accounts.FirstOrDefault()?.Id
            : list.ActiveId;
        return new AccountList(accounts, activeId);
    }
}

/// <summary>Sem reflexão, para a app poder ser publicada com trimming.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AccountList))]
internal partial class AccountJsonContext : JsonSerializerContext
{
}
