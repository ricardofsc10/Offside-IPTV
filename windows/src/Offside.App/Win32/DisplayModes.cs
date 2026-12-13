using System.Windows;
using System.Windows.Interop;
using Offside.Core.Player;

namespace Offside.App.Win32;

/// <summary>
/// Põe o monitor numa frequência múltipla da do vídeo, como a app Android faz na TV: um jogo a
/// 50 imagens por segundo num ecrã a 60 Hz dá solavancos. A mudança é temporária: o Windows repõe
/// a frequência normal quando a app fecha, e a app repõe-na ao minimizar.
/// </summary>
public static class DisplayModes
{
    private static string? _changedDevice;

    /// <summary>Devolve verdadeiro se mudou de frequência.</summary>
    public static bool Apply(Window window, float frameRate)
    {
        // Mudar o modo de um monitor faz o Windows reconfigurar todos, e um jogo em ecrã inteiro
        // pode piscar, perder imagens ou sair do ecrã inteiro.
        if (GameDetector.Active) return false;
        var device = DeviceOf(window);
        if (device == null) return false;
        var current = Native.NewDevMode();
        if (!Native.EnumDisplaySettings(device, Native.ENUM_CURRENT_SETTINGS, ref current)) return false;

        var modes = new List<(DisplayModeInfo Info, Native.DEVMODE Mode)>();
        var mode = Native.NewDevMode();
        for (var i = 0; Native.EnumDisplaySettings(device, i, ref mode); i++)
        {
            if (mode.dmBitsPerPel == current.dmBitsPerPel)
            {
                modes.Add((new DisplayModeInfo(i, mode.dmPelsWidth, mode.dmPelsHeight, RealRate(mode.dmDisplayFrequency)), mode));
            }
            mode = Native.NewDevMode();
        }
        var currentInfo = new DisplayModeInfo(-1, current.dmPelsWidth, current.dmPelsHeight, RealRate(current.dmDisplayFrequency));
        if (DisplayModeMatcher.BestMode(modes.Select(m => m.Info).ToList(), currentInfo, frameRate) == null) return false;

        // Num PC, entre as frequências que servem, a mais alta: o rato e os menus ficam fluidos.
        var best = modes
            .Where(m => DisplayModeMatcher.BestMode([m.Info], currentInfo, frameRate) != null)
            .OrderByDescending(m => m.Info.RefreshRate)
            .Select(m => (Native.DEVMODE?)m.Mode)
            .FirstOrDefault();
        if (best == null) return false;
        var target = best.Value;
        target.dmFields = Native.DM_PELSWIDTH | Native.DM_PELSHEIGHT | Native.DM_DISPLAYFREQUENCY;
        var result = Native.ChangeDisplaySettingsEx(device, ref target, IntPtr.Zero, Native.CDS_FULLSCREEN, IntPtr.Zero);
        if (result != Native.DISP_CHANGE_SUCCESSFUL) return false;
        _changedDevice = device;
        return true;
    }

    /// <summary>Volta à frequência do Windows.</summary>
    public static void Restore()
    {
        if (_changedDevice == null) return;
        Native.ChangeDisplaySettingsEx(_changedDevice, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        _changedDevice = null;
    }

    /// <summary>O Windows dá 59 para 59,94 Hz e 23 para 23,976 Hz.</summary>
    internal static float RealRate(int hertz) => hertz switch
    {
        23 or 29 or 47 or 59 or 71 or 89 or 95 or 119 or 143 or 179 or 191 or 239 => (hertz + 1) * 1000f / 1001f,
        _ => hertz,
    };

    private static string? DeviceOf(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return null;
        var monitor = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFOEX>() };
        return Native.GetMonitorInfo(monitor, ref info) ? info.szDevice : null;
    }
}
