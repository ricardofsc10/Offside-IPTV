namespace Offside.App.Win32;

/// <summary>Enquanto há vídeo, o ecrã não apaga nem o PC adormece. É o keepScreenOn da TV.</summary>
public static class SleepBlocker
{
    private static bool _active;

    public static void Set(bool active)
    {
        if (_active == active) return;
        _active = active;
        Native.SetThreadExecutionState(active
            ? Native.ES_CONTINUOUS | Native.ES_DISPLAY_REQUIRED | Native.ES_SYSTEM_REQUIRED
            : Native.ES_CONTINUOUS);
    }
}
