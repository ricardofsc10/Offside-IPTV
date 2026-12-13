using Offside.Core.Xtream;

namespace Offside.Core.Accounts;

/// <summary>Servidor, utilizador e password em campos separados, ou só o link M3U do fornecedor.</summary>
public enum LoginMode { Xtream, M3u }

/// <summary>O que está escrito no formulário da conta.</summary>
public sealed record LoginInput(
    LoginMode Mode,
    string Name,
    string Server,
    string Username,
    string Password,
    bool HideNewCategories)
{
    // O formulário tem a password e o link pode ter as credenciais.
    public override string ToString() => $"LoginInput({Mode})";
}

public static class LoginRules
{
    /// <summary>
    /// As credenciais do formulário, ou <c>null</c> se faltar alguma. Um link M3U do fornecedor já traz o
    /// utilizador e a password; no modo de servidor, os campos vazios também se tiram do link.
    /// </summary>
    public static XtreamCredentials? CredentialsFrom(LoginInput input)
    {
        var normalized = ServerAddress.Normalize(input.Server);
        if (normalized is null) return null;
        var fromLink = ServerAddress.CredentialsIn(input.Server);

        string user;
        string pass;
        if (input.Mode == LoginMode.M3u)
        {
            if (fromLink is not { } link) return null;
            (user, pass) = link;
        }
        else
        {
            var typedUser = input.Username.Trim();
            user = typedUser.Length > 0 ? typedUser : fromLink?.Username ?? "";
            pass = input.Password.Length > 0 ? input.Password : fromLink?.Password ?? "";
        }
        if (user.Length == 0 || pass.Length == 0) return null;
        return new XtreamCredentials(normalized, user, pass);
    }
}
