using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Offside.Core.Xtream;

namespace Offside.Core.Player;

/// <summary>Uma amostra do estado do leitor. Só números.</summary>
/// <param name="T">Segundos desde que o canal abriu.</param>
/// <param name="Kbps">Débito da última janela de leitura, em kbit/s.</param>
/// <param name="MaxReadMs">Espera mais longa de uma só leitura nessa janela.</param>
public sealed record SessionSample(int T, long BufferMs, int? Kbps, long? MaxReadMs, bool Slow);

/// <summary>
/// Um acontecimento da sessão, com o tempo exato desde que o canal abriu. Os códigos são do leitor
/// e do HTTP, nunca URLs.
/// </summary>
/// <param name="T">Milissegundos desde que o canal abriu.</param>
public sealed record SessionEvent(
    long T,
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null);

/// <summary>
/// Resumo de um canal aberto. Só tem números, códigos e um identificador curto do canal, que não é
/// o nome nem o ID do fornecedor, para o ficheiro poder ser partilhado sem expor a conta. Os nomes
/// no JSON são os da app Android, para <c>tools/sessions.py</c> ler os dois.
/// </summary>
public sealed record SessionSummary
{
    // "set" e não "init": o gerador de JSON dá valor a todas as propriedades "init", e um ficheiro
    // da app Android sem "version" ficava com 0 em vez do valor por omissão.
    public int Version { get; set; } = 2;
    public required string StartedAt { get; init; }
    public required string Channel { get; init; }
    public required string LatencyMode { get; init; }

    /// <summary>"watched" para um canal visto mais de um minuto sem problemas, "problem" para os outros.</summary>
    public required string Outcome { get; init; }

    /// <summary>Tempo desde que o canal abriu até fechar.</summary>
    public long OpenS { get; init; }

    /// <summary>Tempo com imagem, desde a primeira imagem. Zero se nunca chegou.</summary>
    public long WatchedS { get; init; }

    public string? Format { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public float? Fps { get; init; }
    public string? Codec { get; init; }
    public long? FirstFrameMs { get; init; }
    public int Rebuffers { get; init; }
    public long StalledMs { get; init; }
    public long LongestStallMs { get; init; }
    public int Reconnects { get; init; }

    /// <summary>Tentativas de abrir de novo depois de um erro ou de não chegar imagem.</summary>
    public int Retries { get; init; }

    /// <summary>O código do erro final, quando o canal ficou sem imagem.</summary>
    public string? Failure { get; init; }

    public int DroppedFrames { get; init; }
    public int Slowdowns { get; init; }
    public long SlowedMs { get; init; }
    public long? BufferMinMs { get; init; }
    public long? BufferAvgMs { get; init; }
    public int? KbpsAvg { get; init; }

    /// <summary>Leituras que ficaram pelo menos <see cref="SessionRecorder.GapMs"/> à espera do servidor.</summary>
    public int DeliveryGaps { get; init; }

    public long LongestReadMs { get; init; }
    public IReadOnlyList<SessionEvent> Events { get; init; } = [];
    public IReadOnlyList<SessionSample> Samples { get; init; } = [];
}

public static class SessionPolicy
{
    /// <summary>Um canal visto menos do que isto, sem problemas, é zapping e não fica guardado.</summary>
    public const long MinWatchedMs = 60_000L;

    /// <summary>
    /// Guarda os canais vistos pelo menos um minuto e todos os que tiveram algum problema, mesmo
    /// nos primeiros segundos: são esses que explicam as paragens no arranque.
    /// </summary>
    public static bool ShouldKeep(long? watchedMs, bool hadProblem) =>
        hadProblem || (watchedMs is { } watched && watched >= MinWatchedMs);

    /// <summary>Identificador curto e estável do canal, sem ser o ID do fornecedor.</summary>
    public static string ChannelKey(long streamId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"offside-{streamId}")));
        return Convert.ToHexStringLower(hash, 0, 4);
    }
}

/// <summary>
/// Junta as medições de um canal desde que abre até fechar ou trocar. Os tempos vêm de <c>clock</c>,
/// em milissegundos monotónicos. Só deve ser usado numa thread de cada vez.
/// </summary>
public sealed class SessionRecorder
{
    public const long SampleIntervalMs = 10_000L;
    public const long SampleEarlyMs = 5_000L;
    public const long EarlyWindowMs = 60_000L;
    public const long GapMs = 1_000L;

    // Um jogo de três horas cabe nisto. Mais do que isso fica de fora, para o ficheiro não crescer sem fim.
    public const int MaxSamples = 1_200;
    public const int MaxEvents = 500;

    private readonly string channel;
    private readonly string latencyMode;
    private readonly long startedAtWallMs;
    private readonly Func<long> clock;
    private readonly long openedAt;
    private long? firstFrameAt;
    private long? stallStartedAt;
    private long stalledMs;
    private long longestStallMs;
    private long slowedMs;
    private long? lastSampleAt;
    private long? bufferMin;
    private long bufferSum;
    private int bufferCount;
    private long flowBytes;
    private long flowMs;
    private int? lastKbps;
    private long? lastMaxReadMs;
    private int deliveryGaps;
    private long longestReadMs;
    private int retries;
    private string? failure;
    private int stalls;
    private int reconnects;
    private readonly List<SessionEvent> events = [];
    private readonly List<SessionSample> samples = [];
    private long nextSampleAt;

    public SessionRecorder(string channel, string latencyMode, long startedAtWallMs, Func<long> clock)
    {
        this.channel = channel;
        this.latencyMode = latencyMode;
        this.startedAtWallMs = startedAtWallMs;
        this.clock = clock;
        openedAt = clock();
        nextSampleAt = openedAt + SampleEarlyMs;
    }

    private void Event(string type, string? detail = null)
    {
        if (events.Count < MaxEvents) events.Add(new SessionEvent(clock() - openedAt, type, detail));
    }

    /// <summary>Uma tentativa de abrir o canal, no formato indicado.</summary>
    public void OnOpen(string format) => Event("open", format);

    public void OnFirstFrame()
    {
        var now = clock();
        if (firstFrameAt == null)
        {
            firstFrameAt = now;
            Event("first_frame");
        }
        EndStall(now);
    }

    public void OnStallStarted(long bufferedMs)
    {
        if (firstFrameAt != null && stallStartedAt == null)
        {
            stallStartedAt = clock();
            stalls++;
            Event("stall", Inv($"bufferMs={bufferedMs}"));
        }
    }

    public void OnStallEnded() => EndStall(clock());

    /// <summary>Nova ligação depois de uma paragem longa ou do fim do stream.</summary>
    public void OnReconnect()
    {
        reconnects++;
        Event("reconnect");
    }

    /// <summary>Nova tentativa depois de um erro ou de não chegar imagem. <paramref name="code"/> nunca tem URLs.</summary>
    public void OnRetry(string code)
    {
        retries++;
        Event("retry", code);
    }

    /// <summary>O canal ficou sem imagem depois de esgotar as tentativas.</summary>
    public void OnFailed(string code)
    {
        failure = code;
        Event("failed", code);
    }

    public void OnSlow(bool slow, long bufferedMs) => Event(slow ? "slow_on" : "slow_off", Inv($"bufferMs={bufferedMs}"));

    public void OnFlow(FlowReport report)
    {
        if (report.ElapsedMs <= 0) return;
        flowBytes += report.Bytes;
        flowMs += report.ElapsedMs;
        lastKbps = (int)(report.Bytes * 8 / report.ElapsedMs);
        lastMaxReadMs = report.MaxReadMs;
        if (report.MaxReadMs >= GapMs)
        {
            deliveryGaps++;
            Event("gap", Inv($"maxReadMs={report.MaxReadMs}"));
        }
        if (report.MaxReadMs > longestReadMs) longestReadMs = report.MaxReadMs;
    }

    /// <summary>Chamado pelo monitor do leitor, a cada meio segundo, desde que o canal abre.</summary>
    public void OnSample(long bufferedMs, bool playing, bool slow)
    {
        var now = clock();
        var previous = lastSampleAt;
        lastSampleAt = now;
        if (playing && stallStartedAt == null && firstFrameAt != null)
        {
            bufferMin = Math.Min(bufferMin ?? bufferedMs, bufferedMs);
            bufferSum += bufferedMs;
            bufferCount++;
            if (slow && previous != null) slowedMs += now - previous.Value;
        }
        if (now >= nextSampleAt)
        {
            // No primeiro minuto, de 5 em 5 segundos, para se ver bem o arranque. Depois, de 10 em 10.
            var interval = now - openedAt < EarlyWindowMs ? SampleEarlyMs : SampleIntervalMs;
            nextSampleAt = now + interval;
            if (samples.Count < MaxSamples)
            {
                samples.Add(new SessionSample((int)((now - openedAt) / 1000), bufferedMs, lastKbps, lastMaxReadMs, slow));
            }
        }
    }

    /// <summary>Devolve o resumo, ou null se o canal foi visto pouco tempo e sem problemas.</summary>
    public SessionSummary? Finish(PlaybackStats stats)
    {
        var now = clock();
        EndStall(now);
        long? watched = firstFrameAt is { } first ? now - first : null;
        var hadProblem = stalls > 0 || reconnects > 0 || retries > 0 || failure != null;
        if (!SessionPolicy.ShouldKeep(watched, hadProblem)) return null;
        Event("close");
        return new SessionSummary
        {
            StartedAt = SessionTime.Iso(startedAtWallMs),
            Channel = channel,
            LatencyMode = latencyMode,
            Outcome = hadProblem ? "problem" : "watched",
            OpenS = (now - openedAt) / 1000,
            WatchedS = (watched ?? 0L) / 1000,
            Format = stats.Format?.Code(),
            Width = stats.Width,
            Height = stats.Height,
            // O JSON não aceita NaN nem infinito.
            Fps = stats.Fps is { } fps && float.IsFinite(fps) ? fps : null,
            Codec = stats.Codec,
            FirstFrameMs = stats.FirstFrameMs,
            Rebuffers = stats.Rebuffers,
            StalledMs = stalledMs,
            LongestStallMs = longestStallMs,
            Reconnects = stats.Reconnects,
            Retries = retries,
            Failure = failure,
            DroppedFrames = stats.DroppedFrames,
            Slowdowns = stats.Slowdowns,
            SlowedMs = slowedMs,
            BufferMinMs = bufferMin,
            BufferAvgMs = bufferCount > 0 ? bufferSum / bufferCount : null,
            KbpsAvg = flowMs > 0 ? (int)(flowBytes * 8 / flowMs) : null,
            DeliveryGaps = deliveryGaps,
            LongestReadMs = longestReadMs,
            Events = events.ToList(),
            Samples = samples.ToList(),
        };
    }

    private void EndStall(long now)
    {
        if (stallStartedAt is not { } started) return;
        stallStartedAt = null;
        var length = now - started;
        stalledMs += length;
        if (length > longestStallMs) longestStallMs = length;
        Event("stall_end", Inv($"ms={length}"));
    }

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Um ficheiro JSON por canal guardado, com os mais antigos apagados a partir de <c>maxFiles</c>.</summary>
public sealed class SessionStore(string dir, int maxFiles = 300)
{
    /// <summary>Devolve o caminho do ficheiro criado.</summary>
    public string Save(SessionSummary summary, long startedAtWallMs)
    {
        Directory.CreateDirectory(dir);
        var name = SessionTime.Local(startedAtWallMs).ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        // Com zapping, dois canais podem abrir no mesmo segundo.
        var file = Path.Combine(dir, $"{name}.json");
        var suffix = 2;
        while (File.Exists(file)) file = Path.Combine(dir, $"{name}_{suffix++}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(summary, SessionJsonContext.Default.SessionSummary));
        Prune();
        return file;
    }

    /// <summary>Do mais recente para o mais antigo. Os ficheiros que não se conseguem ler ficam de fora.</summary>
    public IReadOnlyList<SessionSummary> Recent(int limit) =>
        JsonFiles()
            .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal)
            .Select(Read)
            .OfType<SessionSummary>()
            .Take(limit)
            .ToList();

    public int Count() => JsonFiles().Count;

    public void Clear()
    {
        foreach (var f in JsonFiles()) File.Delete(f);
    }

    private static SessionSummary? Read(string file)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(file), SessionJsonContext.Default.SessionSummary);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private List<string> JsonFiles()
    {
        if (!Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir)
            .Where(f => string.Equals(Path.GetExtension(f), ".json", StringComparison.Ordinal))
            .ToList();
    }

    private void Prune()
    {
        var files = JsonFiles().OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToList();
        foreach (var old in files.SkipLast(maxFiles)) File.Delete(old);
    }
}

/// <summary>As datas como o <c>SimpleDateFormat</c> da app Android, na hora local.</summary>
internal static class SessionTime
{
    internal static DateTimeOffset Local(long epochMs) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(epochMs), TimeZoneInfo.Local);

    /// <summary>Por exemplo 2026-12-13T19:05:00+0000: o "Z" do Java dá o fuso sem dois pontos.</summary>
    internal static string Iso(long epochMs)
    {
        var time = Local(epochMs);
        var offset = time.Offset;
        var sign = offset < TimeSpan.Zero ? '-' : '+';
        offset = offset.Duration();
        return time.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) +
            string.Create(CultureInfo.InvariantCulture, $"{sign}{offset.Hours:00}{offset.Minutes:00}");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SessionSummary))]
internal sealed partial class SessionJsonContext : JsonSerializerContext
{
}
