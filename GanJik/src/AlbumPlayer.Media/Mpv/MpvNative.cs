using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

/// <summary>
/// libmpv's own functions (the official LGPL build of mpv v0.42.0, client API 2.6), declared the way that also
/// works compiled ahead of time. Only <see cref="MpvSession"/> and the players built on it call these, and only
/// from their own worker threads: every one of them may wait for mpv's core.
/// </summary>
internal static unsafe partial class MpvNative {
    const string Dll = "libmpv-2.dll";

    public const int FormatNone = 0, FormatString = 1, FormatFlag = 3, FormatInt64 = 4, FormatDouble = 5,
        FormatNode = 6, FormatNodeArray = 7, FormatNodeMap = 8, FormatByteArray = 9;

    public const int EventNone = 0, EventShutdown = 1, EventLog = 2, EventGetPropertyReply = 3, EventSetPropertyReply = 4,
        EventCommandReply = 5, EventStart = 6, EventEnd = 7, EventFileLoaded = 8, EventIdle = 11, EventMessage = 16,
        EventVideoReconfig = 17, EventAudioReconfig = 18, EventSeek = 20, EventPlaybackRestart = 21, EventPropertyChange = 22,
        EventQueueOverflow = 24;

    public const int EndReasonEof = 0, EndReasonStop = 2, EndReasonQuit = 3, EndReasonError = 4, EndReasonRedirect = 5;

    [StructLayout(LayoutKind.Sequential)]
    public struct Event { public int Id; public int Error; public ulong ReplyUserdata; public void* Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty { public byte* Name; public int Format; public void* Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventStartFile { public long PlaylistEntryId; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventEndFile { public int Reason; public int Error; public long PlaylistEntryId; public long PlaylistInsertId; public int PlaylistInsertCount; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventClientMessage { public int Count; public byte** Args; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventLogMessage { public byte* Prefix; public byte* Level; public byte* Text; public int LogLevel; }

    /// <summary>mpv_node: a union of 8 bytes, then the format.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct Node {
        [FieldOffset(0)] public byte* String;
        [FieldOffset(0)] public int Flag;
        [FieldOffset(0)] public long Int64;
        [FieldOffset(0)] public double Double;
        [FieldOffset(0)] public NodeList* List;
        [FieldOffset(0)] public ByteArray* Bytes;
        [FieldOffset(8)] public int Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NodeList { public int Count; public Node* Values; public byte** Keys; }

    [StructLayout(LayoutKind.Sequential)]
    public struct ByteArray { public void* Data; public nuint Size; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RenderParam { public int Type; public void* Data; }

    public const int RenderApiType = 1, RenderBlockForTargetTime = 12, RenderSkipRendering = 13,
        RenderSwSize = 17, RenderSwFormat = 18, RenderSwStride = 19, RenderSwPointer = 20;
    public const ulong RenderUpdateFrame = 1;
    public const int RenderNextFrameInfo = 11;
    /// <summary>What the scene that waits in the renderer is: there is one; one that was shown already is only drawn again.</summary>
    public const ulong FramePresent = 1, FrameRedraw = 2, FrameRepeat = 4;
    [StructLayout(LayoutKind.Sequential)]
    public struct RenderFrameInfo { public ulong Flags; public long TargetTime; }

    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial nint mpv_create();
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_initialize(nint ctx);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial void mpv_terminate_destroy(nint ctx);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial byte* mpv_error_string(int error);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial void mpv_free(void* data);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial void mpv_free_node_contents(Node* node);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_set_option_string(nint ctx, byte* name, byte* value);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_command(nint ctx, byte** args);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_command_ret(nint ctx, byte** args, Node* result);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_command_async(nint ctx, ulong reply, byte** args);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_set_property_string(nint ctx, byte* name, byte* value);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_set_property_async(nint ctx, ulong reply, byte* name, int format, void* data);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_get_property(nint ctx, byte* name, int format, void* data);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_get_property_async(nint ctx, ulong reply, byte* name, int format);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_observe_property(nint ctx, ulong reply, byte* name, int format);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_request_log_messages(nint ctx, byte* level);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial Event* mpv_wait_event(nint ctx, double timeout);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial void mpv_wakeup(nint ctx);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void mpv_set_wakeup_callback(nint ctx, delegate* unmanaged[Cdecl]<void*, void> callback, void* data);

    // An address of our own ("ganjik://...") that mpv reads through the program (libmpv/stream_cb.h).
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int mpv_stream_cb_add_ro(nint ctx, byte* protocol, void* user, delegate* unmanaged[Cdecl]<void*, byte*, MovingPicture.StreamInfo*, int> open);

    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_render_context_create(out nint result, nint ctx, RenderParam* parameters);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial ulong mpv_render_context_update(nint render);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_render_context_render(nint render, RenderParam* parameters);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial void mpv_render_context_free(nint render);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] public static partial int mpv_render_context_get_info(nint render, RenderParam parameter);
    [LibraryImport(Dll)] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void mpv_render_context_set_update_callback(nint render, delegate* unmanaged[Cdecl]<void*, void> callback, void* data);

    // ----- text in and out (mpv speaks UTF-8) -----

    public static string Text(byte* utf8) => utf8 == null ? "" : Marshal.PtrToStringUTF8((nint)utf8) ?? "";

    public static string ErrorText(int code) => code >= 0 ? "" : Text(mpv_error_string(code));

    /// <summary>A block of native memory holding strings for one call; freed when disposed.</summary>
    public ref struct Strings {
        nint[] blocks;
        int count;

        public byte* Add(string text) {
            int size = Encoding.UTF8.GetByteCount(text);
            byte* block = (byte*)NativeMemory.Alloc((nuint)size + 1);
            fixed (char* chars = text) Encoding.UTF8.GetBytes(chars, text.Length, block, size);
            block[size] = 0;
            Keep(block);
            return block;
        }

        /// <summary>A null-ended list of strings, as mpv_command wants it.</summary>
        public byte** List(ReadOnlySpan<string> texts) {
            byte** list = (byte**)NativeMemory.Alloc((nuint)(texts.Length + 1) * (nuint)sizeof(byte*));
            Keep(list);
            for (int i = 0; i < texts.Length; i++) list[i] = Add(texts[i]);
            list[texts.Length] = null;
            return list;
        }

        void Keep(void* block) {
            blocks ??= new nint[8];
            if (count == blocks.Length) Array.Resize(ref blocks, count * 2);
            blocks[count++] = (nint)block;
        }

        public void Dispose() {
            for (int i = 0; i < count; i++) NativeMemory.Free((void*)blocks[i]);
            count = 0;
        }
    }

    /// <summary>
    /// Copies an mpv node into plain values: string, bool, long, double, byte[], List&lt;object?&gt; or
    /// Dictionary&lt;string, object?&gt;. mpv's memory is not kept: it is only valid until the next event is read.
    /// </summary>
    public static object? Value(Node* node) {
        if (node == null) return null;
        switch (node->Format) {
            case FormatString: return Text(node->String);
            case FormatFlag: return node->Flag != 0;
            case FormatInt64: return node->Int64;
            case FormatDouble: return node->Double;
            case FormatByteArray: {
                var bytes = node->Bytes;
                if (bytes == null || bytes->Data == null) return Array.Empty<byte>();
                var copy = GC.AllocateUninitializedArray<byte>(checked((int)bytes->Size));
                new ReadOnlySpan<byte>(bytes->Data, copy.Length).CopyTo(copy);
                return copy;
            }
            case FormatNodeArray: {
                var list = node->List;
                var values = new List<object?>(list == null ? 0 : list->Count);
                for (int i = 0; list != null && i < list->Count; i++) values.Add(Value(&list->Values[i]));
                return values;
            }
            case FormatNodeMap: {
                var list = node->List;
                var map = new Dictionary<string, object?>(list == null ? 0 : list->Count, StringComparer.Ordinal);
                for (int i = 0; list != null && i < list->Count; i++) map[Text(list->Keys[i])] = Value(&list->Values[i]);
                return map;
            }
            default: return null;
        }
    }
}

/// <summary>Where libmpv-2.dll is, and loading it once (125 MB: a moment of disk, so always on a worker).</summary>
public static class MpvLibrary {
    static readonly Lock Gate = new();
    static bool tried, loaded;
    static string where = "";

    /// <summary>Overrides the search (the checks and tests point at the copy kept for development).</summary>
    public static string? PathOverride { get; set; }

    public static bool Loaded { get { lock (Gate) return loaded; } }
    public static string LoadedFrom { get { lock (Gate) return where; } }

    /// <summary>
    /// Loads the library if it is not loaded yet. Beside the program first (where the built app has it); a
    /// development copy is looked for in ".mpv" of the folders above (build.ps1 puts it there).
    /// </summary>
    public static bool EnsureLoaded() {
        lock (Gate) {
            if (tried) return loaded;
            IoGuard.AssertOffUi();
            tried = true;
            foreach (string candidate in Candidates()) {
                if (!File.Exists(candidate)) continue;
                if (NativeLibrary.TryLoad(candidate, out _)) { loaded = true; where = candidate; return true; }
            }
            return false;
        }
    }

    static IEnumerable<string> Candidates() {
        if (!string.IsNullOrEmpty(PathOverride)) yield return PathOverride!;
        string? fromEnvironment = Environment.GetEnvironmentVariable("GANJIK_MPV");
        if (!string.IsNullOrEmpty(fromEnvironment)) yield return fromEnvironment!;
        yield return Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll");
        for (string? folder = AppContext.BaseDirectory; folder != null; folder = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar)))
            yield return Path.Combine(folder, ".mpv", "libmpv-2.dll");
    }
}
