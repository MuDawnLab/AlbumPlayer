namespace AlbumPlayer.Core;

/// <summary>What the heavy helpers are: the same exe started again with one of these as its first argument.</summary>
public enum ChildJob { None, Faces, Similar }

/// <summary>
/// The command line, taken apart without touching the disk. A path is kept as the text it came as; whether it is
/// a file or a folder is found out later by a worker (a path on a sleeping drive must not hold the window up).
/// </summary>
public sealed record StartArgs {
    public const string FacesSwitch = "--faces", SimilarSwitch = "--similar";

    /// <summary>A heavy helper run: decided before the "only one copy" check, since many may run beside the app.</summary>
    public ChildJob Child { get; init; }
    public IReadOnlyList<string> ChildArgs { get; init; } = [];

    /// <summary>--data &lt;folder&gt;: where the records go (the tests use it; null for the real place).</summary>
    public string? DataRoot { get; init; }
    /// <summary>--oldapp &lt;folder&gt;, with --data only: records of the old app (made up, for the checks). A program with --data
    /// never looks for the person's own.</summary>
    public string? OldApp { get; init; }
    /// <summary>--nofocus: windows are see-through, click-through and never take the keyboard (the checks).</summary>
    public bool NoFocus { get; init; }
    /// <summary>--check &lt;name&gt;: run one of the built-in measurements and leave (see App\Checks).</summary>
    public string? Check { get; init; }
    public string? CheckOut { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>A file or folder to open, as text.</summary>
    public string? OpenPath { get; init; }

    public static StartArgs Parse(IReadOnlyList<string> args) {
        if (args.Count > 0) {
            ChildJob child = args[0] switch {
                FacesSwitch => ChildJob.Faces,
                SimilarSwitch => ChildJob.Similar, _ => ChildJob.None
            };
            if (child != ChildJob.None) {
                var positional = new List<string>();
                string? root = null;
                for (int i = 1; i < args.Count; i++) {
                    if (args[i] != "--data") positional.Add(args[i]);
                    else if (++i < args.Count && !string.IsNullOrWhiteSpace(args[i])) root = args[i];
                    else return new StartArgs { Child = child };
                }
                return new StartArgs { Child = child, ChildArgs = positional, DataRoot = root };
            }
        }
        string? data = null, oldApp = null, check = null, checkOut = null, open = null;
        bool noFocus = false;
        int width = 0, height = 0;
        for (int i = 0; i < args.Count; i++) {
            string a = args[i];
            bool more = i + 1 < args.Count;
            if (a == "--data" && more) data = args[++i];
            else if (a == "--oldapp" && more) oldApp = args[++i];
            else if (a == "--nofocus") noFocus = true;
            else if (a == "--check" && more) check = args[++i];
            else if (a == "--out" && more) checkOut = args[++i];
            else if (a == "--width" && more && int.TryParse(args[++i], out int w)) width = w;
            else if (a == "--height" && more && int.TryParse(args[++i], out int h)) height = h;
            else if (!a.StartsWith("--", StringComparison.Ordinal) && open == null && a.Length > 0) open = a;
        }
        return new StartArgs { DataRoot = data, OldApp = data == null ? null : oldApp, NoFocus = noFocus, Check = check, CheckOut = checkOut, Width = width, Height = height, OpenPath = open };
    }
}
