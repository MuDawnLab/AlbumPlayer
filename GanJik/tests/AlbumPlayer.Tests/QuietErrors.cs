using System.Runtime.CompilerServices;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

/// <summary>Windows never puts up its "has stopped working" window for a run of the tests, whatever happens in it
/// (SetErrorMode(3), as in the crash runner). Shared with the window tests.</summary>
static class QuietErrors {
    [ModuleInitializer]
    internal static void Begin() => NoFocusHook.QuietErrors();
}
