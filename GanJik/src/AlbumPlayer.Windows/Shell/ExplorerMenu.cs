using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows.Shell;

/// <summary>One line of File Explorer's menu, read out of the menu Windows built. A line with no words and nothing
/// under it is a divider.</summary>
public sealed record ShellMenuRow(string Label, int Id, string Verb, bool Enabled, bool Checked, IReadOnlyList<ShellMenuRow>? Under) {
    public bool IsDivider => Label.Length == 0 && Under == null;
}

[GeneratedComInterface]
[Guid("b63ea76d-1f85-456f-a19c-48159efa858b")]
public partial interface IShellItemArray {
    [PreserveSig] int BindToHandler(nint bindContext, in Guid handler, in Guid riid, out nint result);
    [PreserveSig] int GetPropertyStore(int flags, in Guid riid, out nint store);
    [PreserveSig] int GetPropertyDescriptionList(nint key, in Guid riid, out nint list);
    [PreserveSig] int GetAttributes(int flags, uint mask, out uint attributes);
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetItemAt(uint index, out nint item);
    [PreserveSig] int EnumItems(out nint items);
}

/// <summary>
/// The very menu Windows gives File Explorer for some files, for one folder, or for the empty space of a folder
/// (Open with, Send to, Properties and whatever other programs add), built without being shown. GanJik shows its
/// lines inside its own menu and hands a clicked line back for Windows to carry out.
///
/// Other programs hook into this menu and answer at their own pace (one to two seconds were measured), so all of
/// it lives on a thread of its own, of the kind the shell asks for; the screen thread never waits for it. The
/// thread stays for as long as the menu is open, and after a line was clicked for as long as what it opened
/// (a Properties window, say) is up.
/// </summary>
public sealed unsafe partial class ExplorerMenu {
    const int FirstId = 0x1000, LastId = 0x7FFF;
    const uint MIIM_STATE = 1, MIIM_ID = 2, MIIM_SUBMENU = 4, MIIM_STRING = 0x40, MIIM_FTYPE = 0x100;
    const uint MFT_SEPARATOR = 0x800, MFS_DISABLED = 3, MFS_CHECKED = 8;
    const uint WM_INITMENUPOPUP = 0x117, GCS_VERBW = 4;
    const uint CMF_NORMAL = 0, CMF_EXPLORE = 4, CMF_EXTENDEDVERBS = 0x100;

    [StructLayout(LayoutKind.Sequential)]
    struct ItemInfo {
        public uint Size, Mask, Type, State, Id;
        public nint SubMenu, Checked, Unchecked, Data, Text;
        public uint Count;
        public nint Bitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct InvokeInfo {
        public uint Size, Mask;
        public nint Window, Verb, Parameters, Directory;
        public int Show;
        public uint HotKey;
        public nint Icon, Title, VerbW, ParametersW, DirectoryW, TitleW;
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Message { public nint Window; public uint Id; public nint WParam, LParam; public uint Time; public int X, Y; public uint Extra; }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, nint bindContext, out nint pidl, uint attributesIn, out uint attributesOut);
    [LibraryImport("shell32.dll")] private static partial int SHCreateShellItemArrayFromIDLists(uint count, nint* pidls, out nint array);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid riid, out nint item);
    [LibraryImport("ole32.dll")] private static partial void CoTaskMemFree(nint memory);
    [LibraryImport("ole32.dll")] private static partial int OleInitialize(nint reserved);
    [LibraryImport("ole32.dll")] private static partial void OleUninitialize();
    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll")] private static partial int GetMenuItemCount(nint menu);
    [LibraryImport("user32.dll", EntryPoint = "GetMenuItemInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMenuItemInfo(nint menu, uint item, [MarshalAs(UnmanagedType.Bool)] bool byPosition, ref ItemInfo info);
    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool TranslateMessage(in Message message);
    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")] private static partial nint DispatchMessage(in Message message);
    [LibraryImport("user32.dll")] private static partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint milliseconds, uint wakeMask, uint flags);

    static readonly StrategyBasedComWrappers Wrappers = new();
    static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    static readonly Guid IidContextMenu = new("000214e4-0000-0000-c000-000000000046");
    static readonly Guid BhidSfUiObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
    static readonly Guid BhidSfViewObject = new("3981e226-f559-11d3-8e3a-00c04f6837d5");

    readonly ConcurrentQueue<Action> asked = new();
    readonly AutoResetEvent wake = new(false);
    readonly nint owner;
    readonly string directory;
    IContextMenu? menu;
    nint handle;
    volatile bool closed, invoked, ended;
    long invokedAt;
    // (A line is handed over, or the menu's thread ends: never both at once, so a line is never handed to a thread that is gone.)
    readonly Lock handing = new();

    ExplorerMenu(nint owner, string directory) { this.owner = owner; this.directory = directory; }

    /// <summary>The lines of the menu, top to bottom.</summary>
    public IReadOnlyList<ShellMenuRow> Rows { get; private set; } = [];

    /// <summary>For the checks: how long Windows and the programs hooked into the menu took to build it.</summary>
    public double BuiltMs { get; private set; }

    /// <summary>
    /// Builds the menu behind. With <paramref name="background"/> it is the menu of that folder's empty space;
    /// otherwise the menu of these files or folders (they must be in one folder). Lines whose command is in
    /// <paramref name="leaveOut"/> ("delete", "rename", "cut", "copy", "paste": GanJik does those itself, so covers
    /// stay with their originals) are left out. The task ends with null when Windows gave no menu.
    /// </summary>
    public static Task<ExplorerMenu?> Open(IReadOnlyList<string> paths, string? background, nint owner, bool extended = false, IReadOnlySet<string>? leaveOut = null) {
        var done = new TaskCompletionSource<ExplorerMenu?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string directory = background ?? (paths.Count > 0 ? PathText.Parent(paths[0]) ?? paths[0] : "");
        var made = new ExplorerMenu(owner, directory);
        var thread = new Thread(() => made.Run(paths, background, extended, leaveOut, done)) { IsBackground = true, Name = "GanJik Explorer menu" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>Has Windows carry out a line of the menu (at this place of the screen, for what it opens there). False:
    /// the line could not be handed over (it is no line of Windows', or the menu was closed and its thread has ended),
    /// and <see cref="AfterInvoked"/> will not come for it.</summary>
    public bool Invoke(ShellMenuRow row, int screenX = 0, int screenY = 0) {
        if (row.Id < FirstId) return false;
        lock (handing) {
            if (ended) return false;
            asked.Enqueue(() => InvokeNow(row.Id - FirstId, screenX, screenY));
        }
        wake.Set();
        return true;
    }

    /// <summary>The menu's thread has ended (or is ending): nothing more is carried out, and what was is over.</summary>
    public bool Ended => ended;

    /// <summary>Called on the menu's own thread when a line was clicked and what it did there is over (a folder deleted,
    /// say, its question and its progress included).</summary>
    public Action? AfterInvoked { get; set; }

    /// <summary>Called on the menu's own thread as soon as Windows has taken a clicked line's command (what it does may go on).</summary>
    public Action? Commanded { get; set; }

    /// <summary>The menu was closed: unless a line was clicked, its thread ends.</summary>
    public void Close() {
        closed = true;
        wake.Set();
    }

    static T Wrap<T>(nint pointer) where T : class {
        try { return (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None); }
        finally { Marshal.Release(pointer); }
    }

    void Run(IReadOnlyList<string> paths, string? background, bool extended, IReadOnlySet<string>? leaveOut, TaskCompletionSource<ExplorerMenu?> done) {
        bool ole = false;
        try {
            ole = OleInitialize(0) >= 0;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Build(paths, background, extended, leaveOut); }
            catch (Exception problem) { ErrorLog.Quiet(problem); Rows = []; }
            BuiltMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (Rows.Count == 0 || menu == null) { done.TrySetResult(null); return; }
            done.TrySetResult(this);
            Pump();
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            done.TrySetResult(null);
        } finally {
            lock (handing) ended = true;
            try {
                if (handle != 0) DestroyMenu(handle);
                ((object?)menu as ComObject)?.FinalRelease();
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            menu = null;
            if (ole) OleUninitialize();
            if (invoked) { try { AfterInvoked?.Invoke(); } catch (Exception quiet) { ErrorLog.Quiet(quiet); } }
        }
    }

    void Build(IReadOnlyList<string> paths, string? background, bool extended, IReadOnlySet<string>? leaveOut) {
        IoGuard.AssertOffUi();
        nint pointer = 0;
        if (background != null) {
            if (SHCreateItemFromParsingName(background, 0, IidShellItem, out nint raw) < 0) return;
            var folder = Wrap<IShellItem>(raw);
            if (folder.BindToHandler(0, BhidSfViewObject, IidContextMenu, out pointer) < 0) return;
        } else {
            var pidls = new List<nint>();
            try {
                foreach (string path in paths)
                    if (SHParseDisplayName(path, 0, out nint pidl, 0, out _) >= 0 && pidl != 0) pidls.Add(pidl);
                if (pidls.Count == 0) return;
                nint[] list = pidls.ToArray();
                nint arrayPointer;
                fixed (nint* first = list) if (SHCreateShellItemArrayFromIDLists((uint)list.Length, first, out arrayPointer) < 0) return;
                var array = Wrap<IShellItemArray>(arrayPointer);
                if (array.BindToHandler(0, BhidSfUiObject, IidContextMenu, out pointer) < 0) return;
            } finally { foreach (nint pidl in pidls) CoTaskMemFree(pidl); }
        }
        if (pointer == 0) return;
        menu = Wrap<IContextMenu>(pointer);
        handle = CreatePopupMenu();
        if (menu.QueryContextMenu(handle, 0, FirstId, LastId, CMF_NORMAL | CMF_EXPLORE | (extended ? CMF_EXTENDEDVERBS : 0)) < 0) return;
        Rows = Tidy(Read(handle, 0, leaveOut));
    }

    List<ShellMenuRow> Read(nint from, int depth, IReadOnlySet<string>? leaveOut) {
        var rows = new List<ShellMenuRow>();
        int count = Math.Min(GetMenuItemCount(from), 200);
        char* text = stackalloc char[512];
        for (int i = 0; i < count; i++) {
            var info = new ItemInfo { Size = (uint)sizeof(ItemInfo), Mask = MIIM_STATE | MIIM_ID | MIIM_SUBMENU | MIIM_FTYPE };
            if (!GetMenuItemInfo(from, (uint)i, true, ref info)) continue;
            if ((info.Type & MFT_SEPARATOR) != 0) { rows.Add(new ShellMenuRow("", -1, "", false, false, null)); continue; }
            var words = new ItemInfo { Size = (uint)sizeof(ItemInfo), Mask = MIIM_STRING, Text = (nint)text, Count = 511 };
            string label = GetMenuItemInfo(from, (uint)i, true, ref words) ? Clean(new string(text, 0, (int)Math.Min(words.Count, 511))) : "";
            // A line a program draws itself, with no words: there is nothing to show for it.
            if (label.Length == 0) continue;
            bool enabled = (info.State & MFS_DISABLED) == 0, marked = (info.State & MFS_CHECKED) != 0;
            if (info.SubMenu != 0) {
                List<ShellMenuRow> under = [];
                if (depth < 3) {
                    // A list such as "Send to" is empty until its owner is told it is about to open.
                    try {
                        if (menu is IContextMenu3 three) three.HandleMenuMsg2(WM_INITMENUPOPUP, info.SubMenu, i, out _);
                        else if (menu is IContextMenu2 two) two.HandleMenuMsg(WM_INITMENUPOPUP, info.SubMenu, i);
                    } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
                    under = Tidy(Read(info.SubMenu, depth + 1, null));
                }
                if (under.Count > 0) rows.Add(new ShellMenuRow(label, -1, "", enabled, marked, under));
                continue;
            }
            int id = (int)info.Id;
            if (id < FirstId || id > LastId) continue;
            string verb = VerbOf(id - FirstId);
            if (leaveOut != null && verb.Length > 0 && leaveOut.Contains(verb)) continue;
            rows.Add(new ShellMenuRow(label, id, verb, enabled, marked, null));
        }
        return rows;
    }

    // "&Open\tCtrl+O" → "Open": the letter marks and the key hints of a Windows menu are not shown.
    static string Clean(string label) {
        int tab = label.IndexOf('\t');
        if (tab >= 0) label = label[..tab];
        var text = new System.Text.StringBuilder(label.Length);
        for (int i = 0; i < label.Length; i++) {
            if (label[i] != '&') { text.Append(label[i]); continue; }
            if (i + 1 < label.Length && label[i + 1] == '&') { text.Append('&'); i++; }
        }
        // "열기(&O)" → "열기": the letter in brackets was only there for the mark.
        string cleaned = text.ToString();
        int open = cleaned.LastIndexOf('(');
        if (open > 0 && cleaned.EndsWith(')') && cleaned.Length - open == 3 && label.Contains("(&", StringComparison.Ordinal)) cleaned = cleaned[..open];
        return cleaned.Trim();
    }

    string VerbOf(int offset) {
        if (menu == null) return "";
        char* name = stackalloc char[260];
        name[0] = '\0';
        try {
            if (menu.GetCommandString((nuint)offset, GCS_VERBW, 0, (nint)name, 259) != 0) return "";
            return new string(name).ToLowerInvariant();
        } catch (Exception) { return ""; }
    }

    // No divider at the very top or bottom, and never two in a row.
    static List<ShellMenuRow> Tidy(List<ShellMenuRow> rows) {
        var tidy = new List<ShellMenuRow>(rows.Count);
        foreach (var row in rows) {
            if (row.IsDivider && (tidy.Count == 0 || tidy[^1].IsDivider)) continue;
            tidy.Add(row);
        }
        while (tidy.Count > 0 && tidy[^1].IsDivider) tidy.RemoveAt(tidy.Count - 1);
        return tidy;
    }

    void InvokeNow(int offset, int x, int y) {
        if (menu == null) return;
        const uint CMIC_MASK_UNICODE = 0x4000, CMIC_MASK_PTINVOKE = 0x20000000, CMIC_MASK_ASYNCOK = 0x00100000;
        nint ansi = Marshal.StringToHGlobalAnsi(directory), wide = Marshal.StringToHGlobalUni(directory);
        try {
            var info = new InvokeInfo {
                Size = (uint)sizeof(InvokeInfo), Mask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE | CMIC_MASK_ASYNCOK, Window = owner,
                Verb = offset, VerbW = offset, Directory = directory.Length > 0 ? ansi : 0, DirectoryW = directory.Length > 0 ? wide : 0,
                Show = 1, X = x, Y = y,
            };
            invoked = true;
            invokedAt = Environment.TickCount64;
            int result = menu.InvokeCommand((nint)(&info));
            if (result < 0 && result != unchecked((int)0x800704C7)) ErrorLog.Note("Explorer menu", "the command failed: 0x" + result.ToString("X8"));
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { Marshal.FreeHGlobal(ansi); Marshal.FreeHGlobal(wide); }
        try { Commanded?.Invoke(); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    [ThreadStatic] static bool sawWindow;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static int SeeWindow(nint window, nint param) {
        if (!Native.IsWindowVisible(window)) return 1;
        sawWindow = true;
        return 0;
    }

    static bool ThreadShowsWindows() {
        sawWindow = false;
        Native.EnumThreadWindows(Native.GetCurrentThreadId(), &SeeWindow, 0);
        return sawWindow;
    }

    // Messages are handled for as long as the menu is open; after a line was clicked, for as long as what it
    // opened on this thread is on screen (three seconds at least, ten minutes at most).
    void Pump() {
        nint waitOn = wake.SafeWaitHandle.DangerousGetHandle();
        while (true) {
            while (PeekMessage(out var message, 0, 0, 0, 1)) {
                TranslateMessage(message);
                DispatchMessage(message);
            }
            while (asked.TryDequeue(out var work)) {
                try { work(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
            }
            if (invoked) {
                long since = Environment.TickCount64 - invokedAt;
                if (since > 600000 || since > 3000 && !ThreadShowsWindows()) return;
            } else if (closed) {
                // (A click handed over just before the menu closed is still carried out.)
                lock (handing) { if (asked.IsEmpty) { ended = true; return; } }
            }
            MsgWaitForMultipleObjectsEx(1, &waitOn, invoked ? 500u : 2000u, 0x04FF /* everything */, 0x0004 /* input already seen counts */);
        }
    }
}
