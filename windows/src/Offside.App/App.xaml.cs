using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Text;
using CoreDiagnostics = Offside.Core.Diagnostics.Diagnostics;

namespace Offside.App;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // O SQLite que vem com a app: o do Windows (winsqlite3) é antigo em algumas versões do Windows 10.
        SQLitePCL.Batteries_V2.Init();
        Services = new AppServices();
        CoreDiagnostics.Init(Services.Paths.Diagnostics);
        var settings = Services.Settings.Load();
        CoreDiagnostics.SetEnabled(settings.Diagnostics);

        Strings.Initialize(settings.Language);
        var culture = Strings.Culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        // As datas e os números das vistas seguem a língua da app, não a do Windows.
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));

        DispatcherUnhandledException += OnUnhandled;
        NetworkState.Initialize(Dispatcher);
        Artwork.Initialize(Services.Images, Services.Paths.Images);

        var model = new AppModel(Services, settings);
        var window = new MainWindow(model);
        MainWindow = window;
        window.Show();
        model.Start();
    }

    /// <summary>Fecha e volta a abrir a app, por exemplo depois de mudar de língua.</summary>
    public static void Restart()
    {
        try
        {
            if (Environment.ProcessPath is { } path) Process.Start(new ProcessStartInfo(path) { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Sem a nova cópia, a app continua aberta na língua antiga.
            return;
        }
        Current.Shutdown();
    }

    /// <summary>
    /// Um erro que escapou a um ecrã. Fica no diagnóstico (só o tipo e onde, sem dados) e a app continua:
    /// fechar a meio de um jogo é pior do que um botão que não respondeu.
    /// </summary>
    private void OnUnhandled(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        if (e.Exception is OutOfMemoryException or StackOverflowException or AccessViolationException) return;
        var frame = new StackTrace(e.Exception).GetFrames().FirstOrDefault(f => f.GetMethod()?.DeclaringType?.Namespace?.StartsWith("Offside", StringComparison.Ordinal) == true);
        var where = frame?.GetMethod() is { } method ? $"{method.DeclaringType?.Name}.{method.Name}" : "?";
        CoreDiagnostics.Note("OffsideApp", $"unhandled error={e.Exception.GetType().Name} at={where}");
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services?.Dispose();
        base.OnExit(e);
    }
}
