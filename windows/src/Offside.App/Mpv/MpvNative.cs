using System.Runtime.InteropServices;

namespace Offside.App.Mpv;

/// <summary>A API C do libmpv (client.h e stream_cb.h), só o que a app usa.</summary>
internal static unsafe partial class MpvNative
{
    private const string Lib = "libmpv-2.dll";

    public const int FormatNone = 0;
    public const int FormatString = 1;
    public const int FormatFlag = 3;
    public const int FormatInt64 = 4;
    public const int FormatDouble = 5;
    public const int FormatNode = 6;
    public const int FormatNodeArray = 7;
    public const int FormatNodeMap = 8;

    public const int EventShutdown = 1;
    public const int EventCommandReply = 5;
    public const int EventStartFile = 6;
    public const int EventEndFile = 7;
    public const int EventFileLoaded = 8;
    public const int EventVideoReconfig = 17;
    public const int EventAudioReconfig = 18;
    public const int EventSeek = 20;
    public const int EventPlaybackRestart = 21;
    public const int EventPropertyChange = 22;

    public const int EndFileEof = 0;
    public const int EndFileStop = 2;
    public const int EndFileQuit = 3;
    public const int EndFileError = 4;

    public const int ErrorUninitialized = -3;
    public const int ErrorLoadingFailed = -13;
    public const int ErrorUnsupported = -18;
    public const int ErrorUnknownFormat = -17;

    [StructLayout(LayoutKind.Sequential)]
    public struct Event
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserdata;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty
    {
        public IntPtr Name;
        public int Format;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EndFileEvent
    {
        public int Reason;
        public int Error;
        public long PlaylistEntryId;
        public long PlaylistInsertId;
        public int PlaylistInsertNumEntries;
    }

    /// <summary>mpv_stream_cb_info: as funções de um stream servido pela app.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct StreamCbInfo
    {
        public IntPtr Cookie;
        public delegate* unmanaged[Cdecl]<IntPtr, byte*, ulong, long> Read;
        public delegate* unmanaged[Cdecl]<IntPtr, long, long> Seek;
        public delegate* unmanaged[Cdecl]<IntPtr, long> Size;
        public delegate* unmanaged[Cdecl]<IntPtr, void> Close;
        public delegate* unmanaged[Cdecl]<IntPtr, void> Cancel;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct Node
    {
        [FieldOffset(0)] public IntPtr String;
        [FieldOffset(0)] public int Flag;
        [FieldOffset(0)] public long Int64;
        [FieldOffset(0)] public double Double;
        [FieldOffset(0)] public NodeList* List;
        [FieldOffset(8)] public int Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NodeList
    {
        public int Num;
        public Node* Values;
        public IntPtr* Keys;
    }

    /// <summary>mpv_event_command: o resultado de um comando assíncrono.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct EventCommand
    {
        public Node Result;
    }

    /// <summary>Um inteiro de um mapa, como o <c>playlist_entry_id</c> que o loadfile devolve.</summary>
    public static long? MapInt64(in Node node, string key)
    {
        if (node.Format != FormatNodeMap || node.List == null) return null;
        var list = node.List;
        for (var i = 0; i < list->Num; i++)
        {
            if (Utf8(list->Keys[i]) == key && list->Values[i].Format == FormatInt64) return list->Values[i].Int64;
        }
        return null;
    }

    [LibraryImport(Lib, EntryPoint = "mpv_client_api_version")]
    public static partial ulong ClientApiVersion();

    [LibraryImport(Lib, EntryPoint = "mpv_create")]
    public static partial IntPtr Create();

    [LibraryImport(Lib, EntryPoint = "mpv_initialize")]
    public static partial int Initialize(IntPtr handle);

    [LibraryImport(Lib, EntryPoint = "mpv_terminate_destroy")]
    public static partial void TerminateDestroy(IntPtr handle);

    [LibraryImport(Lib, EntryPoint = "mpv_set_option_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetOptionString(IntPtr handle, string name, string value);

    [LibraryImport(Lib, EntryPoint = "mpv_set_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetPropertyString(IntPtr handle, string name, string value);

    [LibraryImport(Lib, EntryPoint = "mpv_set_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetProperty(IntPtr handle, string name, int format, void* data);

    [LibraryImport(Lib, EntryPoint = "mpv_get_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int GetProperty(IntPtr handle, string name, int format, void* data);

    [LibraryImport(Lib, EntryPoint = "mpv_get_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr GetPropertyString(IntPtr handle, string name);

    [LibraryImport(Lib, EntryPoint = "mpv_observe_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ObserveProperty(IntPtr handle, ulong userdata, string name, int format);

    [LibraryImport(Lib, EntryPoint = "mpv_command")]
    public static partial int Command(IntPtr handle, IntPtr* args);

    [LibraryImport(Lib, EntryPoint = "mpv_command_async")]
    public static partial int CommandAsync(IntPtr handle, ulong userdata, IntPtr* args);

    [LibraryImport(Lib, EntryPoint = "mpv_wait_event")]
    public static partial Event* WaitEvent(IntPtr handle, double timeout);

    [LibraryImport(Lib, EntryPoint = "mpv_wakeup")]
    public static partial void Wakeup(IntPtr handle);

    [LibraryImport(Lib, EntryPoint = "mpv_free")]
    public static partial void Free(IntPtr data);

    [LibraryImport(Lib, EntryPoint = "mpv_stream_cb_add_ro", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int StreamCbAddRo(
        IntPtr handle,
        string protocol,
        IntPtr userData,
        delegate* unmanaged[Cdecl]<IntPtr, byte*, StreamCbInfo*, int> open);

    /// <summary>Um char* do mpv para string, sem o libertar.</summary>
    public static string? Utf8(IntPtr text) => text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(text);
}
