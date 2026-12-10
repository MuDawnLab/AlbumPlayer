using AlbumPlayer.Core;
using static AlbumPlayer.Media.Mpv.MpvNative;

namespace AlbumPlayer.Media.Mpv;

/// <summary>The speakers Windows has now, named as the player names them, without any large view being open.</summary>
public static class SpeakerList {
    /// <summary>Asks the player's library (a moment: never on the screen thread). Empty when it can't be asked.</summary>
    public static unsafe IReadOnlyList<(string Device, string Name)> Read() {
        IoGuard.AssertOffUi();
        if (!MpvLibrary.EnsureLoaded()) return [];
        nint handle = mpv_create();
        if (handle == 0) return [];
        try {
            using var text = new Strings();
            byte* no = text.Add("no");
            foreach (string name in new[] { "config", "terminal", "load-scripts", "ytdl" }) {
                using var one = new Strings();
                mpv_set_option_string(handle, one.Add(name), no);
            }
            if (mpv_initialize(handle) < 0) return [];
            Node node;
            if (mpv_get_property(handle, text.Add("audio-device-list"), FormatNode, &node) < 0) return [];
            object? value = Value(&node);
            mpv_free_node_contents(&node);
            return From(value);
        } finally { mpv_terminate_destroy(handle); }
    }

    /// <summary>What the player says about the speakers, as a list.</summary>
    internal static List<(string Device, string Name)> From(object? value) {
        var list = new List<(string, string)>();
        if (value is List<object?> devices)
            foreach (var device in devices.OfType<Dictionary<string, object?>>()) {
                string id = device.GetValueOrDefault("name") as string ?? "";
                if (id.StartsWith("wasapi/", StringComparison.Ordinal)) list.Add((id, device.GetValueOrDefault("description") as string ?? id));
            }
        return list;
    }
}
