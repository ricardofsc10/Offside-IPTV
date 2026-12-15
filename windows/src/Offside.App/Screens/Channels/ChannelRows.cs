using System.Globalization;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Offside.App.Ui;
using Offside.Core.Epg;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Channels;

/// <summary>Um item com uma chave estável, para o foco voltar a ele depois de a lista ser lida de novo.</summary>
public interface IKeyed
{
    string Key { get; }
}

/// <summary>
/// Uma barra de canal (o ChannelItem da TV): número, logótipo, nome, o programa a dar agora e o
/// progresso dele. O programa muda com o relógio e com o guia.
/// </summary>
public sealed class ChannelItem : Observable, IKeyed
{
    private string? _programTitle;
    private double _progress;

    /// <param name="showFavoriteTag">Dentro da secção dos favoritos, a etiqueta só repetiria o título da secção.</param>
    public ChannelItem(ChannelRow channel, string keyPrefix, bool showFavoriteTag = true)
    {
        Channel = channel;
        Key = keyPrefix + channel.StreamId.ToString(CultureInfo.InvariantCulture);
        ShowFavoriteTag = showFavoriteTag && channel.Favorite;
    }

    public ChannelRow Channel { get; }
    public string Key { get; }
    public string Number => (Channel.Number ?? Channel.Position + 1).ToString(CultureInfo.InvariantCulture);
    public string Name => Channel.Name;
    public string? IconUrl => Channel.IconUrl;
    public bool ShowFavoriteTag { get; }

    /// <summary>O programa a dar agora, se o canal estiver no guia.</summary>
    public string? ProgramTitle
    {
        get => _programTitle;
        private set => Set(ref _programTitle, value);
    }

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public void Update(EpgGuide guide, long nowMs)
    {
        var program = guide.Now(Channel.StreamId, nowMs);
        ProgramTitle = program?.Title;
        Progress = program?.Progress(nowMs) ?? 0;
    }

    public static ChannelItem Create(ChannelRow channel, string keyPrefix, EpgGuide guide, long nowMs, bool showFavoriteTag = true)
    {
        var item = new ChannelItem(channel, keyPrefix, showFavoriteTag);
        item.Update(guide, nowMs);
        return item;
    }
}

/// <summary>
/// Um jogo a dar agora (o ScoreBug da TV): o bloco do canal, o jogo em maiúsculas com a competição
/// e a hora de fim, e a barra de progresso.
/// </summary>
public sealed class LiveMatch : Observable, IKeyed
{
    private double _progress;

    public LiveMatch(ChannelRow channel, EpgProgram program, string keyPrefix, long nowMs)
    {
        Channel = channel;
        Program = program;
        Key = keyPrefix + channel.StreamId.ToString(CultureInfo.InvariantCulture);
        Tag = BroadcastText.ChannelTag(channel.Name);
        var match = ProgramTitles.MatchTitle(program.Title);
        Title = match.Title.ToUpperInvariant();
        var until = Strings.Get("until_time", EpgTime.Time(program.StopMs));
        Subtitle = match.Competition is { } competition ? $"{competition} · {until}" : until;
        _progress = program.Progress(nowMs);
    }

    public ChannelRow Channel { get; }
    public EpgProgram Program { get; }
    public string Key { get; }
    public string Tag { get; }
    public string Title { get; }
    public string Subtitle { get; }

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public void Update(long nowMs) => Progress = Program.Progress(nowMs);
}

/// <summary>Dois marcadores por linha, para cada jogo caber numa linha sem cortes.</summary>
public sealed class LivePair(LiveMatch first, LiveMatch? second)
{
    public LiveMatch First { get; } = first;
    public LiveMatch? Second { get; } = second;
    public bool HasSecond => Second != null;
    public IEnumerable<LiveMatch> Items => Second == null ? [First] : [First, Second];

    public static IReadOnlyList<LivePair> Of(IReadOnlyList<LiveMatch> matches) =>
        matches.Chunk(2).Select(pair => new LivePair(pair[0], pair.Length > 1 ? pair[1] : null)).ToList();
}

/// <summary>Uma categoria na lista. A que está a mudar de lugar mostra as setas em vez do número de canais.</summary>
public sealed class CategoryItem(CategorySummary category, bool picked) : IKeyed
{
    public const string KeyPrefix = "category-";

    public string Id => category.Id;
    public string Name => category.Name;
    public string Key => KeyPrefix + category.Id;
    public bool IsPicked { get; } = picked;
    public string Trailing => IsPicked ? "↑↓" : Strings.Plural("channels_count", category.ChannelCount);
}

/// <summary>O título verde de uma secção, com uma ajuda opcional ao lado.</summary>
public sealed record SectionRow(string Title, string? Hint = null)
{
    public static SectionRow Of(string name, string? hint = null) => new(Strings.Get(name).ToUpper(Strings.Culture), hint);
}

/// <summary>Uma linha de texto cinzento, como "sem categorias visíveis".</summary>
public sealed record TextRow(string Text);

/// <summary>As horas do guia, sempre em 24 horas e com algarismos latinos, como na TV.</summary>
internal static class EpgTime
{
    public static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static string Time(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Range(EpgProgram program) => $"{Time(program.StartMs)}–{Time(program.StopMs)}";
}

/// <summary>
/// A hora para as barras de progresso, que avança de 30 em 30 segundos (o rememberNow da TV).
/// Só corre com o ecrã à vista.
/// </summary>
internal sealed class NowTicker
{
    private const long IntervalMs = 30_000;
    private readonly DispatcherTimer _timer = new();

    public NowTicker(Action<long> tick)
    {
        _timer.Tick += (_, _) =>
        {
            Schedule();
            tick(EpgTime.NowMs);
        };
    }

    public void Start()
    {
        Schedule();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    // Alinhado com a meia hora do relógio, com uma folga para não disparar uns milissegundos antes.
    private void Schedule() => _timer.Interval = TimeSpan.FromMilliseconds(IntervalMs - EpgTime.NowMs % IntervalMs + 50);
}

/// <summary>
/// Um duplo clique abria o player duas vezes, porque o primeiro clique ainda está a abrir quando
/// chega o segundo. Um clique logo a seguir a outro não conta.
/// </summary>
internal sealed class OpenGuard
{
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(800);
    private DateTime _last = DateTime.MinValue;

    public bool TryOpen()
    {
        var now = DateTime.UtcNow;
        if (now - _last < Window) return false;
        _last = now;
        return true;
    }
}

internal static class SafeLoad
{
    /// <summary>Uma leitura sem esperar. Se a conta fechar a meio ou a base de dados falhar, a lista fica como estava.</summary>
    public static async void Run(Func<Task> load)
    {
        try
        {
            await load();
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or InvalidOperationException
                                      or IOException or SqliteException)
        {
        }
    }
}
