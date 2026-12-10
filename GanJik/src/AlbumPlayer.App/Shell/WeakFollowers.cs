using System.Runtime.CompilerServices;
using Avalonia.Controls;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// Controls that want to be told when something changes (the language, a setting), without that keeping them
/// alive. A program-wide event that held its listeners would hold every closed window with them: what a control
/// asked to be done is kept with the control itself, and only a weak note of the control is kept here. When the
/// window is closed and let go, its controls and what they asked for go with it.
/// </summary>
public sealed class WeakFollowers {
    readonly List<WeakReference<Control>> targets = new();
    readonly ConditionalWeakTable<Control, List<Action>> asked = new();
    int addedSinceSweep;

    /// <summary>Runs <paramref name="update"/> whenever <see cref="Raise"/> is called, for as long as the control lives.</summary>
    public void Add(Control control, Action update) {
        if (!asked.TryGetValue(control, out var list)) {
            list = new List<Action>();
            asked.Add(control, list);
            targets.Add(new WeakReference<Control>(control));
        }
        list.Add(update);
        // Now and then the notes of controls that are gone are swept out.
        if (++addedSinceSweep >= 512) Sweep();
    }

    public void Raise() {
        // A copy: what a control does when told may add or remove controls.
        foreach (var target in targets.ToArray()) {
            if (!target.TryGetTarget(out var control) || !asked.TryGetValue(control, out var list)) continue;
            foreach (var update in list.ToArray()) update();
        }
        Sweep();
    }

    void Sweep() {
        addedSinceSweep = 0;
        targets.RemoveAll(t => !t.TryGetTarget(out _));
    }

    /// <summary>How many controls are being followed. For the checks.</summary>
    public int Count {
        get { Sweep(); return targets.Count; }
    }
}
