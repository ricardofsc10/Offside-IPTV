using System.Windows.Threading;
using Offside.App.Ui;
using Offside.Core.Accounts;
using Offside.Core.Epg;
using Offside.Core.Library;
using Offside.Core.Text;
using Offside.Core.Xtream;
using CoreDiagnostics = Offside.Core.Diagnostics.Diagnostics;

namespace Offside.App.Services;

public enum EpgStatus { Off, Running, Ready, Failed }

/// <summary>Uma sincronização: parada, a correr com uma contagem, ou falhada com uma mensagem.</summary>
public sealed record SyncState(bool Running = false, int Count = 0, string? Error = null, bool RetryOnNetwork = false)
{
    public static SyncState Idle { get; } = new();
    public bool Failed => Error != null;
}

/// <summary>
/// Tudo o que pertence a uma conta: a base de dados, a sincronização, o guia e as listas. Trocar de
/// conta fecha esta sessão e abre outra, sem misturar dados. Só se usa na thread da interface.
/// </summary>
public sealed class AccountSession : Observable, IDisposable
{
    private const string StatsTag = "OffsideStats";
    private static readonly TimeSpan EpgUrlDebounce = TimeSpan.FromSeconds(3);

    private readonly LibraryDatabase _database;
    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _closed = new();
    private readonly DispatcherTimer _epgUrlTimer;
    private Task? _epgTask;
    private Task? _vodSyncTask;
    // As escritas em curso. Fechar a sessão espera por elas, senão a posição gravada ao sair do player perdia-se.
    private readonly List<Task> _writes = [];

    private Account _account;
    private EpgGuide _guide = EpgGuide.Empty;
    private EpgStatus _epgStatus = EpgStatus.Off;
    private string? _epgText = Strings.Get("epg_off");
    private SyncState _sync = SyncState.Idle;
    private SyncState _vodSync = SyncState.Idle;

    public AccountSession(Account account, string databasePath, HttpClient http, XtreamClient client, Dispatcher dispatcher)
    {
        _account = account;
        _dispatcher = dispatcher;
        Client = client;
        _database = LibraryDatabase.Open(databasePath);
        _database.Changed += change => _dispatcher.BeginInvoke(() =>
        {
            if (!_closed.IsCancellationRequested) DataChanged?.Invoke(change);
        });
        Library = new LibraryRepository(_database, client);
        Vod = new VodRepository(_database, client);
        Epg = new EpgRepository(_database, http);
        _epgUrlTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = EpgUrlDebounce };
        _epgUrlTimer.Tick += (_, _) =>
        {
            _epgUrlTimer.Stop();
            RefreshEpg(force: false);
        };
        _ = LoadGuideAtStart();
    }

    public XtreamClient Client { get; }
    public LibraryRepository Library { get; }
    public VodRepository Vod { get; }
    public EpgRepository Epg { get; }

    public Account Account => _account;
    public XtreamCredentials Credentials => _account.Credentials;
    public string DatabasePath => _database.FilePath;

    /// <summary>Uma escrita na base de dados, já na thread da interface. Os ecrãs voltam a ler o que mudou.</summary>
    public event Action<DataChange>? DataChanged;

    /// <summary>O guia em memória, que as listas de canais e o player leem.</summary>
    public EpgGuide Guide
    {
        get => _guide;
        private set => Set(ref _guide, value);
    }

    public EpgStatus EpgStatus
    {
        get => _epgStatus;
        private set => Set(ref _epgStatus, value);
    }

    /// <summary>"Ligado a N canais, atualizado às…" ou a mensagem de erro.</summary>
    public string? EpgText
    {
        get => _epgText;
        private set => Set(ref _epgText, value);
    }

    public SyncState SyncState
    {
        get => _sync;
        private set => Set(ref _sync, value);
    }

    /// <summary>Filmes e séries sincronizam à parte, depois dos canais, e uma falha não toca nos canais.</summary>
    public SyncState VodSyncState
    {
        get => _vodSync;
        private set => Set(ref _vodSync, value);
    }

    private CancellationToken Token => _closed.Token;

    /// <summary>Chamado quando a conta muda sem trocar de base de dados, por exemplo uma password nova.</summary>
    public void UpdateAccount(Account updated)
    {
        var urlChanged = updated.EpgUrl != _account.EpgUrl;
        _account = updated;
        Raise(nameof(Account));
        if (urlChanged)
        {
            // Cada tecla no campo do endereço grava a conta. Só se descarrega quando se para de escrever.
            _epgUrlTimer.Stop();
            _epgUrlTimer.Start();
        }
    }

    public void Dispose()
    {
        if (_closed.IsCancellationRequested) return;
        _epgUrlTimer.Stop();
        try
        {
            // As escritas já pedidas (a posição do filme, as categorias) acabam antes de a base de dados fechar.
            Task.WaitAll(_writes.ToArray(), TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Uma escrita que falhou já não se pode repetir.
        }
        _writes.Clear();
        _closed.Cancel();
        _database.Dispose();
    }

    private async Task LoadGuideAtStart()
    {
        try
        {
            await ReloadGuide();
            if (await Epg.InfoAsync(Token) != null) CoreDiagnostics.Note(StatsTag, await Epg.CoverageLineAsync(Token));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ReloadGuide()
    {
        Guide = await Epg.LoadGuideAsync(Token);
        var info = await Epg.InfoAsync(Token);
        if (EpgStatus != EpgStatus.Running && info != null && !string.IsNullOrWhiteSpace(_account.EpgUrl))
        {
            SetEpgReady(info);
        }
    }

    private void SetEpgReady(EpgInfo? info)
    {
        EpgStatus = EpgStatus.Ready;
        var at = DateTimeOffset.FromUnixTimeMilliseconds(info?.ImportedAt ?? 0).ToLocalTime();
        EpgText = Strings.Get("epg_ready", info?.Linked ?? 0, at.ToString("g", Strings.Culture));
    }

    public void SetFavorite(long streamId, bool favorite) => Fire(ct =>
        favorite ? Library.AddFavoriteAsync(streamId, ct) : Library.RemoveFavoriteAsync(streamId, ct));

    public void RetryAfterNetwork()
    {
        if (SyncState.RetryOnNetwork) _ = Sync();
        if (VodSyncState.RetryOnNetwork) StartVodSync();
    }

    /// <summary>Descarrega o guia se o endereço mudou ou se passaram 12 horas. Com <paramref name="force"/>, sempre.</summary>
    public void RefreshEpg(bool force)
    {
        if (_epgTask is { IsCompleted: false }) return;
        _epgTask = RunEpg(force);
    }

    private async Task RunEpg(bool force)
    {
        try
        {
            var url = _account.EpgUrl;
            if (string.IsNullOrWhiteSpace(url))
            {
                await Epg.ClearAsync(Token);
                Guide = EpgGuide.Empty;
                EpgStatus = EpgStatus.Off;
                EpgText = Strings.Get("epg_off");
                return;
            }
            if (!force && !await Epg.IsRefreshDueAsync(url, Token)) return;
            EpgStatus = EpgStatus.Running;
            EpgText = Strings.Get("epg_running");
            try
            {
                var report = await Epg.RefreshAsync(url, Token);
                CoreDiagnostics.Note(StatsTag, report.LogLine());
                CoreDiagnostics.Note(StatsTag, await Epg.CoverageLineAsync(Token));
                Guide = await Epg.LoadGuideAsync(Token);
                SetEpgReady(await Epg.InfoAsync(Token));
            }
            catch (EpgException e)
            {
                // A mensagem nunca tem o endereço.
                CoreDiagnostics.Note(StatsTag, $"epgSync failed reason={e.Reason}");
                EpgStatus = EpgStatus.Failed;
                EpgText = Strings.Get("failed", EpgMessage(e.Reason));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Ao abrir a app e ao voltar a ela: a lista aparece logo e atualiza por trás.</summary>
    public async void SyncIfDue()
    {
        try
        {
            if (await Library.IsSyncDueAsync(Token)) await Sync();
            if (await Vod.IsSyncDueAsync(Token)) StartVodSync();
            RefreshEpg(force: false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (IsStorageError(e))
        {
            // A conta fechou a meio ou a base de dados falhou: um async void não pode deixar escapar a exceção.
        }
    }

    public async void SyncNow()
    {
        try
        {
            await Sync();
            StartVodSync();
            RefreshEpg(force: true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (IsStorageError(e))
        {
        }
    }

    /// <summary>Um erro da base de dados, ou dela já fechada (ObjectDisposedException é uma InvalidOperationException).</summary>
    private static bool IsStorageError(Exception e) =>
        e is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException;

    public void StartVodSync()
    {
        if (_vodSyncTask is { IsCompleted: false }) return;
        _vodSyncTask = RunVodSync();
    }

    private async Task RunVodSync()
    {
        VodSyncState = new SyncState(Running: true);
        try
        {
            var progress = new Progress<int>(items => VodSyncState = new SyncState(Running: true, Count: items));
            var report = await Vod.SyncAsync(Credentials, _account.HideNewCategories, ((IProgress<int>)progress).Report, Token);
            // Só números, para medir com a conta real sem expor títulos.
            CoreDiagnostics.Note(StatsTag, report.LogLine());
            VodSyncState = SyncState.Idle;
        }
        catch (XtreamException e)
        {
            CoreDiagnostics.Note(StatsTag, $"vodSync failed reason={e.Reason}");
            VodSyncState = new SyncState(Error: e.UserMessage(), RetryOnNetwork: e is XtreamException.Network or XtreamException.Timeout);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (IsStorageError(e))
        {
            // Sem isto ficava "a sincronizar" para sempre.
            CoreDiagnostics.Note(StatsTag, $"vodSync failed error={e.GetType().Name}");
            VodSyncState = SyncState.Idle;
        }
    }

    /// <summary>
    /// A primeira sincronização de uma conta nova. Ao contrário de <see cref="Sync"/>, deixa passar o
    /// erro, para o formulário o mostrar e a conta não ficar guardada.
    /// </summary>
    public async Task FirstSync(Action<int> onProgress)
    {
        var progress = new Progress<int>(onProgress);
        var report = await Library.SyncAsync(Credentials, _account.HideNewCategories, ((IProgress<int>)progress).Report, Token);
        CoreDiagnostics.Note(StatsTag, report.LogLine());
    }

    private async Task Sync()
    {
        if (SyncState.Running) return;
        SyncState = new SyncState(Running: true);
        try
        {
            var progress = new Progress<int>(channels => SyncState = new SyncState(Running: true, Count: channels));
            var report = await Library.SyncAsync(Credentials, _account.HideNewCategories, ((IProgress<int>)progress).Report, Token);
            CoreDiagnostics.Note(StatsTag, report.LogLine());
            // Os canais podem ter mudado de nome ou de ID do guia.
            if (await Epg.InfoAsync(Token) != null)
            {
                var link = await Epg.RelinkAsync(Token);
                CoreDiagnostics.Note(StatsTag, $"epgLink byId={link.ById} byName={link.ByName} unlinked={link.Unlinked}");
                CoreDiagnostics.Note(StatsTag, await Epg.CoverageLineAsync(Token));
                await ReloadGuide();
            }
            SyncState = SyncState.Idle;
        }
        catch (XtreamException e)
        {
            CoreDiagnostics.Note(StatsTag, $"sync failed reason={e.Reason}");
            SyncState = new SyncState(Error: e.UserMessage(), RetryOnNetwork: e is XtreamException.Network or XtreamException.Timeout);
        }
        catch (Exception e) when (IsStorageError(e))
        {
            // Sem isto ficava "a sincronizar" para sempre e nenhuma sincronização voltava a começar.
            CoreDiagnostics.Note(StatsTag, $"sync failed error={e.GetType().Name}");
            SyncState = SyncState.Idle;
        }
    }

    public void SetVodFavorite(VodItem item, bool favorite) => Fire(ct => Vod.SetFavoriteAsync(item.Kind, item.Id, favorite, ct));

    public void RemoveFromContinue(VodItem item) => Fire(ct => Vod.RemoveFromContinueAsync(item.Kind, item.Id, ct));

    public void SetVodCategoriesHidden(VodKind kind, IReadOnlyDictionary<string, bool> changes) =>
        Fire(ct => Vod.SetCategoriesHiddenAsync(kind, changes, ct));

    public void SetAllVodCategoriesHidden(VodKind kind, bool hidden) => Fire(ct => Vod.SetAllCategoriesHiddenAsync(kind, hidden, ct));

    /// <summary>Sem o token da sessão: a última gravação ao fechar o player não se pode perder.</summary>
    public void SaveProgress(ProgressKind kind, long id, long? seriesId, long positionMs, long durationMs)
    {
        if (_closed.IsCancellationRequested) return;
        Track(Vod.SaveProgressAsync(kind, id, seriesId, positionMs, durationMs));
    }

    public void SetCategoriesHidden(IReadOnlyDictionary<string, bool> changes) => Fire(ct => Library.SetCategoriesHiddenAsync(changes, ct));

    public void SetAllCategoriesHidden(bool hidden) => Fire(ct => Library.SetAllCategoriesHiddenAsync(hidden, ct));

    /// <summary>A ordem das categorias de canais, ou de filmes ou séries com <paramref name="kind"/>. Nula volta à do fornecedor.</summary>
    public void SetCategoryOrder(VodKind? kind, IReadOnlyList<string>? orderedIds) => Fire(ct => (kind, orderedIds) switch
    {
        (null, null) => Library.ResetCategoryOrderAsync(ct),
        (null, { } ids) => Library.SetCategoryOrderAsync(ids, ct),
        ({ } k, null) => Vod.ResetCategoryOrderAsync(k, ct),
        ({ } k, { } ids) => Vod.SetCategoryOrderAsync(k, ids, ct),
    });

    /// <summary>Uma escrita sem esperar pelo fim. Um erro fica no registo, não fecha a app.</summary>
    private async void Fire(Func<CancellationToken, Task> write)
    {
        try
        {
            var task = write(Token);
            Track(task);
            await task;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException)
        {
            CoreDiagnostics.Note(StatsTag, $"write failed error={e.GetType().Name}");
        }
    }

    private void Track(Task write)
    {
        _writes.RemoveAll(t => t.IsCompleted);
        if (!write.IsCompleted) _writes.Add(write);
    }

    private static string EpgMessage(string? reason) => reason switch
    {
        null => Strings.Get("epg_err_unknown"),
        _ when reason.StartsWith("network", StringComparison.Ordinal) => Strings.Get("epg_err_network"),
        _ when reason.StartsWith("http", StringComparison.Ordinal) => Strings.Get("epg_err_http", reason["http".Length..].Trim()),
        "invalid address" => Strings.Get("epg_err_invalid"),
        _ => Strings.Get("epg_err_format"),
    };
}

public static class XtreamMessages
{
    public static string UserMessage(this XtreamException e) => e switch
    {
        XtreamException.Network => Strings.Get("err_network"),
        XtreamException.Timeout => Strings.Get("err_timeout"),
        XtreamException.InvalidCredentials => Strings.Get("err_credentials"),
        XtreamException.AccountInactive inactive => Strings.Get("err_inactive", inactive.Status),
        XtreamException.ServerError server => Strings.Get("err_server", server.Code),
        XtreamException.EmptyLibrary => Strings.Get("err_empty"),
        _ => Strings.Get("err_malformed"),
    };
}
