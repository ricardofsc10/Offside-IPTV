using System.Text.RegularExpressions;

namespace Offside.Core.Diagnostics;

/// <summary>
/// Retira de um texto o que pode identificar a conta: endereços, IPs e os valores de <c>secrets</c>
/// (servidores, utilizadores e passwords das contas). Corre sobre tudo o que o diagnóstico guarda.
/// </summary>
public static class Redact
{
    // [0-9] e não \d: em .NET o \d também apanha algarismos de outras escritas.
    private static readonly Regex Url = new("""[a-zA-Z][a-zA-Z0-9+.-]*://[^\s"'<>]+""", RegexOptions.CultureInvariant);
    private static readonly Regex Ipv4 = new("""\b[0-9]{1,3}(\.[0-9]{1,3}){3}(:[0-9]+)?\b""", RegexOptions.CultureInvariant);

    /// <summary>Valores mais curtos do que isto apanhavam palavras comuns e estragavam o texto.</summary>
    private const int MinSecret = 3;

    public static string Text(string input, IEnumerable<string>? secrets = null)
    {
        var output = Url.Replace(input, "<url>");
        if (secrets != null)
        {
            // Os mais compridos primeiro, para um utilizador dentro de um servidor não deixar restos.
            var ordered = secrets
                .Select(s => s.Trim())
                .Where(s => s.Length >= MinSecret)
                .Distinct()
                .OrderByDescending(s => s.Length);
            foreach (var secret in ordered)
            {
                output = output.Replace(secret, "<conta>", StringComparison.OrdinalIgnoreCase);
            }
        }
        return Ipv4.Replace(output, "<ip>");
    }
}
