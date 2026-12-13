using Offside.App.Ui;
using Offside.Core.Accounts;
using Offside.Core.Text;

namespace Offside.App.Screens.Login;

/// <summary>Uma linha do resultado do teste de ligação.</summary>
public sealed record TestLine(string Text, bool Failed);

/// <summary>
/// O formulário de uma conta. Sem <see cref="EditingId"/>, acrescenta uma conta nova.
/// <see cref="CanCancel"/> é falso quando não há nenhuma conta para onde voltar.
/// </summary>
public sealed class LoginScreen(AppModel app) : Screen
{
    private LoginMode _mode;
    private string _name = "";
    private string _server = "";
    private string _username = "";
    private string _password = "";
    private bool _hideNew;
    private string? _error;
    private string? _progress;
    private string? _testing;
    private IReadOnlyList<TestLine> _test = [];

    public string? EditingId { get; init; }
    public bool CanCancel { get; init; }
    public bool Editing => EditingId != null;

    public LoginMode Mode
    {
        get => _mode;
        set
        {
            if (!Set(ref _mode, value)) return;
            Raise(nameof(IsM3u));
            Raise(nameof(Help));
            Raise(nameof(ServerLabel));
        }
    }

    public bool IsM3u
    {
        get => Mode == LoginMode.M3u;
        set => Mode = value ? LoginMode.M3u : LoginMode.Xtream;
    }

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Server { get => _server; set => Set(ref _server, value); }
    public string Username { get => _username; set => Set(ref _username, value); }
    public string Password { get => _password; set => Set(ref _password, value); }

    public bool HideNewCategories
    {
        get => _hideNew;
        set
        {
            if (Set(ref _hideNew, value)) Raise(nameof(HideNewText));
        }
    }

    public string HideNewText => Strings.Get(HideNewCategories ? "on" : "off");

    public string? Error
    {
        get => _error;
        set => Set(ref _error, value);
    }

    /// <summary>A validação ou a primeira leitura dos canais. Enquanto corre, o formulário fica escondido.</summary>
    public string? Progress
    {
        get => _progress;
        set
        {
            if (Set(ref _progress, value)) Raise(nameof(IsBusy));
        }
    }

    public bool IsBusy => Progress != null;

    /// <summary>O passo do teste de ligação que está a correr.</summary>
    public string? Testing
    {
        get => _testing;
        set => Set(ref _testing, value);
    }

    public IReadOnlyList<TestLine> TestResult
    {
        get => _test;
        set => Set(ref _test, value);
    }

    public string Title => Editing ? Strings.Get("account_edit") : Strings.Get("account_new");
    public string Help => Strings.Get(IsM3u ? "login_m3u_help" : "login_help");
    public string ServerLabel => Strings.Get(IsM3u ? "field_m3u_link" : "field_server");
    public string SubmitText => Strings.Get(Editing ? "save" : "sign_in");

    public LoginInput Input() => new(Mode, Name, Server, Username, Password, HideNewCategories);

    public Command Submit => new(() => app.SubmitAccount(this));
    public Command Test => new(() =>
    {
        if (Testing == null) app.TestAccount(this);
    });
    public Command Cancel => new(() =>
    {
        if (CanCancel && !IsBusy) app.CancelAccountForm();
    });
    public Command ToggleHideNew => new(() => HideNewCategories = !HideNewCategories);

    // Enquanto valida, Esc não faz nada: a conta nova ainda pode ficar a meio.
    public override bool OnBack()
    {
        if (IsBusy) return true;
        if (!CanCancel) return false;
        app.CancelAccountForm();
        return true;
    }

    public override void OnClosed() => app.CancelTest();
}
