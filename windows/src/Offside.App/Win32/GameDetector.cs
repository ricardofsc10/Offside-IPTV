using System.Runtime.InteropServices;
using System.Windows.Threading;
using CoreDiagnostics = Offside.Core.Diagnostics.Diagnostics;

namespace Offside.App.Win32;

/// <summary>
/// Sabe quando há um jogo (ou outra app) em ecrã inteiro noutro programa, para o vídeo passar a gastar
/// o mínimo da placa e não mexer no monitor enquanto se joga com um canal ao lado.
/// <para>
/// O jogo fica marcado pela janela, não pelo foco: clicar na app para mudar de canal não desliga o
/// modo, que só acaba quando a janela do jogo fecha ou deixa de ocupar o ecrã inteiro.
/// </para>
/// </summary>
public static partial class GameDetector
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private static DispatcherTimer? _timer;
    private static IntPtr _game;

    /// <summary>Há um jogo a correr em ecrã inteiro.</summary>
    public static bool Active { get; private set; }

    /// <summary>Corre no thread da interface.</summary>
    public static event Action? Changed;

    public static void Start(Dispatcher dispatcher)
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer(Interval, DispatcherPriority.Background, (_, _) => Check(), dispatcher);
        _timer.Start();
        Check();
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    private static void Check()
    {
        bool active;
        try
        {
            active = Detect();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            active = false;
        }
        if (active == Active) return;
        Active = active;
        CoreDiagnostics.Note("OffsideApp", $"game mode={(active ? "on" : "off")}");
        Changed?.Invoke();
    }

    private static bool Detect()
    {
        // O jogo já marcado continua enquanto a janela dele existir e ocupar o ecrã inteiro,
        // mesmo com a app em primeiro plano.
        if (_game != IntPtr.Zero)
        {
            if (IsWindow(_game) && CoversMonitor(_game)) return true;
            _game = IntPtr.Zero;
        }

        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || IsOurs(foreground)) return false;
        if (SHQueryUserNotificationState(out var state) != 0) return false;
        // 2: uma app em ecrã inteiro (jogos em janela sem bordas); 3: Direct3D em ecrã inteiro exclusivo.
        if (state is not (QunsBusy or QunsRunningD3DFullScreen)) return false;
        if (state == QunsBusy && !CoversMonitor(foreground)) return false;
        _game = foreground;
        return true;
    }

    private static bool IsOurs(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    private static bool CoversMonitor(IntPtr window)
    {
        if (IsIconic(window) || !GetWindowRect(window, out var rect)) return false;
        var monitor = MonitorFromWindow(window, MonitorDefaultToNull);
        if (monitor == IntPtr.Zero) return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return false;
        var screen = info.Monitor;
        return rect.Left <= screen.Left && rect.Top <= screen.Top && rect.Right >= screen.Right && rect.Bottom >= screen.Bottom;
    }

    private const int QunsBusy = 2;
    private const int QunsRunningD3DFullScreen = 3;
    private const uint MonitorDefaultToNull = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Rect rect);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
