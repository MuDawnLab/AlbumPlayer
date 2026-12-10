using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using AlbumPlayer.Core;
using Microsoft.Win32;

namespace AlbumPlayer.Windows;

/// <summary>BitLocker protection status of a volume, read from the Windows Shell without administrator rights.</summary>
public enum BitLockerState { Unknown, Off, On, Encrypting, Decrypting, Suspended, Locked }

/// <summary>
/// Read-only BitLocker status inspection and launching of official Windows BitLocker windows. Never asks for, reads,
/// or stores any password or recovery key; never changes any system setting; never requires admin rights.
/// </summary>
public static unsafe partial class BitLocker {
    const int FVE_E_LOCKED_VOLUME = unchecked((int)0x80310000);
    const uint GPS_DEFAULT = 0;
    const ushort VT_I4 = 3, VT_UI4 = 19;
    static readonly Guid IidPropertyStore = new("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99");
    static readonly StrategyBasedComWrappers Wrappers = new();

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey {
        public Guid FmtId;
        public uint PId;
    }

    // 24-byte PROPVARIANT on x64 (vt at offset 0, lVal/ulVal at offset 8).
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant {
        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(8)] public int IntVal;
        [FieldOffset(8)] public uint UIntVal;
    }

    [GeneratedComInterface]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    internal partial interface IPropertyStore {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(in PropertyKey key, in PropVariant value);
        [PreserveSig] int Commit();
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHGetPropertyStoreFromParsingName(string path, nint bindContext, uint flags, in Guid riid, out nint store);

    [LibraryImport("propsys.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PSGetPropertyKeyFromName(string name, out PropertyKey key);

    [LibraryImport("ole32.dll")]
    private static partial int PropVariantClear(ref PropVariant value);

    static string? RootOf(string path) {
        if (string.IsNullOrEmpty(path)) return null;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
            return char.ToUpperInvariant(path[0]) + @":\";
        return null;
    }

    /// <summary>
    /// Reads Windows' System.Volume.BitLockerProtection property for the drive of <paramref name="path"/>
    /// without administrator rights. Run off the UI thread. Never throws.
    /// </summary>
    public static BitLockerState ReadState(string path) {
        string? root = RootOf(path);
        if (root == null) return BitLockerState.Unknown;
        try {
            if (PSGetPropertyKeyFromName("System.Volume.BitLockerProtection", out var key) < 0)
                return BitLockerState.Unknown;
            if (SHGetPropertyStoreFromParsingName(root, 0, GPS_DEFAULT, IidPropertyStore, out nint ptr) < 0 || ptr == 0)
                return BitLockerState.Unknown;
            IPropertyStore store;
            try { store = (IPropertyStore)Wrappers.GetOrCreateObjectForComInstance(ptr, CreateObjectFlags.None); }
            finally { Marshal.Release(ptr); }
            if (store.GetValue(key, out var val) < 0) return BitLockerState.Unknown;
            try {
                int code = val.Vt == VT_I4 ? val.IntVal : val.Vt == VT_UI4 ? (int)val.UIntVal : -1;
                return code switch {
                    1 => BitLockerState.On,
                    2 => BitLockerState.Off,
                    3 => BitLockerState.Encrypting,
                    4 => BitLockerState.Decrypting,
                    5 => BitLockerState.Suspended,
                    6 => BitLockerState.Locked,
                    _ => BitLockerState.Unknown,
                };
            } finally { PropVariantClear(ref val); }
        } catch (Exception) { return BitLockerState.Unknown; }
    }

    /// <summary>True when <paramref name="path"/> is on a BitLocker-locked drive (checks both the exception HRESULT and the Shell property).</summary>
    public static bool IsLocked(string path, Exception? problem = null) {
        if (problem?.HResult == FVE_E_LOCKED_VOLUME) return true;
        return ReadState(path) == BitLockerState.Locked;
    }

    /// <summary>True on Windows Home editions (Core / CoreSingleLanguage / CoreN), which cannot turn on BitLocker for external drives.</summary>
    public static bool IsHomeEdition() {
        try {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string? edition = key?.GetValue("EditionID") as string;
            return !string.IsNullOrEmpty(edition) && edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase);
        } catch (Exception) { return false; }
    }

    /// <summary>Opens Windows' own BitLocker unlock prompt for the drive of <paramref name="path"/>. No password is ever entered in this app.</summary>
    public static bool OpenUnlockWindow(string path) {
        string? root = RootOf(path);
        if (root == null) return false;
        try {
            // Try the official BitLocker unlock shell verb first; fall back to opening the drive in File Explorer (which prompts to unlock).
            try {
                using var p = Process.Start(new ProcessStartInfo(root) { UseShellExecute = true, Verb = "unlock-bde" });
                if (p != null) return true;
            } catch (Exception) { }
            using var exp = Process.Start(new ProcessStartInfo("explorer.exe", root) { UseShellExecute = true });
            return exp != null;
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            return false;
        }
    }

    /// <summary>Opens Windows' official Control Panel BitLocker Drive Encryption window.</summary>
    public static bool OpenManageWindow() {
        try {
            using var p = Process.Start(new ProcessStartInfo("control.exe", "/name Microsoft.BitLockerDriveEncryption") { UseShellExecute = true });
            return p != null;
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            return false;
        }
    }
}
