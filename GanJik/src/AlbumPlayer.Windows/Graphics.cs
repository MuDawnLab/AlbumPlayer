using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using Microsoft.Win32;

namespace AlbumPlayer.Windows;

/// <summary>What the graphics cards of this PC are called and which drivers they have, read from the registry
/// (no device is asked). Used to notice a new driver: which video encoder works is found out again then.</summary>
public static unsafe partial class Graphics {
    const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>"Intel(R) Iris(R) Xe Graphics 31.0.101.5186; …" for every display adapter; "" when it can't be read.</summary>
    public static string DriverSignature() {
        IoGuard.AssertOffUi();
        try {
            using var display = Registry.LocalMachine.OpenSubKey(DisplayClass);
            if (display == null) return "";
            var parts = new List<string>();
            foreach (string name in display.GetSubKeyNames()) {
                if (name.Length != 4 || !name.All(char.IsAsciiDigit)) continue;
                try {
                    using var adapter = display.OpenSubKey(name);
                    string card = adapter?.GetValue("DriverDesc") as string ?? "", version = adapter?.GetValue("DriverVersion") as string ?? "";
                    if (card.Length > 0) parts.Add(card + " " + version);
                } catch (Exception problem) when (problem is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
            }
            parts.Sort(StringComparer.Ordinal);
            return string.Join("; ", parts);
        } catch (Exception problem) when (problem is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return ""; }
    }

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid id, out nint factory);

    /// <summary>What the strongest graphics card is called (the one with the most memory of its own); null when there is
    /// none or it can't be asked. A program drawing in its place is none.</summary>
    public static string? StrongestName() {
        IoGuard.AssertOffUi();
        var id = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");   // IDXGIFactory1
        nint factory = 0;
        try {
            if (CreateDXGIFactory1(id, out factory) < 0 || factory == 0) return null;
            string? name = null;
            ulong most = 0;
            // DXGI_ADAPTER_DESC1: 128 letters, four numbers, three sizes, the LUID, the flags.
            byte* about = stackalloc byte[256 + 16 + 3 * sizeof(nint) + 8 + 8];
            for (uint i = 0; i < 16; i++) {
                nint adapter = 0;
                if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)factory)[12])(factory, i, &adapter) < 0 || adapter == 0) break;
                try {
                    if (((delegate* unmanaged[Stdcall]<nint, byte*, int>)(*(nint**)adapter)[10])(adapter, about) < 0) continue;
                    ulong memory = *(nuint*)(about + 256 + 16);
                    uint flags = *(uint*)(about + 256 + 16 + 3 * sizeof(nint) + 8);
                    if ((flags & 2) != 0 || name != null && memory <= most) continue;
                    most = memory;
                    name = new string((char*)about);
                } finally { Marshal.Release(adapter); }
            }
            return name;
        } catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally { if (factory != 0) Marshal.Release(factory); }
    }
}
