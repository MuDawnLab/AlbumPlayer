using System.Runtime.InteropServices;

namespace AlbumPlayer.Windows;

// Enumerating devices requires neither a model download nor any user media.
public static partial class ComputeDevice {
    [StructLayout(LayoutKind.Sequential)]
    struct InstanceInfo {
        public uint Type;
        public nint Next;
        public uint Flags;
        public nint Application;
        public uint LayerCount;
        public nint Layers;
        public uint ExtensionCount;
        public nint Extensions;
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("vulkan-1.dll")]
    private static partial int vkCreateInstance(in InstanceInfo info, nint allocator, out nint instance);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("vulkan-1.dll")]
    private static partial int vkEnumeratePhysicalDevices(nint instance, out uint count, nint devices);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("vulkan-1.dll")]
    private static partial void vkDestroyInstance(nint instance, nint allocator);

    public static bool? Vulkan() {
        try {
            var info = new InstanceInfo { Type = 1 };
            int result = vkCreateInstance(in info, 0, out var instance);
            if (result != 0) return result == -9 ? false : null;
            try { return vkEnumeratePhysicalDevices(instance, out var count, 0) == 0 ? count > 0 : null; }
            finally { vkDestroyInstance(instance, 0); }
        } catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return false; }
    }
}
