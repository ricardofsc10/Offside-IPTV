using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Offside.Core.Library;

namespace Offside.Core.Epg;

public sealed record XmltvChannel(string Id, IReadOnlyList<string> Names);

public sealed record XmltvProgram(
    string ChannelId,
    long StartMs,
    long StopMs,
    string Title,
    string? Description,
    bool Sport);

/// <summary>
/// Lê um ficheiro XMLTV sem o carregar todo em memória. Os programas que <c>keep</c> recusa nem
/// chegam a ser lidos por dentro, porque um guia de vários dias tem dezenas de milhares.
/// </summary>
public static partial class XmltvParser
{
    private const int MaxDescription = 600;
    private static readonly string[] SportWords = ["desporto", "sport", "futebol", "football", "soccer"];

    [GeneratedRegex("([+-])([0-9]{2}):?([0-9]{2})")]
    private static partial Regex Zone();

    public static XmlReaderSettings ReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Ignore,
        IgnoreWhitespace = true,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        Async = false,
        XmlResolver = null,
        CloseInput = false,
    };

    public static void Parse(
        Stream input,
        Func<long, long, bool> keep,
        Action<XmltvChannel> onChannel,
        Action<XmltvProgram> onProgram)
    {
        try
        {
            using var reader = XmlReader.Create(input, ReaderSettings());
            Parse(reader, keep, onChannel, onProgram);
        }
        catch (XmlException)
        {
            throw new EpgException("malformed");
        }
    }

    /// <param name="keep">Recebe o início e o fim em milissegundos e diz se o programa interessa.</param>
    public static void Parse(
        XmlReader reader,
        Func<long, long, bool> keep,
        Action<XmltvChannel> onChannel,
        Action<XmltvProgram> onProgram)
    {
        try
        {
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                switch (reader.Name)
                {
                    case "channel":
                        if (ReadChannel(reader) is { } channel) onChannel(channel);
                        break;
                    case "programme":
                        if (ReadProgram(reader, keep) is { } program) onProgram(program);
                        break;
                }
            }
        }
        catch (XmlException)
        {
            throw new EpgException("malformed");
        }
    }

    private static XmltvChannel? ReadChannel(XmlReader reader)
    {
        var id = reader.GetAttribute("id")?.Trim();
        var names = new List<string>();
        if (!reader.IsEmptyElement)
        {
            var depth = reader.Depth;
            while (NextChild(reader, depth))
            {
                if (reader.Name == "display-name")
                {
                    var text = ReadText(reader).Trim();
                    if (text.Length > 0) names.Add(text);
                }
                else
                {
                    Skip(reader);
                }
            }
        }
        return string.IsNullOrEmpty(id) ? null : new XmltvChannel(id, names);
    }

    private static XmltvProgram? ReadProgram(XmlReader reader, Func<long, long, bool> keep)
    {
        var channel = reader.GetAttribute("channel")?.Trim();
        var start = ParseTime(reader.GetAttribute("start"));
        var stop = ParseTime(reader.GetAttribute("stop"));
        if (string.IsNullOrEmpty(channel) || start is not { } startMs || stop is not { } stopMs || stopMs <= startMs
            || !keep(startMs, stopMs))
        {
            Skip(reader);
            return null;
        }
        string? title = null;
        var titleIsPortuguese = false;
        string? description = null;
        var sport = false;
        if (!reader.IsEmptyElement)
        {
            var depth = reader.Depth;
            while (NextChild(reader, depth))
            {
                switch (reader.Name)
                {
                    case "title":
                    {
                        var portuguese = reader.GetAttribute("lang")?.StartsWith("pt", StringComparison.Ordinal) == true;
                        var text = ReadText(reader).Trim();
                        if (text.Length > 0 && (title == null || (portuguese && !titleIsPortuguese)))
                        {
                            title = text;
                            titleIsPortuguese = portuguese;
                        }
                        break;
                    }
                    case "desc":
                    {
                        var text = ReadText(reader).Trim();
                        if (description == null && text.Length > 0)
                        {
                            description = text.Length > MaxDescription ? text[..MaxDescription] : text;
                        }
                        break;
                    }
                    case "category":
                    {
                        var text = ReadText(reader).ToLowerInvariant();
                        if (SportWords.Any(word => text.Contains(word, StringComparison.Ordinal))) sport = true;
                        break;
                    }
                    default:
                        Skip(reader);
                        break;
                }
            }
        }
        return title == null ? null : new XmltvProgram(channel, startMs, stopMs, title, description, sport);
    }

    /// <summary>Avança para o filho direto seguinte do elemento em <paramref name="depth"/>. Falso no fim dele.</summary>
    private static bool NextChild(XmlReader reader, int depth)
    {
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) return false;
            if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1) return true;
        }
        return false;
    }

    /// <summary>O texto de um elemento simples. Fica no fim do elemento, para a leitura seguir dali.</summary>
    private static string ReadText(XmlReader reader)
    {
        if (reader.IsEmptyElement) return "";
        var depth = reader.Depth;
        var text = new StringBuilder();
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.EndElement when reader.Depth == depth:
                    return text.ToString();
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace:
                    text.Append(reader.Value);
                    break;
                case XmlNodeType.Element:
                    // Um elemento dentro do texto não conta.
                    Skip(reader);
                    break;
            }
        }
        return text.ToString();
    }

    /// <summary>Salta o elemento atual com tudo o que tem dentro e fica no fim dele.</summary>
    private static void Skip(XmlReader reader)
    {
        if (reader.NodeType != XmlNodeType.Element || reader.IsEmptyElement) return;
        var depth = reader.Depth;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) return;
        }
    }

    /// <summary><c>20261107000600 +0000</c>. Sem fuso, conta como UTC.</summary>
    public static long? ParseTime(string? value)
    {
        var text = value?.Trim();
        if (text == null || text.Length < 12) return null;
        for (var i = 0; i < 12; i++)
        {
            if (!char.IsAsciiDigit(text[i])) return null;
        }
        var seconds = 0;
        if (text.Length >= 14 && char.IsAsciiDigit(text[12]))
        {
            if (!int.TryParse(text.AsSpan(12, 2), NumberStyles.None, CultureInfo.InvariantCulture, out seconds)) return null;
        }
        try
        {
            var local = new DateTime(
                Number(text, 0, 4),
                Number(text, 4, 2),
                Number(text, 6, 2),
                Number(text, 8, 2),
                Number(text, 10, 2),
                seconds,
                DateTimeKind.Utc);
            var offsetMinutes = 0;
            var zone = Zone().Match(text, 12);
            if (zone.Success)
            {
                var hours = int.Parse(zone.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
                var minutes = int.Parse(zone.Groups[3].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
                // Os mesmos limites do ZoneOffset do Java.
                if (minutes > 59 || hours * 60 + minutes > 18 * 60) return null;
                offsetMinutes = (zone.Groups[1].Value == "-" ? -1 : 1) * (hours * 60 + minutes);
            }
            return (local - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerMillisecond - offsetMinutes * 60_000L;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static int Number(string text, int start, int length) =>
        int.Parse(text.AsSpan(start, length), NumberStyles.None, CultureInfo.InvariantCulture);
}

/// <summary>O que a ligação precisa de cada canal do fornecedor.</summary>
public sealed record ChannelEpgKey(long StreamId, string? EpgChannelId, string Name);

public sealed record EpgLinkReport(int ById, int ByName, int Unlinked);

/// <summary>
/// Liga cada canal do fornecedor a um canal do guia: primeiro pelo <c>epg_channel_id</c>, igual ou
/// só com maiúsculas diferentes, e depois pelo nome, contra todos os nomes que o guia dá ao canal.
/// </summary>
public static partial class EpgMatcher
{
    [GeneratedRegex(@"\p{M}+")]
    private static partial Regex Marks();

    // Só os espaços ASCII, como o \s do Java.
    [GeneratedRegex("[ \t\n\u000B\f\r]+")]
    private static partial Regex Spaces();

    /// <summary>Também converte letras como ᴴᴰ em HD, que aparecem nos nomes dos canais.</summary>
    public static string NormalizeName(string name) =>
        Spaces().Replace(Marks().Replace(TextNormalizer.SafeNormalize(name, NormalizationForm.FormKD), ""), " ")
            .ToLowerInvariant()
            .Trim();

    public static (IReadOnlyDictionary<long, string> Links, EpgLinkReport Report) Link(
        IReadOnlyList<ChannelEpgKey> channels,
        IReadOnlyList<XmltvChannel> guide)
    {
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var lowerIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var channel in guide)
        {
            ids[channel.Id] = channel.Id;
            lowerIds.TryAdd(channel.Id.ToLowerInvariant(), channel.Id);
            foreach (var name in channel.Names) names.TryAdd(NormalizeName(name), channel.Id);
        }
        var links = new Dictionary<long, string>();
        var byId = 0;
        var byName = 0;
        foreach (var channel in channels)
        {
            var epgId = channel.EpgChannelId?.Trim();
            string? idMatch = null;
            if (!string.IsNullOrEmpty(epgId))
            {
                idMatch = ids.TryGetValue(epgId, out var exact) ? exact
                    : lowerIds.TryGetValue(epgId.ToLowerInvariant(), out var lower) ? lower
                    : null;
            }
            var match = idMatch ?? (names.TryGetValue(NormalizeName(channel.Name), out var named) ? named : null);
            if (match != null)
            {
                links[channel.StreamId] = match;
                if (idMatch != null) byId++;
                else byName++;
            }
        }
        return (links, new EpgLinkReport(byId, byName, channels.Count - byId - byName));
    }
}

public sealed record EpgProgram(string ChannelId, long StartMs, long StopMs, string Title, bool Sport)
{
    public float Progress(long nowMs) => Math.Clamp((float)(nowMs - StartMs) / (StopMs - StartMs), 0f, 1f);
}

/// <summary>O guia em memória, para as listas de canais não fazerem uma consulta por linha.</summary>
public sealed class EpgGuide
{
    private readonly IReadOnlyDictionary<long, string> links;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<EpgProgram>> programs;

    public EpgGuide(IReadOnlyDictionary<long, string> links, IReadOnlyDictionary<string, IReadOnlyList<EpgProgram>> programs)
    {
        this.links = links;
        this.programs = programs;
    }

    public static EpgGuide Empty { get; } =
        new(new Dictionary<long, string>(), new Dictionary<string, IReadOnlyList<EpgProgram>>());

    public bool IsEmpty => links.Count == 0;

    public string? ChannelId(long streamId) => links.TryGetValue(streamId, out var id) ? id : null;

    public EpgProgram? Now(long streamId, long nowMs) =>
        ProgramsFor(streamId).FirstOrDefault(it => it.StartMs <= nowMs && nowMs < it.StopMs);

    /// <summary>O programa atual, se houver, e os seguintes.</summary>
    public IReadOnlyList<EpgProgram> Upcoming(long streamId, long nowMs, int count) =>
        ProgramsFor(streamId).Where(it => it.StopMs > nowMs).Take(count).ToList();

    /// <summary>Canais do guia com desporto a dar agora.</summary>
    public IReadOnlyDictionary<string, EpgProgram> SportNow(long nowMs)
    {
        var result = new Dictionary<string, EpgProgram>(StringComparer.Ordinal);
        foreach (var (id, list) in programs)
        {
            var program = list.FirstOrDefault(it => it.StartMs <= nowMs && nowMs < it.StopMs && it.Sport);
            if (program != null) result[id] = program;
        }
        return result;
    }

    private IReadOnlyList<EpgProgram> ProgramsFor(long streamId) =>
        links.TryGetValue(streamId, out var id) && programs.TryGetValue(id, out var list) ? list : [];
}
