using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows.Shell;

[StructLayout(LayoutKind.Sequential)]
public unsafe struct FORMATETC { public ushort Format; public nint Device; public uint Aspect; public int Index; public uint Medium; }

[StructLayout(LayoutKind.Sequential)]
public struct STGMEDIUM { public uint Medium; public nint Handle; public nint Release; }

[GeneratedComInterface]
[Guid("0000010e-0000-0000-C000-000000000046")]
public unsafe partial interface IOleDataObject {
    [PreserveSig] int GetData(FORMATETC* format, STGMEDIUM* medium);
    [PreserveSig] int GetDataHere(FORMATETC* format, STGMEDIUM* medium);
    [PreserveSig] int QueryGetData(FORMATETC* format);
    [PreserveSig] int GetCanonicalFormatEtc(FORMATETC* formatIn, FORMATETC* formatOut);
    [PreserveSig] int SetData(FORMATETC* format, STGMEDIUM* medium, int release);
    [PreserveSig] int EnumFormatEtc(uint direction, out nint enumerator);
    [PreserveSig] int DAdvise(FORMATETC* format, uint flags, nint sink, out uint connection);
    [PreserveSig] int DUnadvise(uint connection);
    [PreserveSig] int EnumDAdvise(out nint enumerator);
}

[GeneratedComInterface]
[Guid("00000121-0000-0000-C000-000000000046")]
public partial interface IOleDropSource {
    [PreserveSig] int QueryContinueDrag(int escapePressed, uint keyState);
    [PreserveSig] int GiveFeedback(uint effect);
}

/// <summary>
/// Files another program is handed in a drag that are only made once they are needed (thumbnails under their originals'
/// names): the drag begins at once, and they are made behind from the moment the pointer leaves the program's own windows
/// (a folder of the program takes something else, and needs none of them). A program that asks for them before they are
/// there gets them when they are: it waits, and the program's own screen goes on meanwhile. Never an empty list, and never
/// the path of a file that is not whole.
/// </summary>
/// <param name="make">Makes them, on a worker. Nothing, or a failure: <paramref name="otherwise"/> is handed over.</param>
/// <param name="otherwise">What is handed over when they can't be made, and to one of the program's own windows.</param>
public sealed class FilesToCome(Func<CancellationToken, IReadOnlyList<string>> make, IReadOnlyList<string> otherwise) {
    readonly CancellationTokenSource stop = new();
    readonly ManualResetEvent done = new(false);
    volatile IReadOnlyList<string>? files;
    int begun;

    public IReadOnlyList<string> Otherwise => otherwise;
    public bool Begun => Volatile.Read(ref begun) != 0;
    public bool Ready => files != null;
    public ManualResetEvent Done => done;
    /// <summary>Somebody was handed the list.</summary>
    public bool Given { get; internal set; }

    public void Begin() {
        if (Interlocked.Exchange(ref begun, 1) != 0) return;
        Task.Run(() => {
            IReadOnlyList<string> made = [];
            try { made = make(stop.Token); }
            catch (OperationCanceledException) { }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            files = made.Count > 0 ? made : otherwise;
            done.Set();
        });
    }

    /// <summary>The files, once they are there (null before).</summary>
    public IReadOnlyList<string>? Files => files;

    /// <summary>Nobody will ask for them any more: what is not made yet is not made.</summary>
    public void Stop() => stop.Cancel();
}

/// <summary>
/// Dragging files out of the program, to File Explorer, a chat window or another window of GanJik, the way Windows
/// wants it (OLE). What is handed over is a list of paths, built from what is in memory: making it asks no disk
/// anything, so a drag begins at once even when the drive is asleep. The program the files are dropped on reads
/// them when it wants them.
/// </summary>
public static unsafe partial class OleDrag {
    const int S_OK = 0, DV_E_FORMATETC = unchecked((int)0x80040064), OLE_E_ADVISENOTSUPPORTED = unchecked((int)0x80040003),
        DATA_S_SAMEFORMATETC = 0x00040130, E_NOTIMPL = unchecked((int)0x80004001), E_INVALIDARG = unchecked((int)0x80070057);
    const int DRAGDROP_S_DROP = 0x00040100, DRAGDROP_S_CANCEL = 0x00040101, DRAGDROP_S_USEDEFAULTCURSORS = 0x00040102;
    const uint TYMED_HGLOBAL = 1, DVASPECT_CONTENT = 1;
    const ushort CF_HDROP = 15;

    public const uint Copy = 1, Move = 2, Link = 4;

    [LibraryImport("ole32.dll")] private static partial int DoDragDrop(IOleDataObject data, IOleDropSource source, uint allowed, out uint effect);
    [LibraryImport("ole32.dll")] private static partial void ReleaseStgMedium(STGMEDIUM* medium);
    [LibraryImport("shell32.dll")] private static partial int SHCreateStdEnumFmtEtc(uint count, FORMATETC* formats, out nint enumerator);

    /// <summary>The files as Windows hands them between programs. Also keeps what the program they are dragged over
    /// puts on it (File Explorer notes how it draws the drag and what it did with the drop).</summary>
    [GeneratedComClass]
    public sealed partial class FileData : IOleDataObject {
        readonly Dictionary<ushort, byte[]> held = new();
        readonly FilesToCome? coming;
        readonly uint thread = Native.GetCurrentThreadId();

        public FileData(IReadOnlyList<string> paths) { held[CF_HDROP] = FileClipboard.DropList(paths); }
        public FileData(FilesToCome files) { coming = files; held[CF_HDROP] = []; }

        // The list of the files that are made behind. Whoever asks (Windows asks here on the thread of the window, for
        // another program) waits until they are there. Meanwhile this thread goes on with what it is sent and with what is
        // to be drawn, but leaves the mouse and the keyboard to the drag itself, which is waiting further out.
        byte[] ListToCome(FilesToCome files) {
            if (files.Files == null && !files.Begun && OverOwnWindow()) return FileClipboard.DropList(files.Otherwise);
            files.Begin();
            if (files.Files == null) {
                if (Native.GetCurrentThreadId() != thread) files.Done.WaitOne();
                else if (!waiting) {
                    waiting = true;
                    try { WaitDrawing(files.Done); } finally { waiting = false; }
                }
            }
            files.Given = true;
            return FileClipboard.DropList(files.Files ?? files.Otherwise);
        }
        bool waiting;

        static bool Fits(FORMATETC* format) => format != null && (format->Medium & TYMED_HGLOBAL) != 0 && (format->Aspect == DVASPECT_CONTENT || format->Aspect == 0);

        public int GetData(FORMATETC* format, STGMEDIUM* medium) {
            Interlocked.Increment(ref Asked);
            if (format == null || medium == null) return E_INVALIDARG;
            byte[]? bytes;
            lock (held) if (!Fits(format) || !held.TryGetValue(format->Format, out bytes)) return DV_E_FORMATETC;
            if (coming != null && format->Format == CF_HDROP) {
                try { bytes = ListToCome(coming); }
                catch (Exception problem) { ErrorLog.Quiet(problem); bytes = FileClipboard.DropList(coming.Otherwise); }
            }
            nint memory = Native.GlobalAlloc(2 /* movable */, (nuint)Math.Max(1, bytes.Length));
            if (memory == 0) return unchecked((int)0x8007000E);
            nint at = Native.GlobalLock(memory);
            if (at == 0) { Native.GlobalFree(memory); return unchecked((int)0x8007000E); }
            bytes.CopyTo(new Span<byte>((void*)at, bytes.Length));
            Native.GlobalUnlock(memory);
            medium->Medium = TYMED_HGLOBAL;
            medium->Handle = memory;
            medium->Release = 0;
            return S_OK;
        }

        public int GetDataHere(FORMATETC* format, STGMEDIUM* medium) => E_NOTIMPL;

        /// <summary>How many times it was asked what it holds.</summary>
        public int Asked;

        public int QueryGetData(FORMATETC* format) {
            Interlocked.Increment(ref Asked);
            lock (held) return Fits(format) && held.ContainsKey(format->Format) ? S_OK : DV_E_FORMATETC;
        }

        public int GetCanonicalFormatEtc(FORMATETC* formatIn, FORMATETC* formatOut) {
            if (formatOut != null) { if (formatIn != null) *formatOut = *formatIn; formatOut->Device = 0; }
            return DATA_S_SAMEFORMATETC;
        }

        public int SetData(FORMATETC* format, STGMEDIUM* medium, int release) {
            if (format == null || medium == null) return E_INVALIDARG;
            // The list of files itself is never changed from outside.
            if (format->Format == CF_HDROP || medium->Medium != TYMED_HGLOBAL || medium->Handle == 0) return E_NOTIMPL;
            try {
                nuint size = Native.GlobalSize(medium->Handle);
                if (size > 16 * 1024 * 1024) return E_NOTIMPL;
                nint at = Native.GlobalLock(medium->Handle);
                if (at == 0) return E_NOTIMPL;
                byte[] bytes;
                try { bytes = new Span<byte>((void*)at, (int)size).ToArray(); }
                finally { Native.GlobalUnlock(medium->Handle); }
                lock (held) held[format->Format] = bytes;
                if (release != 0) ReleaseStgMedium(medium);
                return S_OK;
            } catch (Exception problem) { ErrorLog.Quiet(problem); return E_NOTIMPL; }
        }

        public int EnumFormatEtc(uint direction, out nint enumerator) {
            Interlocked.Increment(ref Asked);
            enumerator = 0;
            if (direction != 1 /* what can be read */) return E_NOTIMPL;
            ushort[] formats;
            lock (held) formats = held.Keys.ToArray();
            var list = stackalloc FORMATETC[formats.Length];
            for (int i = 0; i < formats.Length; i++) list[i] = new FORMATETC { Format = formats[i], Aspect = DVASPECT_CONTENT, Index = -1, Medium = TYMED_HGLOBAL };
            return SHCreateStdEnumFmtEtc((uint)formats.Length, list, out enumerator);
        }

        public int DAdvise(FORMATETC* format, uint flags, nint sink, out uint connection) { connection = 0; return OLE_E_ADVISENOTSUPPORTED; }
        public int DUnadvise(uint connection) => OLE_E_ADVISENOTSUPPORTED;
        public int EnumDAdvise(out nint enumerator) { enumerator = 0; return OLE_E_ADVISENOTSUPPORTED; }
    }

    // Waits for this without keeping the window from drawing: what other threads and programs send here, what was posted
    // and what has to be drawn is handled. Keys and the mouse stay in the queue.
    static void WaitDrawing(ManualResetEvent done) {
        const uint QS_POSTMESSAGE = 8, QS_TIMER = 0x10, QS_PAINT = 0x20, QS_SENDMESSAGE = 0x40, QS_ALLPOSTMESSAGE = 0x100;
        const uint wanted = QS_POSTMESSAGE | QS_TIMER | QS_PAINT | QS_SENDMESSAGE | QS_ALLPOSTMESSAGE;
        nint handle = done.SafeWaitHandle.DangerousGetHandle();
        Msg message;
        while (!done.WaitOne(0)) {
            MsgWaitForMultipleObjectsEx(1, &handle, 0xFFFFFFFF, wanted, 0);
            while (!done.WaitOne(0) && PeekMessage(&message, 0, 0, 0, 1 /* PM_REMOVE */ | (QS_POSTMESSAGE | QS_TIMER | QS_PAINT | QS_SENDMESSAGE) << 16) != 0) {
                if (message.Id == 0x12 /* WM_QUIT */) { PostQuitMessage((int)message.WParam); return; }
                DispatchMessage(&message);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct Msg { public nint Window; public uint Id; public nint WParam, LParam; public uint Time; public int X, Y; }
    [LibraryImport("user32.dll")] private static partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint milliseconds, uint wake, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")] private static partial int PeekMessage(Msg* message, nint window, uint first, uint last, uint remove);
    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")] private static partial nint DispatchMessage(Msg* message);
    [LibraryImport("user32.dll")] private static partial void PostQuitMessage(int code);
    [LibraryImport("user32.dll")] private static partial int GetCursorPos(Native.POINT* point);

    // Is the pointer over a window of this program right now?
    static bool OverOwnWindow() {
        Native.POINT point;
        if (GetCursorPos(&point) == 0) return false;
        nint window = Native.WindowFromPoint(point);
        return window != 0 && Native.GetWindowThreadProcessId(window, out uint process) != 0 && process == (uint)Environment.ProcessId;
    }

    [GeneratedComClass]
    public sealed partial class Source(FilesToCome? coming = null) : IOleDropSource {
        public int QueryContinueDrag(int escapePressed, uint keyState) {
            // The pointer has left the program's own windows: what another program would be handed is made from now on.
            if (coming is { Begun: false } && !OverOwnWindow()) coming.Begin();
            return escapePressed != 0 ? DRAGDROP_S_CANCEL : (keyState & 0x13 /* a mouse button */) == 0 ? DRAGDROP_S_DROP : S_OK;
        }
        public int GiveFeedback(uint effect) => DRAGDROP_S_USEDEFAULTCURSORS;
    }

    /// <summary>
    /// Drags these files until they are let go. Must be called on the thread that owns the window (Windows runs the
    /// drag there, handling messages meanwhile), while the mouse button is down. Returns what the place they were
    /// dropped on did (<see cref="Copy"/>, <see cref="Link"/> …), 0 when nothing took them or the drag was given up.
    /// </summary>
    public static uint Run(IReadOnlyList<string> paths, uint allowed) {
        if (paths.Count == 0) return 0;
        var data = new FileData(paths);
        int result = DoDragDrop(data, new Source(), allowed, out uint effect);
        GC.KeepAlive(data);
        return result == DRAGDROP_S_DROP ? effect : 0;
    }

    /// <summary>The same with files that are made behind while the drag goes on.</summary>
    public static uint Run(FilesToCome files, uint allowed) {
        var data = new FileData(files);
        int result = DoDragDrop(data, new Source(files), allowed, out uint effect);
        GC.KeepAlive(data);
        if (!files.Given) files.Stop();
        return result == DRAGDROP_S_DROP ? effect : 0;
    }

    [LibraryImport("ole32.dll")] private static partial int OleQueryLinkFromData(IOleDataObject data);
    [LibraryImport("ole32.dll")] private static partial int OleQueryCreateFromData(IOleDataObject data);

    /// <summary>For the checks: has Windows itself ask the object what it holds (the object is handed to Windows the
    /// way a drag hands it over) and returns how many times it was asked.</summary>
    public static int AskedByWindows(FileData data) {
        int before = data.Asked;
        OleQueryLinkFromData(data);
        OleQueryCreateFromData(data);
        return data.Asked - before;
    }

    /// <summary>For the checks: the bytes a program reading the dragged files would get (null: none).</summary>
    public static byte[]? FilesOf(FileData data) {
        var format = new FORMATETC { Format = CF_HDROP, Aspect = DVASPECT_CONTENT, Index = -1, Medium = TYMED_HGLOBAL };
        var medium = new STGMEDIUM();
        int asked = data.Asked;
        int got = data.GetData(&format, &medium);
        data.Asked = asked;
        if (got != 0) return null;
        try {
            nint at = Native.GlobalLock(medium.Handle);
            var bytes = new Span<byte>((void*)at, (int)Native.GlobalSize(medium.Handle)).ToArray();
            Native.GlobalUnlock(medium.Handle);
            return bytes;
        } finally { Native.GlobalFree(medium.Handle); }
    }
}
