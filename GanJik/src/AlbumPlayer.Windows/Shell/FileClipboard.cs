using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using static AlbumPlayer.Windows.Native;

namespace AlbumPlayer.Windows.Shell;

/// <summary>
/// Files on the Windows clipboard, the way File Explorer puts them there and reads them: a list of paths
/// (CF_HDROP) and a mark that says whether they were cut or copied ("Preferred DropEffect"). So what is cut or
/// copied in GanJik can be pasted in File Explorer or a chat window, and the other way round.
/// Reading may be called from any thread: it touches no file, only the clipboard. Writing makes a small unseen
/// window of its own to own the clipboard for a moment, so it needs no window of the program and no screen thread.
/// </summary>
public static unsafe class FileClipboard {
    const uint CF_HDROP = 15, CF_UNICODETEXT = 13, GMEM_MOVEABLE = 2;
    const uint DROPEFFECT_COPY = 1, DROPEFFECT_MOVE = 2, DROPEFFECT_LINK = 4;
    static uint effectFormat;

    static uint EffectFormat => effectFormat != 0 ? effectFormat : effectFormat = RegisterClipboardFormat("Preferred DropEffect");

    /// <summary>A clipboard of the tests' own: what the person has on the real one is never touched by them.</summary>
    public sealed class Pretend {
        public IReadOnlyList<string>? Paths;
        public bool Cut;
        public string? Text;
        public uint Sequence = 1;
    }

    /// <summary>For the tests and checks: when set, everything here reads and writes this instead of Windows' clipboard.</summary>
    public static Pretend? ForChecks { get; set; }

    /// <summary>True when the clipboard holds files right now. Asks Windows only; nothing is opened.</summary>
    public static bool HasFiles() => ForChecks is { } pretend ? pretend.Paths is { Count: > 0 } : IsClipboardFormatAvailable(CF_HDROP);

    /// <summary>A number that changes whenever anything puts something on the clipboard.</summary>
    public static uint Sequence => ForChecks is { } pretend ? pretend.Sequence : GetClipboardSequenceNumber();

    // Another program may hold the clipboard for a moment: tried a few times, a little apart.
    static bool Open(nint owner) {
        for (int i = 0; i < 12; i++) {
            if (OpenClipboard(owner)) return true;
            Thread.Sleep(15);
        }
        return false;
    }

    /// <summary>The bytes Windows wants for a list of files (a DROPFILES header, then the paths, each ended by a
    /// zero, and one more zero at the very end).</summary>
    public static byte[] DropList(IReadOnlyList<string> paths) {
        int chars = 1;
        foreach (string path in paths) chars += path.Length + 1;
        var bytes = new byte[20 + chars * 2];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 4), 20u);   // where the names start
        BitConverter.TryWriteBytes(bytes.AsSpan(16, 4), 1u);   // wide characters
        int at = 20;
        foreach (string path in paths) {
            MemoryMarshal.AsBytes(path.AsSpan()).CopyTo(bytes.AsSpan(at));
            at += (path.Length + 1) * 2;
        }
        return bytes;
    }

    static nint ToGlobal(ReadOnlySpan<byte> bytes) {
        nint memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes.Length);
        if (memory == 0) return 0;
        nint at = GlobalLock(memory);
        if (at == 0) { GlobalFree(memory); return 0; }
        bytes.CopyTo(new Span<byte>((void*)at, bytes.Length));
        GlobalUnlock(memory);
        return memory;
    }

    /// <summary>
    /// Puts these files on the clipboard, cut or copied. With text given, that text goes along (a chat window that
    /// takes no files pastes the text). False when the clipboard could not be had.
    /// </summary>
    public static bool SetFiles(IReadOnlyList<string> paths, bool cut, string? text = null) {
        if (paths.Count == 0) return false;
        if (ForChecks is { } pretend) { pretend.Paths = paths.ToList(); pretend.Cut = cut; pretend.Text = text; pretend.Sequence++; return true; }
        nint owner = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, -3 /* message-only */, 0, 0, 0);
        try {
            if (!Open(owner)) return false;
            try {
                EmptyClipboard();
                nint list = ToGlobal(DropList(paths));
                if (list == 0) return false;
                if (SetClipboardData(CF_HDROP, list) == 0) { GlobalFree(list); return false; }
                nint effect = ToGlobal(BitConverter.GetBytes(cut ? DROPEFFECT_MOVE : DROPEFFECT_COPY | DROPEFFECT_LINK));
                if (effect != 0 && SetClipboardData(EffectFormat, effect) == 0) GlobalFree(effect);
                if (!string.IsNullOrEmpty(text)) {
                    nint words = ToGlobal(MemoryMarshal.AsBytes((text + "\0").AsSpan()));
                    if (words != 0 && SetClipboardData(CF_UNICODETEXT, words) == 0) GlobalFree(words);
                }
                return true;
            } finally { CloseClipboard(); }
        } finally { if (owner != 0) DestroyWindow(owner); }
    }

    /// <summary>The files on the clipboard and whether they were cut; null when it holds no files (or could not be had).</summary>
    public static (IReadOnlyList<string> Paths, bool Cut)? ReadFiles() {
        if (ForChecks is { } pretend) return pretend.Paths is { Count: > 0 } held ? (held, pretend.Cut) : null;
        if (!IsClipboardFormatAvailable(CF_HDROP) || !Open(0)) return null;
        try {
            nint drop = GetClipboardData(CF_HDROP);
            if (drop == 0) return null;
            uint count = DragQueryFile(drop, 0xFFFFFFFF, null, 0);
            var paths = new List<string>((int)count);
            char* name = stackalloc char[1024];
            for (uint i = 0; i < count; i++) {
                uint length = DragQueryFile(drop, i, null, 0);
                if (length == 0) continue;
                if (length < 1023) {
                    DragQueryFile(drop, i, name, 1024);
                    paths.Add(new string(name, 0, (int)length));
                } else {
                    var big = new char[length + 1];
                    fixed (char* at = big) DragQueryFile(drop, i, at, length + 1);
                    paths.Add(new string(big, 0, (int)length));
                }
            }
            bool cut = false;
            nint effect = GetClipboardData(EffectFormat);
            if (effect != 0 && GlobalSize(effect) >= 4) {
                nint at = GlobalLock(effect);
                if (at != 0) { cut = (*(uint*)at & DROPEFFECT_MOVE) != 0 && (*(uint*)at & DROPEFFECT_COPY) == 0; GlobalUnlock(effect); }
            }
            return paths.Count == 0 ? null : (paths, cut);
        } catch (Exception problem) { ErrorLog.Quiet(problem); return null; }
        finally { CloseClipboard(); }
    }

    /// <summary>The text on the clipboard, or null.</summary>
    public static string? ReadText() {
        if (ForChecks is { } pretend) return pretend.Text;
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT) || !Open(0)) return null;
        try {
            nint memory = GetClipboardData(CF_UNICODETEXT);
            if (memory == 0) return null;
            nint at = GlobalLock(memory);
            if (at == 0) return null;
            try { return new string((char*)at); } finally { GlobalUnlock(memory); }
        } finally { CloseClipboard(); }
    }

    /// <summary>Puts plain text on the clipboard.</summary>
    public static bool SetText(string text) {
        if (ForChecks is { } pretend) { pretend.Paths = null; pretend.Text = text; pretend.Sequence++; return true; }
        nint owner = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, -3, 0, 0, 0);
        try {
            if (!Open(owner)) return false;
            try {
                EmptyClipboard();
                nint words = ToGlobal(MemoryMarshal.AsBytes((text + "\0").AsSpan()));
                if (words == 0) return false;
                if (SetClipboardData(CF_UNICODETEXT, words) == 0) { GlobalFree(words); return false; }
                return true;
            } finally { CloseClipboard(); }
        } finally { if (owner != 0) DestroyWindow(owner); }
    }

    /// <summary>Empties the clipboard (after files that were cut have been pasted: they can't be pasted twice).</summary>
    public static void Clear() {
        if (ForChecks is { } pretend) { pretend.Paths = null; pretend.Text = null; pretend.Sequence++; return; }
        if (!Open(0)) return;
        try { EmptyClipboard(); } finally { CloseClipboard(); }
    }
}
