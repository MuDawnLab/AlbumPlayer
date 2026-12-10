using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AlbumPlayer.Windows.Shell;

// The Windows shell's COM interfaces, declared for source-generated marshalling so they also work when the
// program is compiled ahead of time (the old app used [ComImport], which that way of building does not have).
// Methods are in the order of the Windows headers; ones not used here are still listed, to keep their slots.

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
public partial interface IShellItem {
    [PreserveSig] int BindToHandler(nint bindContext, in Guid handler, in Guid riid, out nint result);
    [PreserveSig] int GetParent(out IShellItem parent);
    [PreserveSig] int GetDisplayName(uint form, out nint name);
    [PreserveSig] int GetAttributes(uint mask, out uint attributes);
    [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
}

[GeneratedComInterface]
[Guid("70629033-e363-4a28-a567-0db78006e6d7")]
public partial interface IEnumShellItems {
    [PreserveSig] int Next(uint count, out nint item, out uint fetched);
    [PreserveSig] int Skip(uint count);
    [PreserveSig] int Reset();
    [PreserveSig] int Clone(out IEnumShellItems copy);
}

[StructLayout(LayoutKind.Sequential)]
public struct SIZE { public int Width, Height; }

[GeneratedComInterface]
[Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
public partial interface IShellItemImageFactory {
    [PreserveSig] int GetImage(SIZE size, uint flags, out nint bitmap);
}

[GeneratedComInterface]
[Guid("000214e4-0000-0000-c000-000000000046")]
public partial interface IContextMenu {
    [PreserveSig] int QueryContextMenu(nint menu, uint indexMenu, uint idFirst, uint idLast, uint flags);
    [PreserveSig] int InvokeCommand(nint info);
    [PreserveSig] int GetCommandString(nuint id, uint type, nint reserved, nint name, uint max);
}

[GeneratedComInterface]
[Guid("000214f4-0000-0000-c000-000000000046")]
public partial interface IContextMenu2 : IContextMenu {
    [PreserveSig] int HandleMenuMsg(uint message, nint wParam, nint lParam);
}

[GeneratedComInterface]
[Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719")]
public partial interface IContextMenu3 : IContextMenu2 {
    [PreserveSig] int HandleMenuMsg2(uint message, nint wParam, nint lParam, out nint result);
}

/// <summary>What Windows tells us while it deletes, moves or copies. Our object, handed to Windows.</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
public partial interface IFileOperationProgressSink {
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(uint flags, nint item, nint newName);
    [PreserveSig] int PostRenameItem(uint flags, nint item, nint newName, int result, nint newItem);
    [PreserveSig] int PreMoveItem(uint flags, nint item, nint destination, nint newName);
    [PreserveSig] int PostMoveItem(uint flags, nint item, nint destination, nint newName, int result, nint newItem);
    [PreserveSig] int PreCopyItem(uint flags, nint item, nint destination, nint newName);
    [PreserveSig] int PostCopyItem(uint flags, nint item, nint destination, nint newName, int result, nint newItem);
    [PreserveSig] int PreDeleteItem(uint flags, nint item);
    [PreserveSig] int PostDeleteItem(uint flags, nint item, int result, nint newItem);
    [PreserveSig] int PreNewItem(uint flags, nint destination, nint newName);
    [PreserveSig] int PostNewItem(uint flags, nint destination, nint newName, nint templateName, uint attributes, int result, nint newItem);
    [PreserveSig] int UpdateProgress(uint total, uint soFar);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
public partial interface IFileOperation {
    [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
    [PreserveSig] int Unadvise(uint cookie);
    [PreserveSig] int SetOperationFlags(uint flags);
    [PreserveSig] int SetProgressMessage(string message);
    [PreserveSig] int SetProgressDialog(nint dialog);
    [PreserveSig] int SetProperties(nint properties);
    [PreserveSig] int SetOwnerWindow(nint owner);
    [PreserveSig] int ApplyPropertiesToItem(nint item);
    [PreserveSig] int ApplyPropertiesToItems(nint items);
    [PreserveSig] int RenameItem(IShellItem item, string newName, nint sink);
    [PreserveSig] int RenameItems(nint items, string newName);
    [PreserveSig] int MoveItem(IShellItem item, IShellItem destination, nint newName, nint sink);
    [PreserveSig] int MoveItems(nint items, IShellItem destination);
    [PreserveSig] int CopyItem(IShellItem item, IShellItem destination, nint newName, nint sink);
    [PreserveSig] int CopyItems(nint items, IShellItem destination);
    [PreserveSig] int DeleteItem(IShellItem item, nint sink);
    [PreserveSig] int DeleteItems(nint items);
    [PreserveSig] int NewItem(IShellItem destination, uint attributes, string name, nint templateName, nint sink);
    [PreserveSig] int PerformOperations();
    [PreserveSig] int GetAnyOperationsAborted(out int aborted);
}

/// <summary>Gets the Windows share window for one of our windows (a desktop program has to ask this way).</summary>
[GeneratedComInterface]
[Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
public partial interface IDataTransferManagerInterop {
    [PreserveSig] int GetForWindow(nint window, in Guid riid, out nint manager);
    [PreserveSig] int ShowShareUIForWindow(nint window);
}

// ----- OLE DB, enough to ask the Windows Search index a question (the old app used System.Data.OleDb) -----

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("2206CCB1-19C1-11D1-89E0-00C04FD7A829")]
public partial interface IDataInitialize {
    [PreserveSig] int GetDataSource(nint outer, uint context, string initialization, in Guid riid, ref nint source);
}

[GeneratedComInterface]
[Guid("0c733a8b-2a1c-11ce-ade5-00aa0044773d")]
public partial interface IDBInitialize {
    [PreserveSig] int Initialize();
    [PreserveSig] int Uninitialize();
}

[GeneratedComInterface]
[Guid("0c733a5d-2a1c-11ce-ade5-00aa0044773d")]
public partial interface IDBCreateSession {
    [PreserveSig] int CreateSession(nint outer, in Guid riid, out nint session);
}

[GeneratedComInterface]
[Guid("0c733a1d-2a1c-11ce-ade5-00aa0044773d")]
public partial interface IDBCreateCommand {
    [PreserveSig] int CreateCommand(nint outer, in Guid riid, out nint command);
}

[GeneratedComInterface]
[Guid("0c733a63-2a1c-11ce-ade5-00aa0044773d")]
public partial interface ICommand {
    [PreserveSig] int Cancel();
    [PreserveSig] int Execute(nint outer, in Guid riid, nint parameters, out nint rowsAffected, out nint rowset);
    [PreserveSig] int GetDBSession(in Guid riid, out nint session);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("0c733a27-2a1c-11ce-ade5-00aa0044773d")]
public partial interface ICommandText : ICommand {
    [PreserveSig] int GetCommandText(nint dialect, out nint command);
    [PreserveSig] int SetCommandText(in Guid dialect, string command);
}

[GeneratedComInterface]
[Guid("0c733a7c-2a1c-11ce-ade5-00aa0044773d")]
public partial interface IRowset {
    [PreserveSig] int AddRefRows(nuint count, nint rows, nint refCounts, nint status);
    [PreserveSig] int GetData(nint row, nint accessor, nint data);
    [PreserveSig] int GetNextRows(nint chapter, nint offset, nint count, out nuint obtained, ref nint rows);
    [PreserveSig] int ReleaseRows(nuint count, nint rows, nint options, nint refCounts, nint status);
    [PreserveSig] int RestartPosition(nint chapter);
}

[GeneratedComInterface]
[Guid("0c733a8c-2a1c-11ce-ade5-00aa0044773d")]
public partial interface IAccessor {
    [PreserveSig] int AddRefAccessor(nint accessor, nint refCount);
    [PreserveSig] int CreateAccessor(uint flags, nuint count, nint bindings, nuint rowSize, out nint accessor, nint status);
    [PreserveSig] int GetBindings(nint accessor, nint flags, nint count, nint bindings);
    [PreserveSig] int ReleaseAccessor(nint accessor, nint refCount);
}
