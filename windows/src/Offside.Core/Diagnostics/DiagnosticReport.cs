using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Offside.Core.Player;

namespace Offside.Core.Diagnostics;

/// <summary>O aparelho e as escolhas do leitor, para o relatório. Nada da conta.</summary>
public sealed record ReportContext(string AppVersion, string Device, string Os, string Settings);

/// <summary>
/// Monta o relatório que vai num QR para uma issue no GitHub. O formato é compacto mas legível, com
/// uma linha por tema, para se perceber logo o problema sem ferramentas. Tudo cabe em
/// <see cref="MaxUrl"/> caracteres de link, para o QR se ler bem. Quando não cabe tudo, ficam
/// primeiro os erros que fecharam a app, depois as sessões com problemas, das mais recentes para as
/// mais antigas, e por fim as últimas linhas do registo.
/// </summary>
public static class DiagnosticReport
{
    public const string IssueUrlBase = "https://github.com/ricardofsc10/Offside-IPTV/issues/new";

    /// <summary>Para quem não tem conta GitHub: o mesmo relatório, num email já escrito.</summary>
    public const string Email = "offsideiptv@gmail.com";

    /// <summary>Com este limite o QR fica com cerca de 110 módulos de lado e lê-se de longe.</summary>
    public const int MaxUrl = 1_250;

    private const int MaxSessions = 4;
    private const int MaxEventsLine = 220;
    private const int MaxCrash = 220;

    public const string DefaultQuestion =
        "**O que aconteceu?** (escreve aqui, por exemplo o canal ou o filme e a hora)";

    public static string IssueUrl(string title, string body) =>
        $"{IssueUrlBase}?title={JavaUrlEncoder.Encode(title)}&body={JavaUrlEncoder.Encode(body)}";

    /// <summary>Num mailto, os espaços têm de ir como %20: o "+" chegava ao email como "+".</summary>
    public static string MailUrl(string title, string body) =>
        $"mailto:{Email}?subject={EncodeForMail(title)}&body={EncodeForMail(body)}";

    public static string Title(IReadOnlyList<SessionSummary> sessions, IReadOnlyList<string> crashes)
    {
        var problems = sessions.Count(s => s.Outcome == "problem");
        var parts = new List<string>();
        if (crashes.Count > 0) parts.Add($"{crashes.Count} {(crashes.Count == 1 ? "erro" : "erros")}");
        if (problems > 0) parts.Add($"{problems} {(problems == 1 ? "sessão com problemas" : "sessões com problemas")}");
        if (parts.Count == 0) parts.Add("sem problemas registados");
        return "Diagnóstico: " + string.Join(", ", parts);
    }

    /// <summary>
    /// O corpo da issue. <paramref name="sessions"/> e <paramref name="crashes"/> vêm do mais recente
    /// para o mais antigo, e <paramref name="log"/> do mais antigo para o mais recente, como no ficheiro.
    /// </summary>
    public static string Body(
        ReportContext context,
        IReadOnlyList<SessionSummary> sessions,
        IReadOnlyList<string> log,
        IReadOnlyList<string> crashes,
        IEnumerable<string>? secrets = null,
        string question = DefaultQuestion)
    {
        var secretList = secrets?.ToList() ?? [];
        var title = Title(sessions, crashes);
        // O que o utilizador escreve vem primeiro, e o bloco técnico a seguir.
        // Cada caráter conta para o tamanho do QR, por isso não há texto fixo além da pergunta.
        var intro = $"{question}\n\n\n```\n";
        const string outro = "```\n";
        var lines = new List<string>();

        bool Fits(IEnumerable<string> extra)
        {
            var text = intro + string.Join("\n", lines.Concat(extra)) + "\n" + outro;
            var clean = Redact.Text(text, secretList);
            // O mesmo texto vai nos dois QR, por isso tem de caber no maior.
            return Math.Max(IssueUrl(title, clean).Length, MailUrl(title, clean).Length) <= MaxUrl;
        }

        bool Add(IReadOnlyList<string> block)
        {
            if (!Fits(block)) return false;
            lines.AddRange(block);
            return true;
        }

        Add([
            $"app {context.AppVersion}",
            $"dev {context.Device} · {context.Os}",
            $"cfg {context.Settings}",
        ]);

        if (crashes.Count > 0)
        {
            var crash = crashes[0];
            var crashLines = SplitLines((crash.Length > MaxCrash ? crash[..MaxCrash] : crash).TrimEnd());
            var header = $"--- crash ({crashes.Count})";
            if (!Add([header, .. crashLines]))
            {
                // Sem espaço para a pilha toda, fica a primeira linha, que diz qual foi o erro.
                Add([header, .. crashLines.Take(3)]);
            }
        }

        var kept = sessions.OrderByDescending(s => s.Outcome == "problem").Take(MaxSessions).ToList();
        if (kept.Count > 0)
        {
            var problems = sessions.Count(s => s.Outcome == "problem");
            Add([$"--- sessions {problems} problem / {sessions.Count} kept"]);
            for (var index = 0; index < kept.Count; index++)
            {
                var session = kept[index];
                if (!Add(SessionLines(index + 1, session))) continue;
                // Os acontecimentos só da primeira com problemas, que é a que costuma interessar.
                if (index == 0 && session.Outcome == "problem") Add([" ev " + Events(session.Events)]);
            }
        }

        if (log.Count > 0)
        {
            Add(["--- log"]);
            // Das mais recentes para trás, mas mostradas pela ordem em que aconteceram.
            var fitted = new List<string>();
            for (var i = log.Count - 1; i >= 0; i--)
            {
                var line = log[i];
                if (!Fits(fitted.AsEnumerable().Reverse().Prepend(line))) break;
                fitted.Add(line);
            }
            lines.AddRange(fitted.AsEnumerable().Reverse());
        }

        return Redact.Text(intro + string.Join("\n", lines) + "\n" + outro, secretList);
    }

    private static List<string> SessionLines(int n, SessionSummary s)
    {
        var video = string.Join(" ", new[]
        {
            s.Format,
            s.Width != null && s.Height != null ? Inv($"{s.Width}x{s.Height}") : null,
            s.Fps is { } fps && float.IsFinite(fps) ? HalfUp((decimal)fps, 0) + "fps" : null,
            s.Codec,
        }.Where(v => v != null));
        return
        [
            Inv($"#{n} {s.StartedAt} ch={s.Channel} {s.Outcome} lat={s.LatencyMode} {video}"),
            Inv($" open={s.OpenS}s watch={s.WatchedS}s ff={Dash(s.FirstFrameMs)}ms rebuf={s.Rebuffers}") +
                Inv($" stall={s.StalledMs}/{s.LongestStallMs}ms rc={s.Reconnects} retry={s.Retries} fail={s.Failure ?? "-"}"),
            Inv($" drop={s.DroppedFrames} slow={s.Slowdowns}/{s.SlowedMs}ms buf={Dash(s.BufferMinMs)}/{Dash(s.BufferAvgMs)}ms") +
                Inv($" kbps={Dash(s.KbpsAvg)} gaps={s.DeliveryGaps} maxread={s.LongestReadMs}ms"),
        ];
    }

    /// <summary>"segundos tipo:detalhe", separados por "|", até caber numa linha razoável.</summary>
    private static string Events(IReadOnlyList<SessionEvent> events)
    {
        var output = new StringBuilder();
        foreach (var e in events)
        {
            var item = HalfUp(e.T / 1000m, 1) + " " + e.Type +
                (e.Detail != null ? ":" + e.Detail : "");
            if (output.Length + item.Length + 1 > MaxEventsLine)
            {
                output.Append("|…");
                break;
            }
            if (output.Length > 0) output.Append('|');
            output.Append(item);
        }
        return output.ToString();
    }

    private static string Dash<T>(T? value) where T : struct, IFormattable =>
        value?.ToString(null, CultureInfo.InvariantCulture) ?? "-";

    /// <summary>Arredonda como o <c>String.format</c> do Java, com as metades para cima.</summary>
    private static string HalfUp(decimal value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero).ToString("F" + decimals, CultureInfo.InvariantCulture);

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string[] SplitLines(string text) => Regex.Split(text, "\r\n|\r|\n");

    private static string EncodeForMail(string text) => JavaUrlEncoder.Encode(text).Replace("+", "%20");
}

/// <summary>
/// Igual ao <c>java.net.URLEncoder</c> com UTF-8: letras, algarismos e <c>. - * _</c> ficam, o
/// espaço passa a "+" e o resto a %XX em maiúsculas. Os links ficam iguais aos da app Android.
/// </summary>
internal static class JavaUrlEncoder
{
    private const string Hex = "0123456789ABCDEF";

    public static string Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var sb = new StringBuilder(bytes.Length * 3 / 2);
        foreach (var b in bytes)
        {
            var c = (char)b;
            if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '-' or '*' or '_')
            {
                sb.Append(c);
            }
            else if (c == ' ')
            {
                sb.Append('+');
            }
            else
            {
                sb.Append('%').Append(Hex[b >> 4]).Append(Hex[b & 0xF]);
            }
        }
        return sb.ToString();
    }
}
