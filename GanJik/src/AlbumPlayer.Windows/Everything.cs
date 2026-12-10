using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>What Everything was told to read, from its own settings file. Null means it was not found, and then
/// Everything is not trusted.</summary>
public sealed class EverythingSettings {
    bool excludeHidden, excludeSystem, filesFiltered;
    public List<string> ExcludedFolders { get; } = new();

    /// <summary>Can Everything give the whole answer for what we want to look through?</summary>
    public bool Usable(bool wantHidden, bool skipSystem) {
        if (filesFiltered) return false;
        if (wantHidden && excludeHidden) return false;
        if (!skipSystem && excludeSystem) return false;
        return true;
    }

    public static EverythingSettings? Read() {
        IoGuard.AssertOffUi();
        try {
            string? program = null;
            foreach (var top in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }) {
                string p = Path.Combine(Environment.GetFolderPath(top), "Everything", "Everything.ini");
                if (File.Exists(p)) { program = p; break; }
            }
            string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Everything", "Everything.ini");
            // app_data=1 in the program's file means the real settings live in AppData.
            bool inProgram = program != null && Values(program).TryGetValue("app_data", out string? appData) && appData == "0";
            string? path = inProgram ? program : File.Exists(roaming) ? roaming : program;
            if (path == null) return null;
            return Parse(Values(path));
        } catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(quiet);
            return null;
        }
    }

    /// <summary>The settings from the lines of Everything.ini ("name=value").</summary>
    public static EverythingSettings Parse(IReadOnlyDictionary<string, string> v) {
        var s = new EverythingSettings();
        string Get(string key) => v.TryGetValue(key, out string? x) ? x : "";
        bool listOn = Get("exclude_list_enabled") != "0";
        s.excludeHidden = Get("exclude_hidden_files_and_folders") == "1";
        s.excludeSystem = Get("exclude_system_files_and_folders") == "1";
        if (listOn) {
            s.filesFiltered = Get("include_only_files") != "" || Get("exclude_files") != "" || Get("include_only_folders") != "";
            foreach (string f in List(Get("exclude_folders"))) {
                // A pattern can't be read the plain way: then Everything isn't trusted at all.
                if (f.IndexOfAny(['*', '?']) >= 0 || f.StartsWith("regex:", StringComparison.OrdinalIgnoreCase)) { s.filesFiltered = true; continue; }
                s.ExcludedFolders.Add(PathText.TrimEnd(f));
            }
        }
        return s;
    }

    static Dictionary<string, string> Values(string path) {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadAllLines(path)) {
            int eq = line.IndexOf('=');
            if (eq > 0) d[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return d;
    }

    /// <summary>"a","b" or a,b: Everything's list form.</summary>
    public static IEnumerable<string> List(string value) {
        var items = new List<string>();
        var now = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            if (c == '"') { quoted = !quoted; continue; }
            // Inside quotes a backslash is written twice ("C:\\Temp").
            if (quoted && c == '\\' && i + 1 < value.Length && value[i + 1] == '\\') i++;
            if (c == ',' && !quoted) { items.Add(now.ToString()); now.Clear(); continue; }
            now.Append(c);
        }
        items.Add(now.ToString());
        return items.Select(x => x.Trim()).Where(x => x != "");
    }
}

/// <summary>
/// Talks to a running Everything (voidtools) over its documented IPC: a query goes out in WM_COPYDATA, the answer
/// comes back in WM_COPYDATA to a hidden message window of ours. Nothing is installed or shipped: GanJik only asks
/// the Everything already running on this computer. The window lives on the thread that opened it, and the answer
/// is waited for there: a worker thread, never the screen's.
/// </summary>
public sealed unsafe partial class EverythingClient : IDisposable {
    const uint WM_COPYDATA = 0x4A, WM_USER = 0x400, SMTO_ABORTIFHUNG = 2;
    const int IPC_IS_NTFS_DRIVE_INDEXED = 400, IPC_IS_DB_LOADED = 401, COPYDATA_QUERYW = 2;
    const uint ReplyId = 0x474A4B31; // "GJK1"
    const int PageSize = 50000, Overlap = 1000;
    static readonly TimeSpan ReplyWait = TimeSpan.FromSeconds(60);
    const string ClassName = "GanJik.EverythingReply";

    [StructLayout(LayoutKind.Sequential)] struct CopyData { public nint Kind; public int Size; public nint Data; }
    [StructLayout(LayoutKind.Sequential)]
    struct WndClass {
        public uint Style; public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> Proc; public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background; public char* MenuName; public char* ClassName;
    }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public nint Hwnd; public uint Message; public nint WParam, LParam; public uint Time; public int X, Y; }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint FindWindowW(string cls, string? name);
    [LibraryImport("user32.dll")] private static partial nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
    [LibraryImport("user32.dll", SetLastError = true)] private static partial ushort RegisterClassW(WndClass* c);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ChangeWindowMessageFilterEx(nint hwnd, uint msg, uint action, nint info);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PeekMessageW(Msg* msg, nint hwnd, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool TranslateMessage(Msg* msg);
    [LibraryImport("user32.dll")] private static partial nint DispatchMessageW(Msg* msg);
    [LibraryImport("user32.dll")] private static partial uint MsgWaitForMultipleObjects(uint count, nint handles, int all, uint ms, uint wake);
    [LibraryImport("kernel32.dll")] private static partial nint GetModuleHandleW(nint name);

    static readonly Dictionary<nint, EverythingClient> Clients = new();
    static readonly Lock ClassGate = new();
    static bool registered;

    readonly nint everything, window;
    byte[]? reply;

    EverythingClient(nint everything, nint window) { this.everything = everything; this.window = window; }

    /// <summary>Null when Everything isn't running or hasn't finished reading its database.</summary>
    public static EverythingClient? Open() {
        IoGuard.AssertOffUi();
        nint found = FindWindowW("EVERYTHING_TASKBAR_NOTIFICATION", null);
        if (found == 0) found = FindWindowW("EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)", null);
        if (found == 0) return null;
        if (SendMessageTimeoutW(found, WM_USER, IPC_IS_DB_LOADED, 0, SMTO_ABORTIFHUNG, 3000, out nint loaded) == 0 || loaded == 0) return null;
        if (!EnsureClass()) return null;
        nint hwnd = CreateWindowExW(0, ClassName, "", 0, 0, 0, 0, 0, 0, 0, GetModuleHandleW(0), 0);
        if (hwnd == 0) return null;
        // In case Everything runs as administrator: let its answer through.
        ChangeWindowMessageFilterEx(hwnd, WM_COPYDATA, 1, 0);
        var client = new EverythingClient(found, hwnd);
        lock (Clients) Clients[hwnd] = client;
        return client;
    }

    public void Dispose() {
        lock (Clients) Clients.Remove(window);
        DestroyWindow(window);
    }

    /// <summary>Does Everything read this NTFS drive whole (0 = A:, 2 = C: …)?</summary>
    public bool DriveIndexed(int drive) =>
        SendMessageTimeoutW(everything, WM_USER, IPC_IS_NTFS_DRIVE_INDEXED, drive, SMTO_ABORTIFHUNG, 3000, out nint result) != 0 && result != 0;

    /// <summary>Every matching file: its folder and its name, page by page. Pages overlap a little, so a file removed
    /// between two pages never makes the next one skip an item.</summary>
    public void Each(string search, Action<string, string> item, CancellationToken stop) {
        int offset = 0;
        while (true) {
            stop.ThrowIfCancellationRequested();
            int got = QueryRaw(search, offset, PageSize, stop, (path, name, isFolder) => { if (!isFolder) item(path, name); }, out int total);
            if (got == 0 || offset + got >= total) return;
            offset += Math.Max(1, got - Overlap);
        }
    }

    /// <summary>One bounded query returning both files and folders (parent folder, name, isFolder).
    /// Returns the total match count Everything reported.</summary>
    public int Search(string search, int maxResults, Action<string, string, bool> item, CancellationToken stop) {
        if (maxResults <= 0) return 0;
        QueryRaw(search, 0, maxResults, stop, item, out int total);
        return total;
    }

    // One page: sends the query, waits for the answer, reads it. Returns how many items came back.
    int QueryRaw(string search, int offset, int max, CancellationToken stop, Action<string, string, bool> item, out int total) {
        // EVERYTHING_IPC_QUERYW: reply_hwnd, reply_copydata_message, search_flags, offset, max_results, search text.
        byte[] text = Encoding.Unicode.GetBytes(search + "\0");
        byte[] query = new byte[20 + text.Length];
        Put(query, 0, (uint)window); Put(query, 4, ReplyId); Put(query, 8, 0); Put(query, 12, (uint)offset); Put(query, 16, (uint)max);
        Buffer.BlockCopy(text, 0, query, 20, text.Length);
        reply = null;
        fixed (byte* data = query) {
            var cds = new CopyData { Kind = COPYDATA_QUERYW, Size = query.Length, Data = (nint)data };
            stop.ThrowIfCancellationRequested();
            if (SendMessageTimeoutW(everything, WM_COPYDATA, window, (nint)(&cds), SMTO_ABORTIFHUNG, 3000, out nint accepted) == 0 || accepted == 0)
                throw new IOException("Everything did not take the query.");
        }
        // The answer comes as a sent message: it is handled while messages are looked at here.
        var until = DateTime.UtcNow + ReplyWait;
        while (reply == null) {
            stop.ThrowIfCancellationRequested();
            if (DateTime.UtcNow > until) throw new TimeoutException("Everything did not answer.");
            MsgWaitForMultipleObjects(0, 0, 0, 100, 0x4FF);
            Msg msg;
            while (PeekMessageW(&msg, 0, 0, 0, 1)) { TranslateMessage(&msg); DispatchMessageW(&msg); }
        }
        byte[] r = reply;
        reply = null;
        // EVERYTHING_IPC_LISTW: totfolders, totfiles, totitems, numfolders, numfiles, numitems, offset, then items.
        if (r.Length < 28) throw new IOException("Everything's answer is too short.");
        total = (int)Get(r, 8);
        uint count = Get(r, 20);
        // A short or odd answer is not taken as a full one: the plain way reads it instead.
        if (Get(r, 24) != (uint)offset || count > (uint)max || 28L + count * 12L > r.Length) throw new IOException("Everything's answer doesn't fit.");
        for (int i = 0; i < (int)count; i++) {
            int at = 28 + i * 12;
            bool isFolder = (Get(r, at) & 1) != 0;
            string name = Text(r, Get(r, at + 4)), path = Text(r, Get(r, at + 8));
            if (path.Length == 2 && path[1] == ':') path += "\\";
            item(path, name, isFolder);
        }
        return (int)count;
    }

    static void Put(byte[] b, int at, uint v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }
    static uint Get(byte[] b, int at) => (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24));
    static string Text(byte[] b, uint at) {
        if (at < 28 || at >= b.Length || (at & 1) != 0) throw new IOException("Everything's answer doesn't fit.");
        int end = (int)at;
        while (end + 1 < b.Length && (b[end] != 0 || b[end + 1] != 0)) end += 2;
        if (end + 1 >= b.Length) throw new IOException("Everything's answer doesn't fit."); // no end mark
        return Encoding.Unicode.GetString(b, (int)at, end - (int)at);
    }

    static bool EnsureClass() {
        lock (ClassGate) {
            if (registered) return true;
            fixed (char* name = ClassName) {
                var c = new WndClass { Proc = &Receive, Instance = GetModuleHandleW(0), ClassName = name };
                // 1410: the class is there already (another copy of this code registered it).
                if (RegisterClassW(&c) == 0 && Marshal.GetLastPInvokeError() != 1410) return false;
            }
            registered = true;
            return true;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint Receive(nint hwnd, uint msg, nint wParam, nint lParam) {
        if (msg == WM_COPYDATA && lParam != 0) {
            var cd = *(CopyData*)lParam;
            if ((uint)cd.Kind == ReplyId) {
                EverythingClient? client;
                lock (Clients) Clients.TryGetValue(hwnd, out client);
                // Never throws: an exception here would take the whole program down.
                if (client != null && cd.Size > 0 && cd.Size < 512 * 1024 * 1024 && cd.Data != 0) {
                    var copy = new byte[cd.Size];
                    Marshal.Copy(cd.Data, copy, 0, cd.Size);
                    client.reply = copy;
                }
                return 1;
            }
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }
}
