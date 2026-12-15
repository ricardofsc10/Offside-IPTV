using System.ComponentModel;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Accounts;
using Offside.Core.Library;
using Offside.Core.Settings;
using Offside.Core.Text;

namespace Offside.App.Screens.Settings;

/// <summary>Uma conta na lista das definições.</summary>
public sealed class AccountEntry(Account account, bool active)
{
    public Account Account { get; } = account;
    public string Id => Account.Id;
    public string Name => Account.Name;
    public bool IsActive { get; } = active;
    public string Supporting => Strings.Get(IsActive ? "in_use" : "account_actions");

    /// <summary>A marca do foco, para voltar a esta conta.</summary>
    public string FocusKey => SettingsScreen.AccountKey(Account.Id);
}

/// <summary>
/// As definições: contas, sincronização, língua, player, guia e diagnóstico. Uma conta escolhida
/// abre as ações dela no lugar da lista, como na TV.
/// </summary>
public sealed class SettingsScreen : Screen
{
    private readonly AppModel _app;
    private readonly AccountSession _session;
    private readonly string? _currentLanguage;
    private SyncInfo? _syncInfo;
    private VodSyncInfo? _vodSyncInfo;
    private IReadOnlyList<AccountEntry> _accounts = [];
    private AccountEntry? _managing;
    private bool _confirmingRemove;
    private string? _pendingLanguage;
    private string _epgUrl;
    private bool _closed;

    public SettingsScreen(AppModel app)
    {
        _app = app;
        _session = app.Session;
        _currentLanguage = LanguageChoices.Stored(app.Settings.Language, Strings.Available);
        _pendingLanguage = _currentLanguage;
        // O texto fica local enquanto se escreve, para cada tecla não esperar pela gravação.
        _epgUrl = _session.Account.EpgUrl;
        BuildAccounts();
        _app.PropertyChanged += OnAppChanged;
        _session.PropertyChanged += OnSessionChanged;
        _session.DataChanged += OnDataChanged;
        LoadSyncInfo();
    }

    public static string AccountKey(string id) => "account:" + id;

    /// <summary>O item que fica com o foco ao voltar a este ecrã: "manage", "report", uma conta…</summary>
    public string? FocusKey { get; set; }

    // ---- Contas ----

    public IReadOnlyList<AccountEntry> Accounts
    {
        get => _accounts;
        private set => Set(ref _accounts, value);
    }

    /// <summary>A conta escolhida, com as ações dela. Nula mostra a lista.</summary>
    public AccountEntry? Managing
    {
        get => _managing;
        private set
        {
            if (!Set(ref _managing, value)) return;
            Raise(nameof(IsManaging));
            Raise(nameof(ManagingText));
        }
    }

    public bool IsManaging => Managing != null;

    public bool ConfirmingRemove
    {
        get => _confirmingRemove;
        private set
        {
            if (!Set(ref _confirmingRemove, value)) return;
            Raise(nameof(ManagingText));
            Raise(nameof(CanUseAccount));
        }
    }

    public bool CanUseAccount => Managing is { IsActive: false } && !ConfirmingRemove;

    public string ManagingText => Managing is not { } entry
        ? ""
        : ConfirmingRemove
            ? Strings.Get("remove_account_warning")
            : WithoutQuery(entry.Account.Server) + (entry.IsActive ? Strings.Get("account_in_use_suffix") : "");

    public Command OpenAccount => new(p =>
    {
        if (p is not AccountEntry entry) return;
        FocusKey = entry.FocusKey;
        ConfirmingRemove = false;
        Managing = entry;
        Raise(nameof(CanUseAccount));
    });

    public Command UseAccount => new(() =>
    {
        if (Managing is { } entry) _app.SwitchAccount(entry.Id);
    });

    public Command EditAccount => new(() =>
    {
        if (Managing is { } entry) _app.StartEditAccount(entry.Id);
    });

    public Command AskRemove => new(() => ConfirmingRemove = true);
    public Command CancelRemove => new(() => ConfirmingRemove = false);

    public Command ConfirmRemove => new(() =>
    {
        if (Managing is not { } entry) return;
        // O foco passa para a conta em uso. Se for esta, o ecrã abre de novo com a seguinte.
        FocusKey = _session.Account.Id == entry.Id ? null : AccountKey(_session.Account.Id);
        ConfirmingRemove = false;
        Managing = null;
        _app.RemoveAccount(entry.Id);
    });

    public Command CloseAccount => new(CloseManaging);

    public Command AddAccount => new(() =>
    {
        FocusKey = "add";
        _app.StartAddAccount();
    });

    private void CloseManaging()
    {
        FocusKey = Managing?.FocusKey ?? FocusKey;
        ConfirmingRemove = false;
        Managing = null;
    }

    private void BuildAccounts()
    {
        var activeId = _session.Account.Id;
        Accounts = _app.Accounts.Accounts.Select(a => new AccountEntry(a, a.Id == activeId)).ToList();
        // A conta aberta pode ter sido editada no formulário.
        if (Managing is { } managing)
        {
            Managing = Accounts.FirstOrDefault(a => a.Id == managing.Id);
            Raise(nameof(CanUseAccount));
        }
    }

    // ---- Sincronização ----

    public Command ManageCategories => new(() =>
    {
        FocusKey = "manage";
        _app.Navigator.Push(new ManageCategoriesScreen(_app));
    });

    public Command SyncNow => new(() => _session.SyncNow());

    public string SyncText => SyncDescription() + "\n" + VodDescription();

    private string SyncDescription()
    {
        var state = _session.SyncState;
        if (state.Running) return Strings.Get("sync_running", state.Count);
        if (state.Failed) return Strings.Get("failed", state.Error!);
        return _syncInfo is { } info ? Strings.Get("last_sync", DateTimeText(info.LastSyncAt)) : Strings.Get("not_synced");
    }

    private string VodDescription()
    {
        var state = _session.VodSyncState;
        if (state.Running) return Strings.Get("vod_sync_running", state.Count);
        if (state.Failed) return Strings.Get("vod_sync_failed", state.Error!);
        return _vodSyncInfo is { } info
            ? Strings.Get("vod_sync_counts", info.MovieCount, info.SeriesCount)
            : Strings.Get("vod_not_synced");
    }

    public string AccountLine
    {
        get
        {
            if (_syncInfo is not { } info) return Strings.Get("account_no_data");
            var expires = info.ExpiresAtEpochSeconds is { } seconds
                ? Strings.Get(
                    "account_valid_until",
                    DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("D", Strings.Culture))
                : "";
            var connections = info.MaxConnections is { } max ? Strings.Plural("connections_count", max) : "";
            return Strings.Get("account_line", AccountStatus(info.AccountStatus), expires, connections);
        }
    }

    /// <summary>Os servidores Xtream devolvem o estado em inglês.</summary>
    private static string AccountStatus(string? status) => status?.ToLowerInvariant() switch
    {
        null => Strings.Get("status_unknown"),
        "active" => Strings.Get("status_active"),
        "expired" => Strings.Get("status_expired"),
        "banned" => Strings.Get("status_banned"),
        "disabled" => Strings.Get("status_disabled"),
        _ => Strings.Get("status_other", status),
    };

    private static string DateTimeText(long epochMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(epochMs).ToLocalTime().ToString("g", Strings.Culture);

    // ---- Língua ----

    /// <summary>O nome da língua escolhida com as setas, escrito nela própria.</summary>
    public string LanguageName => LanguageLabel(_pendingLanguage);

    public string LanguageSupporting => _pendingLanguage != _currentLanguage
        ? Strings.Get("language_apply", LanguageLabel(_pendingLanguage))
        : Strings.Get("language_desc");

    /// <summary>A língua escolhe-se com as setas e só Enter (ou um clique) aplica, porque a troca reinicia a app.</summary>
    public void StepLanguage(bool forward)
    {
        _pendingLanguage = LanguageChoices.Step(_pendingLanguage, Strings.Available, forward);
        Raise(nameof(LanguageName));
        Raise(nameof(LanguageSupporting));
    }

    /// <summary>Ao sair da linha sem aplicar, volta a mostrar a língua em uso.</summary>
    public void ResetLanguage()
    {
        if (_pendingLanguage == _currentLanguage) return;
        _pendingLanguage = _currentLanguage;
        Raise(nameof(LanguageName));
        Raise(nameof(LanguageSupporting));
    }

    public Command ApplyLanguage => new(() =>
    {
        if (_pendingLanguage == _currentLanguage) return;
        _app.UpdateSettings(_app.Settings with { Language = _pendingLanguage });
        App.Restart();
    });

    private static string LanguageLabel(string? choice) =>
        choice != null ? LanguageChoices.NativeName(choice) : Strings.Get("automatic");

    // ---- Player ----

    private PlayerSettings Current => _app.Settings;

    public string LatencyValue => Strings.Get(Current.Latency switch
    {
        LatencyMode.Balanced => "latency_balanced",
        LatencyMode.Stable => "latency_stable",
        _ => "latency_minimum",
    });

    // "Só se for imperceptível" não existe no PC: o texto do Windows diz "Desligado".
    public string FrameRateValue => Strings.Get(Current.FrameRate == FrameRateMode.Always ? "frame_rate_always" : "frame_rate_seamless");

    public string FormatValue => Strings.Get(Current.Format switch
    {
        FormatPreference.MpegTs => "format_mpeg_ts",
        FormatPreference.Hls => "format_hls",
        _ => "automatic",
    });

    public string HardwareDecodingValue => OnOff(Current.HardwareDecoding);

    public string StatsValue => Strings.Get(Current.Stats switch
    {
        StatsMode.OnZap => "stats_on_zap",
        StatsMode.Always => "stats_always",
        _ => "off",
    });

    public string VideoFitValue => Strings.Get(Current.VideoFit switch
    {
        VideoFit.Fill => "fit_fill",
        VideoFit.Stretch => "fit_stretch",
        _ => "fit_fit",
    });

    public string DiagnosticsValue => OnOff(Current.Diagnostics);
    public bool DiagnosticsOn => Current.Diagnostics;

    public Command CycleLatency => new(() => Update(Current with { Latency = Current.Latency.Next() }));
    public Command CycleFrameRate => new(() => Update(Current with { FrameRate = Current.FrameRate.Next() }));
    public Command CycleFormat => new(() => Update(Current with { Format = Current.Format.Next() }));
    public Command ToggleHardwareDecoding => new(() => Update(Current with { HardwareDecoding = !Current.HardwareDecoding }));
    public Command CycleStats => new(() => Update(Current with { Stats = Current.Stats.Next() }));
    public Command CycleVideoFit => new(() => Update(Current with { VideoFit = Current.VideoFit.Next() }));
    public Command ToggleDiagnostics => new(() => Update(Current with { Diagnostics = !Current.Diagnostics }));

    public Command SendReport => new(() =>
    {
        FocusKey = "report";
        _app.Navigator.Push(new DiagnosticScreen(_app));
    });

    private void Update(PlayerSettings settings) => _app.UpdateSettings(settings);

    private static string OnOff(bool value) => Strings.Get(value ? "on" : "off");

    // ---- Guia ----

    /// <summary>Cada alteração grava a conta. A sessão só descarrega quando se para de escrever.</summary>
    public string EpgUrl
    {
        get => _epgUrl;
        set
        {
            if (!Set(ref _epgUrl, value)) return;
            _app.UpdateEpgUrl(value);
        }
    }

    public string? EpgText => _session.EpgText;

    // ---- Sobre ----

    public string VersionText => Strings.Get("app_version", AppModel.AppVersion);

    public string? GpuText => _app.Services.Mpv?.GpuName is { Length: > 0 } name ? Strings.Get("gpu_line", name) : null;

    // ---- Teclas e ciclo de vida ----

    public override bool OnBack()
    {
        if (ConfirmingRemove)
        {
            ConfirmingRemove = false;
            return true;
        }
        if (Managing == null) return false;
        CloseManaging();
        return true;
    }

    public override void OnShown()
    {
        if (!_closed) LoadSyncInfo();
    }

    public override void OnClosed()
    {
        _closed = true;
        _app.PropertyChanged -= OnAppChanged;
        _session.PropertyChanged -= OnSessionChanged;
        _session.DataChanged -= OnDataChanged;
    }

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppModel.Accounts):
                BuildAccounts();
                break;
            case nameof(AppModel.Settings):
                foreach (var name in new[]
                {
                    nameof(LatencyValue), nameof(FrameRateValue), nameof(FormatValue), nameof(HardwareDecodingValue),
                    nameof(StatsValue), nameof(VideoFitValue), nameof(DiagnosticsValue), nameof(DiagnosticsOn),
                })
                {
                    Raise(name);
                }
                break;
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AccountSession.SyncState):
            case nameof(AccountSession.VodSyncState):
                Raise(nameof(SyncText));
                break;
            case nameof(AccountSession.EpgText):
                Raise(nameof(EpgText));
                break;
        }
    }

    private void OnDataChanged(DataChange change)
    {
        if ((change & (DataChange.SyncInfo | DataChange.VodSyncInfo)) != 0) LoadSyncInfo();
    }

    private async void LoadSyncInfo()
    {
        try
        {
            var info = await _session.Library.SyncInfoAsync();
            var vod = await _session.Vod.SyncInfoAsync();
            if (_closed) return;
            _syncInfo = info;
            _vodSyncInfo = vod;
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            return;
        }
        Raise(nameof(SyncText));
        Raise(nameof(AccountLine));
    }

    /// <summary>
    /// O endereço sem a parte depois do "?". Num servidor Xtream é aí que vão o utilizador e a
    /// password, e o ecrã pode estar à vista de outras pessoas.
    /// </summary>
    public static string WithoutQuery(string url)
    {
        var at = url.IndexOf('?');
        return at < 0 ? url : url[..at] + "?…";
    }
}
