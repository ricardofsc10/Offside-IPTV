using System.Net.NetworkInformation;
using System.Windows.Threading;

namespace Offside.App.Services;

/// <summary>Se há rede, e um aviso na thread da interface quando volta.</summary>
public static class NetworkState
{
    private static bool _last = HasNetwork();
    private static Dispatcher? _dispatcher;

    public static event Action? Restored;

    public static void Initialize(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        NetworkChange.NetworkAvailabilityChanged += (_, _) => Check();
        NetworkChange.NetworkAddressChanged += (_, _) => Check();
    }

    public static bool HasNetwork()
    {
        try
        {
            return NetworkInterface.GetIsNetworkAvailable();
        }
        catch (NetworkInformationException)
        {
            return true;
        }
    }

    private static void Check()
    {
        var now = HasNetwork();
        var restored = now && !_last;
        _last = now;
        if (restored) _dispatcher?.BeginInvoke(() => Restored?.Invoke());
    }
}
