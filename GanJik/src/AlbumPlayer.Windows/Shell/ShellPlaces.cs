using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows.Shell;

/// <summary>One place in the Windows shell (a pinned Quick access folder, a network computer, a share).</summary>
public sealed record ShellPlace(string Name, string? Path, bool Pinned = false);

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93")]
public partial interface IShellItem2 : IShellItem {
    [PreserveSig] int GetPropertyStore(int flags, in Guid riid, out nint store);
    [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, nint create, in Guid riid, out nint store);
    [PreserveSig] int GetPropertyStoreForKeys(nint keys, uint count, int flags, in Guid riid, out nint store);
    [PreserveSig] int GetPropertyDescriptionList(nint keyType, in Guid riid, out nint list);
    [PreserveSig] int Update(nint bindContext);
    [PreserveSig] int GetProperty(nint key, nint value);
    [PreserveSig] int GetCLSID(nint key, out Guid clsid);
    [PreserveSig] int GetFileTime(nint key, out long time);
    [PreserveSig] int GetInt32(nint key, out int value);
    [PreserveSig] int GetString(nint key, out nint value);
    [PreserveSig] int GetUInt32(nint key, out uint value);
    [PreserveSig] int GetUInt64(nint key, out ulong value);
    [PreserveSig] int GetBool(nint key, out int value);
}

/// <summary>
/// Reads what File Explorer shows on its left: the folders pinned to Quick access and the network. The shell is
/// asked on a single-threaded-apartment worker and never on the screen thread: the network can take many seconds.
/// </summary>
public static unsafe partial class ShellPlaces {
    const string QuickAccess = "shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}";
    const string NetworkFolder = "shell:NetworkPlacesFolder";

    [StructLayout(LayoutKind.Sequential)]
    struct PROPERTYKEY { public Guid Format; public uint Id; }

    [LibraryImport("propsys.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PSGetPropertyKeyFromName(string name, PROPERTYKEY* key);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid riid, out nint item);
    [LibraryImport("ole32.dll")] private static partial void CoTaskMemFree(nint memory);

    static readonly StrategyBasedComWrappers Wrappers = new();
    static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    static readonly Guid IidEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");
    static readonly Guid BhidEnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    const uint SIGDN_NORMALDISPLAY = 0, SIGDN_FILESYSPATH = 0x80058000, SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;
    const uint SFGAO_FOLDER = 0x20000000;

    static T Wrap<T>(nint pointer) where T : class {
        try { return (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None); }
        finally { Marshal.Release(pointer); }
    }

    static string? Name(IShellItem item, uint form) {
        if (item.GetDisplayName(form, out nint text) < 0 || text == 0) return null;
        try { return Marshal.PtrToStringUni(text); } finally { CoTaskMemFree(text); }
    }

    /// <summary>The folders inside a shell folder, with their real paths where they have one.</summary>
    public static List<ShellPlace> Read(string parsingName, bool pinnedMark, int most = 300) {
        IoGuard.AssertOffUi();
        var places = new List<ShellPlace>();
        if (SHCreateItemFromParsingName(parsingName, 0, IidShellItem, out nint pointer) < 0) return places;
        var folder = Wrap<IShellItem>(pointer);
        if (folder.BindToHandler(0, BhidEnumItems, IidEnumShellItems, out nint listPointer) < 0) return places;
        var list = Wrap<IEnumShellItems>(listPointer);
        PROPERTYKEY pinnedKey = default;
        bool canAskPinned = pinnedMark && PSGetPropertyKeyFromName("System.Home.IsPinned", &pinnedKey) >= 0;
        while (places.Count < most && list.Next(1, out nint child, out uint fetched) == 0 && fetched == 1) {
            var item = Wrap<IShellItem>(child);
            if (item.GetAttributes(SFGAO_FOLDER, out uint attributes) < 0 || (attributes & SFGAO_FOLDER) == 0) continue;
            string? name = Name(item, SIGDN_NORMALDISPLAY);
            if (string.IsNullOrEmpty(name)) continue;
            string? path = Name(item, SIGDN_FILESYSPATH);
            // A network computer has no file path; its parsing name is "\\name".
            if (path == null) {
                string? parsing = Name(item, SIGDN_DESKTOPABSOLUTEPARSING);
                if (parsing != null && parsing.StartsWith(@"\\", StringComparison.Ordinal)) path = parsing;
            }
            bool pinned = false;
            if (canAskPinned && item is IShellItem2 two && two.GetBool((nint)(&pinnedKey), out int mark) >= 0) pinned = mark != 0;
            places.Add(new ShellPlace(name, path, pinned));
        }
        return places;
    }

    /// <summary>The folders the person pinned to Quick access. Windows 11 marks them; without that mark (older
    /// Windows) every folder of Quick access shows, as there.</summary>
    public static List<ShellPlace> Pinned() {
        var all = Read(QuickAccess, pinnedMark: true).Where(p => p.Path != null).ToList();
        bool marked = all.Any(p => p.Pinned);
        return all.Where(p => !marked || p.Pinned).ToList();
    }

    public static List<ShellPlace> Network() => Read(NetworkFolder, pinnedMark: false).Where(p => p.Path != null).ToList();

    /// <summary>The shares of a network computer (\\name), which plain folder listing can't show.</summary>
    public static List<ShellPlace> Shares(string computer) => Read(computer, pinnedMark: false).Where(p => p.Path != null).ToList();

    /// <summary>The person's OneDrive folder, from the environment (no disk is asked). Null when there is none.</summary>
    public static string? OneDrive() {
        foreach (string name in new[] { "OneDriveConsumer", "OneDrive" }) {
            string? path = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(path)) return path;
        }
        return null;
    }
}
