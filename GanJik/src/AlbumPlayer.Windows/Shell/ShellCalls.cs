using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows.Shell;

/// <summary>Runs shell work on a thread of its own kind (single-threaded apartment), which the Windows shell asks
/// for, and never on the screen thread: other programs' shell extensions answer at their own pace.</summary>
public static class StaWorker {
    public static Task<T> Run<T>(Func<T> work, string name = "GanJik shell") {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => {
            try { done.TrySetResult(work()); } catch (Exception problem) { done.TrySetException(problem); }
        }) { IsBackground = true, Name = name };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}

/// <summary>
/// The first, small versions of the shell calls later steps build on: a thumbnail, File Explorer's menu, the
/// folders under "This PC", deleting through Windows with our own progress listener, the Windows Search index
/// and the share window. Step 1 uses them to find out whether each works compiled ahead of time.
/// </summary>
public static unsafe partial class ShellCalls {
    static readonly StrategyBasedComWrappers Wrappers = new();

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid riid, out nint item);
    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid riid, out nint instance);
    [LibraryImport("ole32.dll")] private static partial void CoTaskMemFree(nint memory);
    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll")] private static partial int GetMenuItemCount(nint menu);
    [LibraryImport("user32.dll")] private static partial nint GetSubMenu(nint menu, int position);
    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")] private static partial int GetObject(nint item, int size, void* into);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint item);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string text, uint length, out nint hstring);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint hstring);
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint classId, in Guid iid, out nint factory);

    static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    static readonly Guid IidImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
    static readonly Guid IidEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");
    static readonly Guid IidContextMenu = new("000214e4-0000-0000-c000-000000000046");
    static readonly Guid BhidSfUiObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
    static readonly Guid BhidEnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    const uint CLSCTX_INPROC_SERVER = 1, CLSCTX_LOCAL_SERVER = 4;

    static T Wrap<T>(nint pointer) where T : class {
        try { return (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None); }
        finally { Marshal.Release(pointer); }
    }

    static void Ok(int hr, string what) {
        if (hr < 0) throw new COMException(what + " failed", hr);
    }

    static T Item<T>(string parsingName, in Guid iid) where T : class {
        Ok(SHCreateItemFromParsingName(parsingName, 0, iid, out nint pointer), "Opening " + Path.GetFileName(parsingName));
        return Wrap<T>(pointer);
    }

    /// <summary>The picture File Explorer shows for a file, at most this many pixels on a side. Returns its size.</summary>
    public static (int Width, int Height) Thumbnail(string path, int side) {
        IoGuard.AssertOffUi();
        var factory = Item<IShellItemImageFactory>(path, IidImageFactory);
        const uint SIIGBF_BIGGERSIZEOK = 1, SIIGBF_THUMBNAILONLY = 8;
        Ok(factory.GetImage(new SIZE { Width = side, Height = side }, SIIGBF_BIGGERSIZEOK | SIIGBF_THUMBNAILONLY, out nint bitmap), "Thumbnail");
        try {
            int* info = stackalloc int[8];   // BITMAP: type, width, height, …
            return GetObject(bitmap, 32, info) > 0 ? (info[1], info[2]) : (0, 0);
        } finally { DeleteObject(bitmap); }
    }

    /// <summary>
    /// File Explorer's right-click menu for a file, built but not shown: how many rows it has and how many rows its
    /// first non-empty submenu has once Windows was asked to fill it (the way a real menu window asks).
    /// </summary>
    public static (int Rows, int SubmenuRows) ExplorerMenu(string path) {
        IoGuard.AssertOffUi();
        var item = Item<IShellItem>(path, IidShellItem);
        Ok(item.BindToHandler(0, BhidSfUiObject, IidContextMenu, out nint pointer), "Explorer menu");
        var menu = Wrap<IContextMenu>(pointer);
        nint handle = CreatePopupMenu();
        try {
            const uint CMF_NORMAL = 0, WM_INITMENUPOPUP = 0x117;
            Ok(menu.QueryContextMenu(handle, 0, 1, 0x7FFF, CMF_NORMAL), "Filling the Explorer menu");
            int rows = GetMenuItemCount(handle), best = 0;
            for (int i = 0; i < rows; i++) {
                nint sub = GetSubMenu(handle, i);
                if (sub == 0) continue;
                // Submenus such as "Send to" are empty until their owner is told they are about to open.
                if (menu is IContextMenu3 three) three.HandleMenuMsg2(WM_INITMENUPOPUP, sub, i, out _);
                else if (menu is IContextMenu2 two) two.HandleMenuMsg(WM_INITMENUPOPUP, sub, i);
                best = Math.Max(best, GetMenuItemCount(sub));
            }
            return (rows, best);
        } finally { DestroyMenu(handle); }
    }

    /// <summary>Opens a shell folder and gets ready to list it, without listing anything (listing the network can
    /// take many seconds). Throws when the folder can't be opened.</summary>
    public static void OpenFolder(string parsingName) {
        IoGuard.AssertOffUi();
        var folder = Item<IShellItem>(parsingName, IidShellItem);
        Ok(folder.BindToHandler(0, BhidEnumItems, IidEnumShellItems, out nint pointer), "Opening " + parsingName);
        Wrap<IEnumShellItems>(pointer);
    }

    /// <summary>The names of what is inside a shell folder ("shell:MyComputerFolder" is This PC), at most this many.</summary>
    public static List<string> Children(string parsingName, int most) {
        IoGuard.AssertOffUi();
        var folder = Item<IShellItem>(parsingName, IidShellItem);
        Ok(folder.BindToHandler(0, BhidEnumItems, IidEnumShellItems, out nint pointer), "Listing " + parsingName);
        var list = Wrap<IEnumShellItems>(pointer);
        var names = new List<string>();
        while (names.Count < most && list.Next(1, out nint child, out uint fetched) == 0 && fetched == 1) {
            var one = Wrap<IShellItem>(child);
            const uint SIGDN_NORMALDISPLAY = 0;
            if (one.GetDisplayName(SIGDN_NORMALDISPLAY, out nint name) >= 0 && name != 0) {
                names.Add(Marshal.PtrToStringUni(name) ?? "");
                CoTaskMemFree(name);
            }
        }
        return names;
    }

    /// <summary>Our listener for what Windows does to the files: counts what it was told.</summary>
    [GeneratedComClass]
    public sealed partial class OperationListener : IFileOperationProgressSink {
        public int Started, Finished, BeforeDelete, AfterDelete, Progress;
        public int LastResult;
        public int StartOperations() { Started++; return 0; }
        public int FinishOperations(int result) { Finished++; LastResult = result; return 0; }
        public int PreRenameItem(uint flags, nint item, nint newName) => 0;
        public int PostRenameItem(uint flags, nint item, nint newName, int result, nint newItem) => 0;
        public int PreMoveItem(uint flags, nint item, nint destination, nint newName) => 0;
        public int PostMoveItem(uint flags, nint item, nint destination, nint newName, int result, nint newItem) => 0;
        public int PreCopyItem(uint flags, nint item, nint destination, nint newName) => 0;
        public int PostCopyItem(uint flags, nint item, nint destination, nint newName, int result, nint newItem) => 0;
        public int PreDeleteItem(uint flags, nint item) { BeforeDelete++; return 0; }
        public int PostDeleteItem(uint flags, nint item, int result, nint newItem) { AfterDelete++; LastResult = result; return 0; }
        public int PreNewItem(uint flags, nint destination, nint newName) => 0;
        public int PostNewItem(uint flags, nint destination, nint newName, nint templateName, uint attributes, int result, nint newItem) => 0;
        public int UpdateProgress(uint total, uint soFar) { Progress++; return 0; }
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    /// <summary>
    /// Deletes a file for good through Windows' own file operation, with our listener told every step and no window
    /// shown. Step 1 uses it on a file it made itself, to see that an object of ours can be handed to Windows.
    ///
    /// Sending an original to the Recycle Bin is NOT this with one more flag. "Allow undo" only keeps undo
    /// information "if possible": on a drive without a Recycle Bin the same call deletes for good, and with
    /// confirmations off nobody is asked. Step 5 builds that on its own, with the old app's conditions.
    /// </summary>
    public static OperationListener DeleteForGood(string path) {
        IoGuard.AssertOffUi();
        var clsid = new Guid("3ad05575-8857-4850-9277-11b85bdb8e09");
        var iid = new Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8");
        Ok(CoCreateInstance(clsid, 0, CLSCTX_INPROC_SERVER | CLSCTX_LOCAL_SERVER, iid, out nint pointer), "Starting a file operation");
        var operation = Wrap<IFileOperation>(pointer);
        var listener = new OperationListener();
        const uint FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_NOERRORUI = 0x400, FOFX_EARLYFAILURE = 0x00100000;
        Ok(operation.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOFX_EARLYFAILURE), "Setting flags");
        Ok(operation.Advise(listener, out uint cookie), "Listening");
        try {
            var item = Item<IShellItem>(path, IidShellItem);
            Ok(operation.DeleteItem(item, 0), "Queueing the delete");
            Ok(operation.PerformOperations(), "Deleting");
        } finally { operation.Unadvise(cookie); }
        return listener;
    }

    /// <summary>Our listener for sending one file to the Recycle Bin: it lets the delete go on only when Windows
    /// says the file will be recycled, and notes whether it really ended up there.</summary>
    [GeneratedComClass]
    public sealed partial class RecycleListener : IFileOperationProgressSink {
        internal string? PathToCheck;
        internal FileStamp? Expected;
        internal bool Changed;
        public bool Refused, Completed;
        public int Result;
        /// <summary>Where the file is inside the Recycle Bin; "" when Windows did not say.</summary>
        public string RecycledPath = "";
        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, nint item, nint newName) => 0;
        public int PostRenameItem(uint flags, nint item, nint newName, int result, nint newItem) => 0;
        public int PreMoveItem(uint flags, nint item, nint destination, nint newName) => 0;
        public int PostMoveItem(uint flags, nint item, nint destination, nint newName, int result, nint newItem) => 0;
        public int PreCopyItem(uint flags, nint item, nint destination, nint newName) => 0;
        public int PostCopyItem(uint flags, nint item, nint destination, nint newName, int result, nint newItem) => 0;
        public int PreDeleteItem(uint flags, nint item) {
            const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x80;
            if ((flags & TSF_DELETE_RECYCLE_IF_POSSIBLE) != 0) {
                if (Expected == null || PathToCheck != null && FileIdentity.Of(PathToCheck) is { } current && current.Matches(Expected.Value)) return 0;
                Changed = true;
                return unchecked((int)0x80004004);
            }
            // Windows would delete it for good here (no Recycle Bin on this drive): stopped before anything is touched.
            Refused = true;
            return unchecked((int)0x80004004);
        }
        public int PostDeleteItem(uint flags, nint item, int result, nint newItem) {
            Result = result;
            Completed = result >= 0 && newItem != 0;
            if (Completed) {
                try {
                    const uint SIGDN_FILESYSPATH = 0x80058000;
                    var recycled = (IShellItem)Wrappers.GetOrCreateObjectForComInstance(newItem, CreateObjectFlags.None);
                    if (recycled.GetDisplayName(SIGDN_FILESYSPATH, out nint name) >= 0 && name != 0) {
                        RecycledPath = Marshal.PtrToStringUni(name) ?? "";
                        CoTaskMemFree(name);
                    }
                } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            }
            return 0;
        }
        public int PreNewItem(uint flags, nint destination, nint newName) => 0;
        public int PostNewItem(uint flags, nint destination, nint newName, nint templateName, uint attributes, int result, nint newItem) => 0;
        public int UpdateProgress(uint total, uint soFar) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    /// <summary>
    /// Sends one file to the Recycle Bin, with the old app's conditions: no window, nobody asked, and never deleted
    /// for good. Where Windows has no Recycle Bin for the place (some network and removable drives) it throws and
    /// the file stays as it is. Returns where the file is inside the Recycle Bin ("" when Windows did not say).
    /// Windows wants this on a thread of the single-threaded kind (<see cref="StaWorker"/>), never the screen thread.
    /// </summary>
    public static string Recycle(string path, nint owner = 0, FileStamp? expected = null) {
        IoGuard.AssertOffUi();
        if (!File.Exists(path)) throw new FileNotFoundException(FileTexts.NotThere.Now, path);
        var clsid = new Guid("3ad05575-8857-4850-9277-11b85bdb8e09");
        var iid = new Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8");
        Ok(CoCreateInstance(clsid, 0, CLSCTX_INPROC_SERVER | CLSCTX_LOCAL_SERVER, iid, out nint pointer), "Starting a file operation");
        var operation = Wrap<IFileOperation>(pointer);
        var listener = new RecycleListener { PathToCheck = path, Expected = expected };
        const uint FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400,
            FOFX_RECYCLEONDELETE = 0x00080000, FOFX_EARLYFAILURE = 0x00100000, FOFX_ADDUNDORECORD = 0x20000000;
        if (owner != 0) operation.SetOwnerWindow(owner);
        Ok(operation.SetOperationFlags(FOFX_RECYCLEONDELETE | FOF_ALLOWUNDO | FOFX_ADDUNDORECORD | FOFX_EARLYFAILURE | FOF_NOERRORUI | FOF_SILENT | FOF_NOCONFIRMATION), "Setting flags");
        Ok(operation.Advise(listener, out uint cookie), "Listening");
        try {
            var item = Item<IShellItem>(path, IidShellItem);
            Ok(operation.DeleteItem(item, 0), "Queueing the delete");
            int done = operation.PerformOperations();
            if (listener.Changed) throw new IOException(FileTexts.DifferentFile.Now);
            if (listener.Refused) throw new IOException(FileTexts.NoRecycleBinHere.Now);
            if (listener.Result < 0) throw new IOException(FileTexts.RecycleFailed.Now, new COMException("Recycle", listener.Result));
            operation.GetAnyOperationsAborted(out int aborted);
            if (done < 0 || aborted != 0 || !listener.Completed) throw new IOException(FileTexts.RecycleFailed.Now);
        } finally { operation.Unadvise(cookie); }
        return listener.RecycledPath;
    }

    // ----- the Windows Search index -----

    [StructLayout(LayoutKind.Sequential)]
    struct DBBINDING {
        public nuint Ordinal, ValueOffset, LengthOffset, StatusOffset;
        public nint TypeInfo, Object, BindExt;
        public uint Part, MemOwner, ParamIO;
        public nuint MaxLength;
        public uint Flags;
        public ushort Type;
        public byte Precision, Scale;
    }

    /// <summary>
    /// Asks the Windows Search index and returns the first column of the rows as text, at most this many. Empty when
    /// Windows Search is off. (The same SQL the old app sent through System.Data.OleDb, sent through the OLE DB
    /// interfaces directly.)
    /// </summary>
    public static List<string> SearchIndex(string sql, int most) {
        IoGuard.AssertOffUi();
        var rows = new List<string>();
        var initClsid = new Guid("2206CDB0-19C1-11D1-89E0-00C04FD7A829");
        var initIid = new Guid("2206CCB1-19C1-11D1-89E0-00C04FD7A829");
        Ok(CoCreateInstance(initClsid, 0, CLSCTX_INPROC_SERVER, initIid, out nint initPointer), "OLE DB");
        var init = Wrap<IDataInitialize>(initPointer);
        nint sourcePointer = 0;
        Ok(init.GetDataSource(0, CLSCTX_INPROC_SERVER, "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';",
            new Guid("0c733a8b-2a1c-11ce-ade5-00aa0044773d"), ref sourcePointer), "Windows Search provider");
        var source = Wrap<IDBInitialize>(sourcePointer);
        Ok(source.Initialize(), "Connecting to Windows Search");
        try {
            Ok(((IDBCreateSession)source).CreateSession(0, new Guid("0c733a1d-2a1c-11ce-ade5-00aa0044773d"), out nint sessionPointer), "Session");
            var session = Wrap<IDBCreateCommand>(sessionPointer);
            Ok(session.CreateCommand(0, new Guid("0c733a27-2a1c-11ce-ade5-00aa0044773d"), out nint commandPointer), "Command");
            var command = Wrap<ICommandText>(commandPointer);
            Ok(command.SetCommandText(new Guid("C8B521FB-5CF3-11CE-ADE5-00AA0044773D"), sql), "Query text");
            Ok(command.Execute(0, new Guid("0c733a7c-2a1c-11ce-ade5-00aa0044773d"), 0, out _, out nint rowsetPointer), "Query");
            if (rowsetPointer == 0) return rows;
            var rowset = Wrap<IRowset>(rowsetPointer);
            var accessor = (IAccessor)rowset;

            // One text column: status at 0, length at 8, the text from 16 on.
            const int TextOffset = 16, TextBytes = 2080, RowBytes = TextOffset + TextBytes;
            const ushort DBTYPE_WSTR = 130;
            const uint DBPART_VALUE = 1, DBPART_LENGTH = 2, DBPART_STATUS = 4, DBACCESSOR_ROWDATA = 2;
            var binding = new DBBINDING {
                Ordinal = 1, StatusOffset = 0, LengthOffset = 8, ValueOffset = TextOffset, Part = DBPART_VALUE | DBPART_LENGTH | DBPART_STATUS,
                MaxLength = TextBytes, Type = DBTYPE_WSTR,
            };
            Ok(accessor.CreateAccessor(DBACCESSOR_ROWDATA, 1, (nint)(&binding), RowBytes, out nint handle, 0), "Reading plan");
            byte* buffer = stackalloc byte[RowBytes];
            nint oneRow = 0;
            nint rowArray = (nint)(&oneRow);
            try {
                const uint DBSTATUS_S_OK = 0, DBSTATUS_S_ISNULL = 3;
                while (rows.Count < most) {
                    // A failure is a failure; only "no more rows" (a success with nothing fetched) ends the list.
                    Ok(rowset.GetNextRows(0, 0, 1, out nuint got, ref rowArray), "Reading the next row");
                    if (got == 0) break;
                    try {
                        Ok(rowset.GetData(oneRow, handle, (nint)buffer), "Reading a row");
                        uint status = *(uint*)buffer;
                        if (status == DBSTATUS_S_OK) rows.Add(new string((char*)(buffer + TextOffset), 0, (int)(*(ulong*)(buffer + 8) / 2)));
                        else if (status != DBSTATUS_S_ISNULL)
                            // Cut short (longer than the room given) or unreadable: an answer that is half there is not passed on.
                            throw new InvalidOperationException("A row of the search index could not be read whole (status " + status + ")");
                    } finally { rowset.ReleaseRows(1, rowArray, 0, 0, 0); }
                }
            } finally { accessor.ReleaseAccessor(handle, 0); }
        } finally { source.Uninitialize(); }
        return rows;
    }

    // ----- the Windows share window -----

    /// <summary>
    /// Gets the share window's manager for one of our windows and listens for "what do you want to share".
    /// Returns true when both worked. Nothing is shown. Must run on the thread that owns the window.
    /// </summary>
    public static bool ConnectShareWindow(nint window, Action onAsked) {
        const string name = "Windows.ApplicationModel.DataTransfer.DataTransferManager";
        Ok(WindowsCreateString(name, (uint)name.Length, out nint classId), "Share class name");
        try {
            Ok(RoGetActivationFactory(classId, new Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), out nint factory), "Share window factory");
            var interop = Wrap<IDataTransferManagerInterop>(factory);
            Ok(interop.GetForWindow(window, new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C"), out nint managerPointer), "Share window for our window");
            try {
                var manager = global::Windows.ApplicationModel.DataTransfer.DataTransferManager.FromAbi(managerPointer);
                manager.DataRequested += (_, _) => onAsked();
                return manager != null;
            } finally { Marshal.Release(managerPointer); }
        } finally { WindowsDeleteString(classId); }
    }

    sealed class ShareSlot {
        public required global::Windows.ApplicationModel.DataTransfer.DataTransferManager Manager;
        public IReadOnlyList<string> Paths = [];
        public string Title = "";
    }

    static readonly Dictionary<nint, ShareSlot> shareSlots = new();

    /// <summary>
    /// Opens the Windows Share window for one of our windows with these files. Must run on the thread that owns <paramref
    /// name="window"/>. Does no disk I/O on this thread; the caller checks that the files exist before calling.
    /// </summary>
    public static bool ShareFiles(nint window, IReadOnlyList<string> paths, string title) {
        if (window == 0 || paths.Count == 0) return false;
        const string name = "Windows.ApplicationModel.DataTransfer.DataTransferManager";
        Ok(WindowsCreateString(name, (uint)name.Length, out nint classId), "Share class name");
        try {
            Ok(RoGetActivationFactory(classId, new Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), out nint factory), "Share window factory");
            var interop = Wrap<IDataTransferManagerInterop>(factory);
            if (!shareSlots.TryGetValue(window, out var slot)) {
                Ok(interop.GetForWindow(window, new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C"), out nint managerPointer), "Share window for our window");
                try {
                    var manager = global::Windows.ApplicationModel.DataTransfer.DataTransferManager.FromAbi(managerPointer);
                    if (manager == null) return false;
                    slot = new ShareSlot { Manager = manager };
                    manager.DataRequested += (_, args) => ShareDataFiller.Fill(slot.Paths, slot.Title, args);
                    shareSlots[window] = slot;
                } finally { Marshal.Release(managerPointer); }
            }
            slot.Paths = paths;
            slot.Title = string.IsNullOrWhiteSpace(title) ? PathText.NameOf(paths[0]) : title;
            Ok(interop.ShowShareUIForWindow(window), "Show share window");
            return true;
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            return false;
        } finally { WindowsDeleteString(classId); }
    }

    /// <summary>Drops the cached share handler when a window closes so its handle can be reused cleanly.</summary>
    public static void ReleaseShareWindow(nint window) {
        if (window != 0) shareSlots.Remove(window);
    }
}

// Non-unsafe helper so async/await on StorageFile.GetFileFromPathAsync is allowed outside the unsafe ShellCalls class.
static class ShareDataFiller {
    public static async void Fill(IReadOnlyList<string> paths, string title, global::Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs args) {
        var deferral = args.Request.GetDeferral();
        try {
            var data = args.Request.Data;
            data.Properties.Title = title;
            var items = new List<global::Windows.Storage.IStorageItem>();
            foreach (string path in paths) {
                try {
                    var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                    if (file != null) items.Add(file);
                } catch (Exception problem) { ErrorLog.Quiet(problem); }
            }
            if (items.Count > 0) data.SetStorageItems(items, readOnly: true);
            else args.Request.FailWithDisplayText(title);
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
        } finally {
            deferral.Complete();
        }
    }
}
