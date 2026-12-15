using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Offside.App.Mpv;

/// <summary>O fim de um ficheiro. <see cref="EntryId"/> diz a que <c>loadfile</c> pertence.</summary>
public sealed record EndFileInfo(int Reason, int Error, long EntryId)
{
    public bool IsError => Reason == MpvNative.EndFileError;
    public bool IsEof => Reason == MpvNative.EndFileEof;
}

/// <summary>
/// Um leitor mpv desenhado dentro de uma janela da app. Os acontecimentos chegam na thread da
/// interface. Nunca escreve registos do mpv, porque citam os URLs, que têm as credenciais.
/// </summary>
public sealed unsafe class MpvPlayer : IDisposable
{
    private IntPtr _handle;
    private readonly Dispatcher _dispatcher;
    private readonly Thread _events;
    private readonly Dictionary<ulong, string> _observed = new();
    private ulong _nextObserveId = 1;
    private ulong _nextRequest = 1;
    private readonly Dictionary<ulong, TaskCompletionSource<long?>> _requests = new();
    private volatile bool _disposed;

    public event Action<string, object?>? PropertyChanged;
    public event Action<long>? StartFile;
    public event Action? FileLoaded;
    public event Action? PlaybackRestart;
    public event Action? VideoReconfig;
    public event Action<EndFileInfo>? EndFile;

    private MpvPlayer(IntPtr handle, Dispatcher dispatcher)
    {
        _handle = handle;
        _dispatcher = dispatcher;
        _events = new Thread(EventLoop) { IsBackground = true, Name = "mpv-events" };
    }

    /// <summary>
    /// Cria o mpv dentro da janela <paramref name="wid"/>. As opções só valem aqui, antes de iniciar.
    /// Lança <see cref="DllNotFoundException"/> se o libmpv-2.dll não estiver ao lado da app.
    /// </summary>
    public static MpvPlayer Create(IntPtr wid, IEnumerable<KeyValuePair<string, string>> options, Dispatcher dispatcher)
    {
        var handle = MpvNative.Create();
        if (handle == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed");
        MpvNative.SetOptionString(handle, "wid", wid.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var (name, value) in options)
        {
            // Uma opção que esta versão do mpv não conhece não pode impedir o arranque.
            MpvNative.SetOptionString(handle, name, value);
        }
        var result = MpvNative.Initialize(handle);
        if (result < 0)
        {
            MpvNative.TerminateDestroy(handle);
            throw new InvalidOperationException($"mpv_initialize failed ({result})");
        }
        var player = new MpvPlayer(handle, dispatcher);
        player._events.Start();
        return player;
    }

    public bool IsAlive => !_disposed && _handle != IntPtr.Zero;

    public void Command(params string[] args) => _ = RunCommand(args, 0, async: false);

    /// <summary>Sem esperar pelo mpv: a interface não pode parar.</summary>
    public void CommandAsync(params string[] args) => _ = RunCommand(args, 0, async: true);

    /// <summary>
    /// Abre um ficheiro no lugar do atual. Devolve o id que o mpv lhe deu, o mesmo que chega em
    /// <see cref="EndFileInfo.EntryId"/>: assim um erro do canal anterior nunca é tomado pelo novo.
    /// </summary>
    /// <param name="options">Opções só para este ficheiro, como <c>demuxer-lavf-format=mpegts</c>. O mpv repõe-nas no fim.</param>
    public Task<long?> LoadFileAsync(string url, string? options = null)
    {
        if (!IsAlive) return Task.FromResult<long?>(null);
        var request = _nextRequest++;
        var reply = new TaskCompletionSource<long?>();
        lock (_requests) _requests[request] = reply;
        var result = RunCommand(options == null ? ["loadfile", url, "replace"] : ["loadfile", url, "replace", "-1", options], request, async: true);
        // Recusado logo: o mpv não manda resposta, e quem espera ficava à espera para sempre.
        if (result < 0)
        {
            lock (_requests) _requests.Remove(request);
            reply.TrySetResult(null);
        }
        return reply.Task;
    }

    private int RunCommand(string[] args, ulong request, bool async)
    {
        if (!IsAlive) return MpvNative.ErrorUninitialized;
        var pointers = new IntPtr[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++) pointers[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            fixed (IntPtr* array = pointers)
            {
                return async ? MpvNative.CommandAsync(_handle, request, array) : MpvNative.Command(_handle, array);
            }
        }
        finally
        {
            foreach (var pointer in pointers)
            {
                if (pointer != IntPtr.Zero) Marshal.FreeCoTaskMem(pointer);
            }
        }
    }

    public void Set(string name, string value)
    {
        if (IsAlive) MpvNative.SetPropertyString(_handle, name, value);
    }

    public void Set(string name, double value)
    {
        if (IsAlive) MpvNative.SetProperty(_handle, name, MpvNative.FormatDouble, &value);
    }

    public void Set(string name, bool value)
    {
        if (!IsAlive) return;
        var flag = value ? 1 : 0;
        MpvNative.SetProperty(_handle, name, MpvNative.FormatFlag, &flag);
    }

    public void Set(string name, long value)
    {
        if (IsAlive) MpvNative.SetProperty(_handle, name, MpvNative.FormatInt64, &value);
    }

    public string? GetString(string name)
    {
        if (!IsAlive) return null;
        var pointer = MpvNative.GetPropertyString(_handle, name);
        if (pointer == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUTF8(pointer);
        }
        finally
        {
            MpvNative.Free(pointer);
        }
    }

    public double? GetDouble(string name)
    {
        if (!IsAlive) return null;
        double value;
        return MpvNative.GetProperty(_handle, name, MpvNative.FormatDouble, &value) >= 0 ? value : null;
    }

    public long? GetLong(string name)
    {
        if (!IsAlive) return null;
        long value;
        return MpvNative.GetProperty(_handle, name, MpvNative.FormatInt64, &value) >= 0 ? value : null;
    }

    public bool? GetFlag(string name)
    {
        if (!IsAlive) return null;
        int value;
        return MpvNative.GetProperty(_handle, name, MpvNative.FormatFlag, &value) >= 0 ? value != 0 : null;
    }

    /// <summary>As mudanças chegam em <see cref="PropertyChanged"/>, já convertidas para o tipo pedido.</summary>
    public void Observe(string name, int format)
    {
        if (!IsAlive) return;
        var id = _nextObserveId++;
        lock (_observed) _observed[id] = name;
        MpvNative.ObserveProperty(_handle, id, name, format);
    }

    /// <summary>Um protocolo, como <c>offside://</c>, cujos bytes a app entrega ao mpv.</summary>
    public void RegisterStreamProtocol(string protocol, MpvStreamProvider provider)
    {
        if (!IsAlive) return;
        MpvStreams.Register(_handle, protocol, provider);
    }

    private void EventLoop()
    {
        while (!_disposed)
        {
            var handle = _handle;
            if (handle == IntPtr.Zero) return;
            var ev = MpvNative.WaitEvent(handle, -1);
            if (ev == null) continue;
            switch (ev->EventId)
            {
                case MpvNative.EventShutdown:
                    return;
                case MpvNative.EventCommandReply:
                    if (ev->ReplyUserdata == 0) break;
                    TaskCompletionSource<long?>? reply;
                    lock (_requests)
                    {
                        if (_requests.Remove(ev->ReplyUserdata, out reply) == false) reply = null;
                    }
                    if (reply == null) break;
                    long? entry = ev->Error < 0 || ev->Data == IntPtr.Zero
                        ? null
                        : MpvNative.MapInt64(((MpvNative.EventCommand*)ev->Data)->Result, "playlist_entry_id");
                    Post(() => reply.TrySetResult(entry));
                    break;
                case MpvNative.EventStartFile:
                    var started = ev->Data == IntPtr.Zero ? 0L : *(long*)ev->Data;
                    Post(() => StartFile?.Invoke(started));
                    break;
                case MpvNative.EventFileLoaded:
                    Post(() => FileLoaded?.Invoke());
                    break;
                case MpvNative.EventPlaybackRestart:
                    Post(() => PlaybackRestart?.Invoke());
                    break;
                case MpvNative.EventVideoReconfig:
                    Post(() => VideoReconfig?.Invoke());
                    break;
                case MpvNative.EventEndFile:
                    var end = *(MpvNative.EndFileEvent*)ev->Data;
                    var info = new EndFileInfo(end.Reason, end.Error, end.PlaylistEntryId);
                    Post(() => EndFile?.Invoke(info));
                    break;
                case MpvNative.EventPropertyChange:
                    var property = (MpvNative.EventProperty*)ev->Data;
                    string? name;
                    lock (_observed) _observed.TryGetValue(ev->ReplyUserdata, out name);
                    if (name == null) break;
                    var value = ReadValue(property->Format, property->Data);
                    Post(() => PropertyChanged?.Invoke(name, value));
                    break;
            }
        }
    }

    private static object? ReadValue(int format, IntPtr data)
    {
        if (data == IntPtr.Zero) return null;
        return format switch
        {
            MpvNative.FormatFlag => *(int*)data != 0,
            MpvNative.FormatInt64 => *(long*)data,
            MpvNative.FormatDouble => *(double*)data,
            MpvNative.FormatString => MpvNative.Utf8(*(IntPtr*)data),
            _ => null,
        };
    }

    private void Post(Action action)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed) action();
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var handle = _handle;
        if (handle == IntPtr.Zero) return;
        // A thread dos acontecimentos tem de sair do mpv_wait_event antes de o mpv ser destruído.
        MpvNative.Wakeup(handle);
        var stopped = Thread.CurrentThread == _events || _events.Join(TimeSpan.FromSeconds(2));
        _handle = IntPtr.Zero;
        lock (_requests)
        {
            foreach (var reply in _requests.Values) reply.TrySetResult(null);
            _requests.Clear();
        }
        // Se a thread ainda estiver dentro do mpv, destruí-lo faria a app ir abaixo: a app está a fechar e o
        // Windows liberta tudo na mesma.
        if (!stopped) return;
        // Espera que o mpv feche a janela e o áudio.
        MpvNative.TerminateDestroy(handle);
    }
}
