using Avalonia.Automation;
using Avalonia.Controls;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// Screen text that follows the language. A control is given its text once; when the person changes the language
/// every control still alive is given its text again, without reopening anything. Controls are followed weakly
/// (see <see cref="WeakFollowers"/>), so nothing here keeps a closed window in memory.
/// </summary>
public static class Tx {
    static readonly WeakFollowers Followers = new();

    static Tx() {
        L.Changed += Followers.Raise;
    }

    /// <summary>Runs <paramref name="apply"/> now and again whenever the language changes (on the screen thread).</summary>
    public static T Follow<T>(T control, Action<T> apply) where T : Control {
        apply(control);
        Followers.Add(control, () => apply(control));
        return control;
    }

    public static TextBlock Text(this TextBlock block, LocalText text, bool keepWords = false) =>
        Follow(block, b => b.Text = keepWords ? TextRules.KeepWords(text.Now) : text.Now);

    public static Button Label(this Button button, LocalText text) => Follow(button, b => b.Content = text.Now);

    /// <summary>A tooltip and the name screen readers say.</summary>
    public static T Hint<T>(this T control, LocalText name, LocalText? tip = null) where T : Control =>
        Follow(control, c => {
            AutomationProperties.SetName(c, name.Now);
            ToolTip.SetTip(c, (tip ?? name).Now);
        });

    /// <summary>For the checks: how many controls are being followed (to see that closed windows are let go).</summary>
    public static int Followed => Followers.Count;
}
