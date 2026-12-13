using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Offside.App.Player;
using Offside.App.Screens.Channels;
using Offside.App.Screens.Live;
using Offside.App.Screens.Login;
using Offside.App.Screens.Settings;
using Offside.App.Screens.Start;
using Offside.App.Screens.Vod;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.App.Win32;
using Offside.Core.Accounts;
using Offside.Core.Diagnostics;
using Offside.Core.Library;
using Offside.Core.Player;
using Offside.Core.Settings;
using Offside.Core.Text;
using Offside.Core.Xtream;
using CoreDiagnostics = Offside.Core.Diagnostics.Diagnostics;

namespace Offside.App;

public enum Section { Channels, Movies, Series, Settings }

/// <summary>O texto do relatório e os dois destinos: uma issue no GitHub ou um email.</summary>
public sealed record DiagnosticExport(string Text, string IssueUrl, string MailUrl);

/// <summary>Um filme ou episódio a tocar.</summary>
public sealed record VodPlayRequest(
    ProgressKind Kind,
    long Id,
    long? SeriesId,
    string Title,
    string? Subtitle,
    string Url,
    long StartMs);

/// <summary>
/// O estado da app: as contas, a sessão da conta ativa, as definições e a navegação. É o
/// AppViewModel e o MainScreen da TV. Só se usa na thread da interface.
/// </summary>
public sealed class AppModel : Observable
{
    private const int ReportSessions = 40;
    private static readonly TimeSpan ExitWindow = TimeSpan.FromMilliseconds(2_500);
    private static readonly TimeSpan ToastTime = TimeSpan.FromMilliseconds(2_500);

    private readonly DispatcherTimer _toastTimer;
    private CancellationTokenSource? _testCancel;
    private AccountList _accounts = new();
    private AccountSession? _session;
    private PlayerSettings _settings;
    private string? _toast;
    private DateTime _exitArmedAt = DateTime.MinValue;
    private bool _fullScreen;

    public AppModel(AppServices services, PlayerSettings settings)
    {
        Instance = this;
        Services = services;
        _settings = settings;
        _toastTimer = new DispatcherTimer { Interval = ToastTime };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            Toast = null;
        };
        NetworkState.Restored += () => _session?.RetryAfterNetwork();
    }

    /// <summary>A única instância, para os controlos partilhados (como o cabeçalho) que não recebem o modelo.</summary>
    public static AppModel Instance { get; private set; } = null!;

    public AppServices Services { get; }
    public Navigator Navigator { get; } = new();
    public XtreamClient Client => Services.Client;
    public MpvHost Mpv => Services.Mpv ?? throw new InvalidOperationException("video window not ready");

    /// <summary>A sessão da conta ativa. Só é nula no formulário da primeira conta.</summary>
    public AccountSession Session => _session ?? throw new InvalidOperationException("no active account");
    public bool HasSession => _session != null;

    public AccountList Accounts
    {
        get => _accounts;
        private set => Set(ref _accounts, value);
    }

    public PlayerSettings Settings
    {
        get => _settings;
        private set => Set(ref _settings, value);
    }

    /// <summary>Uma mensagem curta em baixo, que desaparece sozinha.</summary>
    public string? Toast
    {
        get => _toast;
        private set => Set(ref _toast, value);
    }

    public bool IsFullScreen
    {
        get => _fullScreen;
        set => Set(ref _fullScreen, value);
    }

    public event Action? ExitRequested;
    public event Action? FullScreenRequested;

    public static string AppVersion =>
        typeof(AppModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(AppModel).Assembly.GetName().Version?.ToString(3)
        ?? "0";

    public async void Start()
    {
        try
        {
            Accounts = await Services.Accounts.LoadAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // O ficheiro está bloqueado: melhor pedir a conta do que gravar uma lista vazia por cima.
            Accounts = new AccountList();
        }
        CoreDiagnostics.Secrets = SecretsOf(Accounts);
        if (Accounts.Active is { } active)
        {
            Open(active);
            Navigator.Reset(new StartScreen(this));
            Session.SyncIfDue();
        }
        else
        {
            Navigator.Reset(new LoginScreen(this));
        }
    }

    public void ShowToast(string text)
    {
        Toast = text;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    public void ToggleFullScreen() => FullScreenRequested?.Invoke();

    /// <summary>Esc. No primeiro ecrã, carregar duas vezes seguidas fecha a app, como na TV.</summary>
    public void Back()
    {
        if (Navigator.Current?.OnBack() == true) return;
        if (Navigator.Pop()) return;
        if (DateTime.UtcNow - _exitArmedAt < ExitWindow)
        {
            ExitRequested?.Invoke();
            return;
        }
        _exitArmedAt = DateTime.UtcNow;
        ShowToast(Strings.Get("press_back_again"));
    }

    /// <summary>O menu do topo abre a secção em qualquer ecrã, por cima do início.</summary>
    public void OpenSection(Section section)
    {
        if (_session == null) return;
        Navigator.PopTo<StartScreen>();
        if (Navigator.Current is StartScreen start) start.FocusedSection = section;
        Screen screen = section switch
        {
            Section.Channels => new ChannelsHomeScreen(this),
            Section.Movies => new VodBrowseScreen(this, VodKind.Movie),
            Section.Series => new VodBrowseScreen(this, VodKind.Series),
            _ => new SettingsScreen(this),
        };
        Navigator.Push(screen);
    }

    public void UpdateSettings(PlayerSettings settings)
    {
        var old = Settings;
        Settings = settings;
        try
        {
            Services.Settings.Save(settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // O ficheiro preso por um antivírus não pode fechar a app. Vale até fechar e grava-se na próxima mudança.
        }
        if (old.Diagnostics != settings.Diagnostics) CoreDiagnostics.SetEnabled(settings.Diagnostics);
        if (old.HardwareDecoding != settings.HardwareDecoding) Services.Mpv?.ApplyHardwareDecoding(settings.HardwareDecoding);
    }

    // ---- Navegação para o player e os detalhes ----

    public async void OpenPlayer(ChannelRow channel, ZapContext context)
    {
        if (_session == null) return;
        var allowed = await _session.Library.AllowedFormatsAsync();
        Navigator.Push(new LivePlayerScreen(this, channel, context, allowed));
    }

    /// <summary>Para os canais vindos de "Desporto agora": o zapping percorre a categoria do canal.</summary>
    public void OpenPlayerInCategory(ChannelRow channel) =>
        OpenPlayer(channel, channel.CategoryId is { } id ? new ZapContext.Category(id) : ZapContext.Favorites.Instance);

    public void OpenMovie(long streamId) => Navigator.Push(new MovieDetailScreen(this, streamId));

    public void OpenSeries(long seriesId) => Navigator.Push(new SeriesDetailScreen(this, seriesId));

    public void OpenVodPlayer(VodPlayRequest request) => Navigator.Push(new VodPlayerScreen(this, request));

    public VodPlayRequest MovieRequest(long streamId, string title, string extension, long? startMs) => new(
        ProgressKind.Movie,
        streamId,
        null,
        title,
        null,
        Client.MediaUrl(Session.Credentials, MediaKind.Movie, streamId, extension),
        startMs ?? 0);

    public VodPlayRequest EpisodeRequest(string seriesName, EpisodeRow episode, long? startMs) => new(
        ProgressKind.Episode,
        episode.Id,
        episode.SeriesId,
        seriesName,
        $"{VodFormat.SeasonLabel(episode.Season)} · {VodFormat.EpisodeTitle(episode.Number, episode.Title)}",
        Client.MediaUrl(Session.Credentials, MediaKind.Episode, episode.Id, episode.ContainerExtension),
        startMs ?? 0);

    /// <summary>"Continuar a ver": retoma logo no player. Se faltar alguma coisa, abre o detalhe.</summary>
    public async void Resume(VodItem item)
    {
        if (_session is not { } session) return;
        var vod = session.Vod;
        VodPlayRequest? request = null;
        if (item.Kind == VodKind.Movie)
        {
            if (await vod.MovieAsync(item.Id) is { } movie)
            {
                var progress = await vod.ProgressAsync(ProgressKind.Movie, item.Id);
                var start = ProgressPolicy.ResumePositionMs(progress?.PositionMs, progress?.DurationMs, progress?.Finished);
                request = MovieRequest(movie.StreamId, movie.Name, movie.ContainerExtension, start);
            }
        }
        else if (await vod.ContinueEpisodeAsync(item.Id) is { } episode)
        {
            var start = ProgressPolicy.ResumePositionMs(episode.PositionMs, episode.DurationMs, episode.Finished);
            request = EpisodeRequest(item.Title, episode, start);
        }
        if (request != null) OpenVodPlayer(request);
        else if (item.Kind == VodKind.Movie) OpenMovie(item.Id);
        else OpenSeries(item.Id);
    }

    /// <summary>Estado das sincronizações para o início. Os canais têm prioridade.</summary>
    public string? StartStatus()
    {
        if (_session is not { } session) return null;
        var channels = session.SyncState;
        var vod = session.VodSyncState;
        if (channels.Running) return Strings.Get("sync_channels_running", channels.Count);
        if (channels.Failed) return Strings.Get("sync_channels_failed", channels.Error!);
        if (vod.Running) return Strings.Get("sync_vod_running", vod.Count);
        if (vod.Failed) return Strings.Get("sync_vod_failed", vod.Error!);
        return null;
    }

    // ---- Contas ----

    private void Open(Account account)
    {
        _session?.Dispose();
        _session = new AccountSession(account, Services.Paths.Library(DatabaseName(account)), Services.Api, Client, Dispatcher.CurrentDispatcher);
        Raise(nameof(Session));
        Raise(nameof(HasSession));
    }

    /// <summary>Uma leitura ainda a meio, ou um antivírus, pode prender o ficheiro: fica para trás em vez de fechar a app.</summary>
    private static void DeleteDatabase(string path)
    {
        try
        {
            LibraryDatabase.DeleteFiles(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string DatabaseName(Account account) =>
        string.IsNullOrEmpty(account.DatabaseName) ? AccountRules.DatabaseName(account.Id) : account.DatabaseName;

    private async Task SaveAccounts(AccountList list)
    {
        Accounts = list;
        CoreDiagnostics.Secrets = SecretsOf(list);
        try
        {
            await Services.Accounts.SaveAsync(list);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Chamado de métodos async void: uma falha a gravar fechava a app. A lista em memória continua certa.
        }
    }

    public void StartAddAccount() => Navigator.Push(new LoginScreen(this) { CanCancel = _session != null });

    public void StartEditAccount(string id)
    {
        var account = Accounts.Accounts.FirstOrDefault(a => a.Id == id);
        if (account == null) return;
        Navigator.Push(new LoginScreen(this)
        {
            EditingId = account.Id,
            CanCancel = true,
            Name = account.Name,
            Server = account.Server,
            Username = account.Username,
            Password = account.Password,
            HideNewCategories = account.HideNewCategories,
        });
    }

    /// <summary>Volta às definições, de onde o formulário foi aberto.</summary>
    public void CancelAccountForm()
    {
        CancelTest();
        if (_session == null) return;
        if (!Navigator.Pop()) Navigator.Reset(new StartScreen(this));
    }

    public void CancelTest()
    {
        _testCancel?.Cancel();
        _testCancel = null;
    }

    private static string MissingMessage(LoginMode mode) =>
        Strings.Get(mode == LoginMode.M3u ? "err_m3u_link" : "err_fill_account");

    /// <summary>Testa a conta sem a guardar: entra, lê a lista de canais e abre um canal.</summary>
    public async void TestAccount(LoginScreen form)
    {
        var input = form.Input();
        var credentials = LoginRules.CredentialsFrom(input);
        if (credentials == null)
        {
            form.Error = MissingMessage(input.Mode);
            form.TestResult = [];
            return;
        }
        CancelTest();
        var cancel = new CancellationTokenSource();
        _testCancel = cancel;
        form.Error = null;
        form.TestResult = [];
        form.Testing = Strings.Get("progress_validating");
        var preference = Settings.Format;
        IReadOnlyList<TestLine> lines;
        try
        {
            var report = await ConnectionTest.RunAsync(
                Client,
                credentials,
                allowed => StreamPlan.Formats(allowed, preference)[0],
                channels => Application.Current.Dispatcher.BeginInvoke(() =>
                {
                    if (!cancel.IsCancellationRequested) form.Testing = Strings.Get("progress_reading_channels", channels);
                }),
                cancel.Token);
            lines = Describe(report);
        }
        catch (XtreamException e)
        {
            lines = [new TestLine(e.UserMessage(), true)];
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cancel.IsCancellationRequested) return;
        form.Testing = null;
        form.TestResult = lines;
    }

    private static IReadOnlyList<TestLine> Describe(ConnectionReport report)
    {
        var account = report.Account;
        var lines = new List<TestLine>();
        var expires = account.ExpiresAtEpochSeconds is { } seconds
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("d", Strings.Culture)
            : null;
        lines.Add(new TestLine(expires != null ? Strings.Get("test_account_until", expires) : Strings.Get("test_account_ok"), false));
        if (account.MaxConnections is { } max)
        {
            lines.Add(new TestLine(Strings.Get("test_connections", account.ActiveConnections ?? 0, max), false));
        }
        lines.Add(new TestLine(Strings.Plural("channels_count", report.Channels, report.Channels), false));
        var ok = report.StreamError == null;
        lines.Add(new TestLine(
            ok ? Strings.Get("test_stream_ok", report.StreamMs ?? 0) : Strings.Get("test_stream_failed", report.StreamError!.UserMessage()),
            !ok));
        return lines;
    }

    /// <summary>Acrescenta uma conta nova ou grava as alterações da que está a ser editada.</summary>
    public void SubmitAccount(LoginScreen form)
    {
        CancelTest();
        form.Testing = null;
        form.TestResult = [];
        var input = form.Input();
        var credentials = LoginRules.CredentialsFrom(input);
        if (credentials == null)
        {
            form.Error = MissingMessage(input.Mode);
            return;
        }
        var duplicate = Accounts.Accounts.Any(a =>
            a.Id != form.EditingId && a.Server == credentials.Server && a.Username == credentials.Username);
        // No modo de servidor, o formulário passa a mostrar o endereço já limpo e os campos preenchidos.
        if (input.Mode == LoginMode.Xtream)
        {
            form.Server = credentials.Server;
            form.Username = credentials.Username;
            form.Password = credentials.Password;
        }
        if (duplicate)
        {
            form.Error = Strings.Get("err_account_exists");
            return;
        }
        form.Error = null;
        var name = AccountRules.DisplayName(input.Name, credentials.Server);
        if (form.EditingId == null) AddAccount(form, name, credentials, input.HideNewCategories);
        else EditAccount(form, form.EditingId, name, credentials, input.HideNewCategories);
    }

    private async void AddAccount(LoginScreen form, string name, XtreamCredentials credentials, bool hideNew)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var account = new Account(id, name, credentials.Server, credentials.Username, credentials.Password,
            DatabaseName: AccountRules.DatabaseName(id), HideNewCategories: hideNew);
        form.Progress = Strings.Get("progress_validating");
        // A conta nova tem a sua base de dados. A anterior só fecha se a nova funcionar.
        var path = Services.Paths.Library(account.DatabaseName);
        var candidate = new AccountSession(account, path, Services.Api, Client, Dispatcher.CurrentDispatcher);
        try
        {
            await candidate.FirstSync(channels => form.Progress = Strings.Get("progress_reading_channels", channels));
        }
        catch (XtreamException e)
        {
            candidate.Dispose();
            DeleteDatabase(path);
            form.Progress = null;
            form.Error = e.UserMessage();
            return;
        }
        _session?.Dispose();
        _session = candidate;
        Raise(nameof(Session));
        Raise(nameof(HasSession));
        await SaveAccounts(AccountRules.UpsertAndActivate(Accounts, account));
        Navigator.Reset(new StartScreen(this));
        candidate.StartVodSync();
        candidate.RefreshEpg(force: false);
    }

    /// <summary>Valida a conta no servidor e grava. Os dados da conta ficam todos.</summary>
    private async void EditAccount(LoginScreen form, string id, string name, XtreamCredentials credentials, bool hideNew)
    {
        var existing = Accounts.Accounts.FirstOrDefault(a => a.Id == id);
        if (existing == null) return;
        form.Progress = Strings.Get("progress_validating");
        try
        {
            await Client.LoginAsync(credentials);
        }
        catch (XtreamException e)
        {
            form.Progress = null;
            form.Error = e.UserMessage();
            return;
        }
        var updated = existing with
        {
            Name = name,
            Server = credentials.Server,
            Username = credentials.Username,
            Password = credentials.Password,
            HideNewCategories = hideNew,
        };
        await SaveAccounts(AccountRules.Update(Accounts, updated));
        if (_session is { } current && current.Account.Id == id)
        {
            current.UpdateAccount(updated);
            current.SyncNow();
        }
        CancelAccountForm();
    }

    public async void SwitchAccount(string id)
    {
        if (_session?.Account.Id == id) return;
        var account = Accounts.Accounts.FirstOrDefault(a => a.Id == id);
        if (account == null) return;
        await SaveAccounts(AccountRules.Activate(Accounts, id));
        Open(account);
        Navigator.Reset(new StartScreen(this));
        Session.SyncIfDue();
    }

    /// <summary>Apaga a conta e todos os dados dela neste computador.</summary>
    public async void RemoveAccount(string id)
    {
        var account = Accounts.Accounts.FirstOrDefault(a => a.Id == id);
        if (account == null) return;
        var wasActive = _session?.Account.Id == id;
        if (wasActive)
        {
            _session?.Dispose();
            _session = null;
            Raise(nameof(HasSession));
        }
        DeleteDatabase(Services.Paths.Library(DatabaseName(account)));
        var remaining = AccountRules.Remove(Accounts, id);
        await SaveAccounts(remaining);
        if (!wasActive) return;
        if (remaining.Active is { } next)
        {
            Open(next);
            Navigator.Reset(new StartScreen(this));
            Navigator.Push(new SettingsScreen(this));
            Session.SyncIfDue();
        }
        else
        {
            Navigator.Reset(new LoginScreen(this));
        }
    }

    /// <summary>Se as categorias que aparecem pela primeira vez na conta ativa ficam escondidas.</summary>
    public bool HideNewCategories => _session?.Account.HideNewCategories ?? false;

    public async void SetHideNewCategories(bool hidden)
    {
        if (_session is not { } current) return;
        var updated = current.Account with { HideNewCategories = hidden };
        current.UpdateAccount(updated);
        Raise(nameof(HideNewCategories));
        await SaveAccounts(AccountRules.Update(Accounts, updated));
    }

    public async void UpdateEpgUrl(string url)
    {
        if (_session is not { } current) return;
        var updated = current.Account with { EpgUrl = url.Trim() };
        if (updated == current.Account) return;
        current.UpdateAccount(updated);
        await SaveAccounts(AccountRules.Update(Accounts, updated));
    }

    // ---- Diagnóstico ----

    /// <summary>O relatório de diagnóstico, com o texto que o utilizador vê e os links do QR e dos botões.</summary>
    public async Task<DiagnosticExport> DiagnosticExportAsync()
    {
        var current = Settings;
        var gpu = Services.Mpv?.GpuName ?? GpuInfo.Detect().Name;
        var context = new ReportContext(
            AppVersion: $"{AppVersion} (windows)",
            Device: string.IsNullOrWhiteSpace(gpu) ? "PC" : $"PC, {gpu}",
            Os: $"Windows {Environment.OSVersion.Version}",
            Settings: $"lat={Code(current.Latency)} fmt={Code(current.Format)} fps={Code(current.FrameRate)}" +
                $" hw={(current.HardwareDecoding ? 1 : 0)} fit={Code(current.VideoFit)} accounts={Accounts.Accounts.Count}");
        var secrets = SecretsOf(Accounts);
        var intro = Strings.Get("report_intro");
        return await Task.Run(() =>
        {
            var sessions = CoreDiagnostics.Sessions.Recent(ReportSessions);
            var crashes = CoreDiagnostics.Crashes.All();
            var title = DiagnosticReport.Title(sessions, crashes);
            var body = DiagnosticReport.Body(context, sessions, CoreDiagnostics.Log.Lines(), crashes, secrets, intro);
            return new DiagnosticExport(body, DiagnosticReport.IssueUrl(title, body), DiagnosticReport.MailUrl(title, body));
        });
    }

    /// <summary>Os nomes dos valores como na app Android (MINIMUM, MPEG_TS…), para o relatório ler igual.</summary>
    private static string Code<T>(T value) where T : struct, Enum =>
        string.Concat(value.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + c : c.ToString())).ToUpperInvariant();

    private static IReadOnlyList<string> SecretsOf(AccountList list) =>
        list.Accounts.SelectMany(a => new[] { AccountRules.DefaultName(a.Server), a.Username, a.Password }).ToList();

    /// <summary>A janela vai fechar: o ecrã atual guarda o que tiver a guardar.</summary>
    public void Shutdown()
    {
        Navigator.Current?.OnClosed();
        _session?.Dispose();
    }
}
