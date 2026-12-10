using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// Encrypts and stores the user's optional AI API key in a separate local file using Windows DPAPI
/// (CryptProtectData / CryptUnprotectData, CurrentUser scope). Never stored in plain text or in settings/SQLite.
/// Uses direct P/Invoke so it has zero external package dependency and is 100% Native AOT compatible.
/// </summary>
public static partial class AiSecretStore {
    const uint CryptProtectUiForbidden = 0x1;
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AlbumPlayer.AiKey.v1");

    static readonly object Gate = new();
    static readonly Dictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential)]
    struct DataBlob {
        public uint cbData;
        public nint pbData;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(
        ref DataBlob pDataIn,
        nint szDataDescr,
        ref DataBlob pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(
        ref DataBlob pDataIn,
        nint ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint LocalFree(nint hMem);

    public static bool HasKey(string? filePath) {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        lock (Gate) {
            if (Cache.TryGetValue(filePath, out string? existing))
                return existing.Length > 0;
        }
        return LoadKey(filePath).Length > 0;
    }

    public static bool SaveKey(string? filePath, string apiKey) {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        string trimmed = (apiKey ?? "").Trim();
        if (trimmed.Length == 0) {
            ClearKey(filePath);
            return true;
        }
        try {
            byte[] plain = Encoding.UTF8.GetBytes(trimmed);
            byte[]? encrypted = Protect(plain);
            if (encrypted == null) return false;
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(filePath, encrypted);
            lock (Gate) Cache[filePath] = trimmed;
            return true;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return false;
        }
    }

    public static string LoadKey(string? filePath) {
        if (string.IsNullOrWhiteSpace(filePath)) return "";
        lock (Gate) {
            if (Cache.TryGetValue(filePath, out string? existing))
                return existing;
        }
        try {
            if (!File.Exists(filePath)) {
                lock (Gate) Cache[filePath] = "";
                return "";
            }
            byte[] encrypted = File.ReadAllBytes(filePath);
            if (encrypted.Length == 0) {
                lock (Gate) Cache[filePath] = "";
                return "";
            }
            byte[]? plain = Unprotect(encrypted);
            string key = plain != null ? Encoding.UTF8.GetString(plain).Trim() : "";
            lock (Gate) Cache[filePath] = key;
            return key;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return "";
        }
    }

    public static void ClearKey(string? filePath) {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        try {
            if (File.Exists(filePath)) File.Delete(filePath);
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
        }
        lock (Gate) Cache[filePath] = "";
    }

    static unsafe byte[]? Protect(byte[] plain) {
        fixed (byte* pIn = plain)
        fixed (byte* pEnt = Entropy) {
            var inBlob = new DataBlob { cbData = (uint)plain.Length, pbData = (nint)pIn };
            var entBlob = new DataBlob { cbData = (uint)Entropy.Length, pbData = (nint)pEnt };
            if (!CryptProtectData(ref inBlob, 0, ref entBlob, 0, 0, CryptProtectUiForbidden, out var outBlob))
                return null;
            try {
                byte[] result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, result.Length);
                return result;
            } finally {
                if (outBlob.pbData != 0) LocalFree(outBlob.pbData);
            }
        }
    }

    static unsafe byte[]? Unprotect(byte[] encrypted) {
        fixed (byte* pIn = encrypted)
        fixed (byte* pEnt = Entropy) {
            var inBlob = new DataBlob { cbData = (uint)encrypted.Length, pbData = (nint)pIn };
            var entBlob = new DataBlob { cbData = (uint)Entropy.Length, pbData = (nint)pEnt };
            if (!CryptUnprotectData(ref inBlob, 0, ref entBlob, 0, 0, CryptProtectUiForbidden, out var outBlob))
                return null;
            try {
                byte[] result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, result.Length);
                return result;
            } finally {
                if (outBlob.pbData != 0) LocalFree(outBlob.pbData);
            }
        }
    }
}
