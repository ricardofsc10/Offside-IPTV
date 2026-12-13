using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Offside.App.Mpv;

/// <summary>
/// Abre o stream de um URI <c>offside://…</c>. Corre numa thread do mpv e pode bloquear.
/// Devolve <c>null</c> se não conseguir abrir; os detalhes da falha ficam com quem o implementa.
/// </summary>
public delegate Stream? MpvStreamProvider(string uri, CancellationToken cancel);

/// <summary>
/// Liga o stream_cb do mpv a streams .NET. Assim os bytes do direto passam pela app, que salta o
/// atraso do servidor ao abrir e mede o débito, como na app Android.
/// </summary>
internal static unsafe class MpvStreams
{
    private sealed class Source(Stream stream, CancellationTokenSource cancel)
    {
        public Stream Stream { get; } = stream;
        public CancellationTokenSource CancelSource { get; } = cancel;
    }

    private sealed class Registration(MpvStreamProvider provider)
    {
        public MpvStreamProvider Provider { get; } = provider;
    }

    // Os registos vivem enquanto a app vive: o mpv guarda o ponteiro.
    private static readonly ConcurrentBag<GCHandle> Registrations = new();

    public static void Register(IntPtr handle, string protocol, MpvStreamProvider provider)
    {
        var registration = GCHandle.Alloc(new Registration(provider));
        Registrations.Add(registration);
        MpvNative.StreamCbAddRo(handle, protocol, GCHandle.ToIntPtr(registration), &Open);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Open(IntPtr userData, byte* uri, MpvNative.StreamCbInfo* info)
    {
        try
        {
            var registration = (Registration)GCHandle.FromIntPtr(userData).Target!;
            var text = Marshal.PtrToStringUTF8((IntPtr)uri) ?? "";
            var cancel = new CancellationTokenSource();
            var stream = registration.Provider(text, cancel.Token);
            if (stream == null)
            {
                cancel.Dispose();
                return MpvNative.ErrorLoadingFailed;
            }
            var cookie = GCHandle.Alloc(new Source(stream, cancel));
            info->Cookie = GCHandle.ToIntPtr(cookie);
            info->Read = &Read;
            info->Seek = null;
            info->Size = null;
            info->Close = &Close;
            info->Cancel = &Cancel;
            return 0;
        }
        catch
        {
            return MpvNative.ErrorLoadingFailed;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static long Read(IntPtr cookie, byte* buffer, ulong count)
    {
        try
        {
            var source = (Source)GCHandle.FromIntPtr(cookie).Target!;
            if (source.CancelSource.IsCancellationRequested) return -1;
            var length = (int)Math.Min(count, 1024 * 1024);
            return source.Stream.Read(new Span<byte>(buffer, length));
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Cancel(IntPtr cookie)
    {
        try
        {
            var source = (Source)GCHandle.FromIntPtr(cookie).Target!;
            source.CancelSource.Cancel();
            // Fechar o stream desbloqueia uma leitura que esteja à espera da rede.
            source.Stream.Dispose();
        }
        catch
        {
            // Já fechado.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Close(IntPtr cookie)
    {
        var handle = GCHandle.FromIntPtr(cookie);
        try
        {
            var source = (Source)handle.Target!;
            source.CancelSource.Cancel();
            source.Stream.Dispose();
            source.CancelSource.Dispose();
        }
        catch
        {
            // Já fechado.
        }
        finally
        {
            handle.Free();
        }
    }
}
