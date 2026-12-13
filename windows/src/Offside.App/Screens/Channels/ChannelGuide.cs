using Microsoft.Data.Sqlite;
using Offside.App.Ui;
using Offside.Core.Epg;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Channels;

/// <summary>Um programa de "A seguir": a hora de início e o título.</summary>
public sealed record UpcomingProgram(string Time, string Title);

/// <summary>
/// O painel ao lado da lista (o ChannelGuidePane da TV): o canal com foco, o que está a dar, a
/// descrição e o que vem a seguir. A descrição só se lê da base de dados quando o foco para no canal.
/// </summary>
public sealed class ChannelGuide(Func<EpgProgram, CancellationToken, Task<string?>> loadDescription) : Observable
{
    private static readonly TimeSpan DescriptionDelay = TimeSpan.FromMilliseconds(250);

    private CancellationTokenSource? _descriptionCancel;
    private ChannelRow? _channel;
    private EpgProgram? _current;
    private string? _description;
    private string? _emptyText;
    private string? _currentTitle;
    private string? _timeRange;
    private string? _minutesLeft;
    private double _progress;
    private bool _isSport;
    private string? _competition;
    private IReadOnlyList<UpcomingProgram> _next = [];

    public ChannelRow? Channel => _channel;
    public bool HasChannel => _channel != null;
    public string Tag => _channel == null ? "" : BroadcastText.ChannelTag(_channel.Name);
    public string Name => _channel?.Name ?? "";
    public string? IconUrl => _channel?.IconUrl;

    /// <summary>Sem programas: sem guia nenhum, ou só este canal sem programas.</summary>
    public string? EmptyText
    {
        get => _emptyText;
        private set => Set(ref _emptyText, value);
    }

    public bool HasCurrent => _current != null;

    public bool IsSport
    {
        get => _isSport;
        private set => Set(ref _isSport, value);
    }

    /// <summary>A competição, em maiúsculas como as etiquetas da TV.</summary>
    public string? Competition
    {
        get => _competition;
        private set => Set(ref _competition, value);
    }

    public string? CurrentTitle
    {
        get => _currentTitle;
        private set => Set(ref _currentTitle, value);
    }

    public string? TimeRange
    {
        get => _timeRange;
        private set => Set(ref _timeRange, value);
    }

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public string? MinutesLeft
    {
        get => _minutesLeft;
        private set => Set(ref _minutesLeft, value);
    }

    public string? Description
    {
        get => _description;
        private set => Set(ref _description, value);
    }

    public IReadOnlyList<UpcomingProgram> Next
    {
        get => _next;
        private set => Set(ref _next, value);
    }

    /// <summary>Mostra o canal. Volta a ser chamado a cada passo do relógio e quando o guia muda.</summary>
    public void Show(ChannelRow? channel, EpgGuide guide, long nowMs)
    {
        if (!Equals(channel, _channel))
        {
            _channel = channel;
            Raise(nameof(Channel));
            Raise(nameof(HasChannel));
            Raise(nameof(Tag));
            Raise(nameof(Name));
            Raise(nameof(IconUrl));
        }
        if (channel == null)
        {
            SetCurrent(null, nowMs);
            EmptyText = null;
            Next = [];
            return;
        }
        var programs = guide.Upcoming(channel.StreamId, nowMs, 5);
        var current = programs.Count > 0 && programs[0].StartMs <= nowMs ? programs[0] : null;
        EmptyText = programs.Count > 0 ? null : Strings.Get(guide.IsEmpty ? "guide_none" : "guide_channel_empty");
        SetCurrent(current, nowMs);
        var next = programs.Where(p => p.StartMs > nowMs).Take(3).Select(p => new UpcomingProgram(EpgTime.Time(p.StartMs), p.Title)).ToList();
        if (!next.SequenceEqual(Next)) Next = next;
    }

    /// <summary>O ecrã saiu de vista: uma descrição a caminho já não interessa.</summary>
    public void Stop()
    {
        _descriptionCancel?.Cancel();
        _descriptionCancel = null;
    }

    private void SetCurrent(EpgProgram? current, long nowMs)
    {
        var changed = !Equals(current, _current);
        _current = current;
        if (current == null)
        {
            CurrentTitle = null;
            TimeRange = null;
            MinutesLeft = null;
            Progress = 0;
            IsSport = false;
            Competition = null;
        }
        else
        {
            var match = ProgramTitles.ProgramTitle(current.Title, current.Sport);
            IsSport = current.Sport;
            Competition = current.Sport ? match.Competition?.ToUpperInvariant() : null;
            CurrentTitle = current.Sport ? match.Title.ToUpperInvariant() : current.Title;
            TimeRange = EpgTime.Range(current);
            Progress = current.Progress(nowMs);
            MinutesLeft = Strings.Get("minutes_left", (int)Math.Max(0, (current.StopMs - nowMs) / 60_000));
        }
        if (!changed) return;
        Raise(nameof(HasCurrent));
        Description = null;
        Stop();
        if (current != null) LoadDescription(current);
    }

    private async void LoadDescription(EpgProgram program)
    {
        var cancel = new CancellationTokenSource();
        _descriptionCancel = cancel;
        try
        {
            // Espera o foco parar, para percorrer a lista não fazer uma consulta por canal.
            await Task.Delay(DescriptionDelay, cancel.Token);
            var text = await loadDescription(program, cancel.Token);
            if (!cancel.IsCancellationRequested) Description = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or InvalidOperationException
                                      or IOException or SqliteException)
        {
        }
    }
}
