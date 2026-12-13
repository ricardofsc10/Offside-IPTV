namespace Offside.App.Services;

/// <summary>
/// Onde a app guarda as coisas. As contas e as definições ficam no perfil itinerante do Windows
/// (%APPDATA%); a biblioteca, as imagens e o diagnóstico, que se voltam a obter, ficam no local.
/// </summary>
public sealed class AppPaths
{
    public AppPaths()
    {
        Roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Offside IPTV");
        Local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Offside IPTV");
        Directory.CreateDirectory(Roaming);
        Directory.CreateDirectory(Local);
        Directory.CreateDirectory(Libraries);
    }

    public string Roaming { get; }
    public string Local { get; }
    public string Settings => Path.Combine(Roaming, "settings.json");
    public string Accounts => Path.Combine(Roaming, "accounts.dat");
    public string Libraries => Path.Combine(Local, "libraries");
    public string Images => Path.Combine(Local, "images");
    public string Diagnostics => Local;

    public string Library(string databaseName) => Path.Combine(Libraries, databaseName);
}
