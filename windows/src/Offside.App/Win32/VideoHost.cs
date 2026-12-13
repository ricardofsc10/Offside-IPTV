using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Offside.App.Win32;

/// <summary>
/// A janela nativa onde o mpv desenha o vídeo, com Direct3D 11. O WPF não consegue desenhar por
/// cima dela, por isso os controlos do player ficam numa janela transparente à parte.
/// </summary>
public sealed class VideoHost : HwndHost
{
    public IntPtr VideoHandle { get; private set; }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        VideoHandle = Native.CreateWindowEx(
            0, "static", "",
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPSIBLINGS | Native.WS_CLIPCHILDREN | Native.SS_BLACKRECT,
            0, 0, 1, 1, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return new HandleRef(this, VideoHandle);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        Native.DestroyWindow(hwnd.Handle);
        VideoHandle = IntPtr.Zero;
    }
}
