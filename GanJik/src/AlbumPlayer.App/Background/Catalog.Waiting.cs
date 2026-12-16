using System.Globalization;
using System.IO;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Background;

// What waits on the line of makings is kept on C:, in the app's record folder: the GIFs and cut parts the person
// asked for that were not made yet when the program was closed or the computer went off are made at the next start,
// in the same order, the line stopped again when it was stopped with [Stop all]. A thumbnail's few seconds are kept
// in their own list (clips-waiting.txt); a moving picture made smaller is not kept (it is made while its window is
// open, and closing that stops it).
//
// The list is written whole to a file beside it, which then takes its name: a sudden end leaves the old list or the new one, never half
// of one. It is written behind, whenever what is on the line changed, and no more once the program is closing: what is left on it
// then is what the next start makes. Nothing of the person's is in it but where the originals are and what was chosen for each making.
public sealed partial class Catalog {
    const string WaitingHead = "# Album Player: makings waiting, 1";
    string WaitingFile => Path.Combine(paths.Root, "makings-waiting.txt");
    readonly Lock waitingGate = new();
    // Read this run (nothing is written before: a list nobody read is never written over).
    bool waitingRead;
    // What the last run left that is not on the line yet (it is written along until then).
    readonly List<string> waitingBefore = new();
    bool heldBefore;
    string waitingWritten = "";
    int waitingWrite;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A GIF kept from the last run ended: the file made (null when it was not), why not ("stopped" when it was stopped),
    /// how much over the size asked, and its choices. Any thread.</summary>
    public event Action<string?, string, long, MovingOptions>? GifResumed;

    /// <summary>A cut part kept from the last run ended: its original, the part, and how it went. Any thread.</summary>
    public event Action<string, Part, CutOutcome>? CutResumed;

    static string Esc(string text) {
        var b = new StringBuilder(text.Length);
        foreach (char c in text) b.Append(c switch { '\\' => "\\\\", '\t' => "\\t", '\n' => "\\n", '\r' => "\\r", _ => c.ToString() });
        return b.ToString();
    }

    static string Unesc(string text) {
        var b = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++) {
            char c = text[i];
            if (c != '\\' || i + 1 >= text.Length) { b.Append(c); continue; }
            char next = text[++i];
            b.Append(next switch { 't' => '\t', 'n' => '\n', 'r' => '\r', _ => next });
        }
        return b.ToString();
    }

    static string R(double value) => value.ToString("R", Inv);

    // gif, its original's record (0: none), where it was, the part, the upright size, the cut, the turn, the look, its numbers, the
    // spots, the choices, the words on it, and where it was asked for.
    static string GifLine(MovingRequest r, MadeHow how, long item) => string.Join("\t", "gif", item.ToString(Inv), Esc(r.Source), R(r.Part.StartMs), R(r.Part.EndMs),
        r.Width.ToString(Inv), r.Height.ToString(Inv), R(r.Crop.X), R(r.Crop.Y), R(r.Crop.Width), R(r.Crop.Height), R(r.Turn), r.Adjust.KeyText(),
        r.Adjust.Numbers?.ToStored() ?? "", Esc(r.Spots.Text), Esc(r.Options.ToStored()), Esc(r.Options.Text), ((int)how).ToString(Inv));

    // cut, its original's record (0: none), where it was, the part, and whether it is made again exactly.
    // (And, last, what goes after the original's name when it is not the part's start time.)
    static string CutLine(string source, Part part, CutHow how, long item, string ending = "", SubtitleBurn? burn = null) =>
        string.Join("\t", "cut", item.ToString(Inv), Esc(source), R(part.StartMs), R(part.EndMs), HowText(how)) + (ending.Length > 0 || burn != null ? "\t" + Esc(ending) : "") + BurnText(burn);

    // (The subtitles drawn in go last on a line, when there are any.)
    static string BurnText(SubtitleBurn? burn) => burn == null ? "" : "\tb:" + Esc(burn.ToStored());

    // How a cut or a new video is made, in the list of what waits: "0" copied, "1" made again whole, "2" quick and exact.
    static string HowText(CutHow how) => how switch { CutHow.Exact => "1", CutHow.Quick => "2", _ => "0" };
    static CutHow HowOf(string text) => text switch { "1" => CutHow.Exact, "2" => CutHow.Quick, _ => CutHow.Copy };

    static bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, Inv, out value) && double.IsFinite(value);

    // Whenever what is on the line changed: written behind (one writing at a time; the last one writes what is there then).
    void KeepWaiting() {
        if (closed || leaving || !Volatile.Read(ref waitingRead)) return;
        if (Interlocked.Exchange(ref waitingWrite, 1) == 1) return;
        _ = Task.Run(() => {
            Volatile.Write(ref waitingWrite, 0);
            WriteWaiting();
        });
    }

    void WriteWaiting() {
        lock (waitingGate) {
            if (closed || leaving || !waitingRead || !canWrite) return;
            PutWaiting(WaitingText());
        }
    }

    // What the list says now: from memory only (under its lock).
    string WaitingText() {
        var lines = new List<string>();
        var entries = Line.Snapshot();
        var now = entries.Where(e => e.Stored != null && !e.Job.Stop.IsCancellationRequested && Jobs.Find(e.Id)?.IsOpen == true).ToList();
        if (Line.HeldAll || heldBefore) {
            if (now.Count + waitingBefore.Count > 0 || entries.Any(e => !e.Asked && !e.Job.Stop.IsCancellationRequested)) lines.Add("held");
        }
        lines.AddRange(waitingBefore);
        lines.AddRange(now.Select(e => e.Stored!));
        return lines.Count == 0 ? "" : WaitingHead + "\n" + string.Join("\n", lines) + "\n";
    }

    // The list written as it says, unless it says that already (under its lock).
    void PutWaiting(string text) {
        if (text == waitingWritten) return;
        string temp = WaitingFile + ".new";
        try {
            if (text.Length == 0) File.Delete(WaitingFile);
            else {
                File.WriteAllText(temp, text);
                File.Move(temp, WaitingFile, overwrite: true);
            }
            waitingWritten = text;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(problem);
            try { File.Delete(temp); } catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { }
        }
    }

    // What the last run left: read when the tools are there, before anything else comes to the line.
    void ReadWaiting() {
        lock (waitingGate) {
            if (waitingRead || !canWrite) return;
            try {
                if (File.Exists(WaitingFile)) {
                    string text = File.ReadAllText(WaitingFile);
                    waitingWritten = text;
                    foreach (string line in text.Split('\n')) {
                        string one = line.TrimEnd('\r');
                        if (one.Length == 0 || one.StartsWith('#')) continue;
                        if (one == "held") heldBefore = true;
                        else waitingBefore.Add(one);
                    }
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            waitingRead = true;
        }
    }

    /// <summary>... and comes back to the line once the drives have answered (one whose drive is not plugged in waits on the line, saying
    /// so, until it is). What can't be read of it is left out.</summary>
    internal void ResumeMakings() {
        if (closed) return;
        // (Under the list's lock: what is written meanwhile has each of them once, from the last run or on the line.)
        lock (waitingGate) {
            if (heldBefore) Line.Restore(true);
            if (waitingBefore.Count == 0) { heldBefore = false; return; }
            bool tools = Moving != null;
            foreach (string one in waitingBefore) {
                if (!tools && !one.StartsWith("jpg\t", StringComparison.Ordinal)) continue;
                try { Resume(one.Split('\t')); }
                catch (Exception problem) { ErrorLog.Quiet(problem); }
            }
            if (tools) waitingBefore.Clear();
            else waitingBefore.RemoveAll(one => one.StartsWith("jpg\t", StringComparison.Ordinal));
            if (waitingBefore.Count == 0) heldBefore = false;
        }
        KeepWaiting();
    }

    void Resume(string[] p) {
        if (p.Length < 2 || !long.TryParse(p[1], NumberStyles.None, Inv, out long item)) return;
        if (p[0] == "jpg") { ResumeExport(p, item); return; }
        // A new video without parts taken out, with picked parts joined, or with only a box kept, and videos joined (Catalog.Edit.cs).
        SubtitleBurn? burn = null;
        if (p.Length > 1 && p[^1].StartsWith("b:", StringComparison.Ordinal)) {
            // A missing subtitle snapshot still counts as a request. Report its loss and keep the original.
            burn = SubtitleBurn.Parse(Unesc(p[^1][2..])) ?? new SubtitleBurn();
            p = p[..^1];
        }
        if (p[0] == "edit") { ResumeEdit(p, item, burn); return; }
        if (p[0] == "parts") { ResumeParts(p, item, burn); return; }
        if (p[0] == "join") { ResumeJoin(p); return; }
        if (p[0] == "autocover" && p.Length is 5 or 6 or 7) {
            string source = Unesc(p[2]);
            if (source.Length == 0 || !int.TryParse(p[3], NumberStyles.None, Inv, out int count)) return;
            QueueAutoCoverOne(source, count, p[4] == "1", item, kept: true, straight: p.Length >= 6 && p[5] == "1", checkpoint: p.Length == 7 ? p[6] : null);
            return;
        }
        if (p[0] == "cut" && p.Length is 6 or 7) {
            string source = Unesc(p[2]);
            if (source.Length == 0 || !Number(p[3], out double a) || !Number(p[4], out double b) || a < 0 || b <= a) return;
            var part = new Part(a, b);
            CutPart(source, part, HowOf(p[5]), null, null, item, kept: true, p.Length == 7 ? Unesc(p[6]) : "", burn).ContinueWith(task => {
                var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
                if (!closed) CutResumed?.Invoke(source, part, outcome);
            }, TaskScheduler.Default);
            return;
        }
        if (p[0] != "gif" || p.Length != 18) return;
        string from = Unesc(p[2]);
        if (from.Length == 0 || !Number(p[3], out double start) || !Number(p[4], out double end) || start < 0 || end <= start) return;
        if (!int.TryParse(p[5], NumberStyles.None, Inv, out int width) || !int.TryParse(p[6], NumberStyles.None, Inv, out int height) || width <= 0 || height <= 0) return;
        if (!Number(p[7], out double x) || !Number(p[8], out double y) || !Number(p[9], out double w) || !Number(p[10], out double h) || w <= 0 || h <= 0) return;
        if (!Number(p[11], out double turn) || !AdjustValues.TryParse(p[12], out var adjust)) return;
        if (!int.TryParse(p[17], NumberStyles.None, Inv, out int howNumber) || !Enum.IsDefined((MadeHow)howNumber)) return;
        if (p[13].Length > 0) adjust = adjust with { Numbers = LightNumbers.Parse(p[13]) };
        var options = MovingOptions.Parse(Unesc(p[15]), new MovingOptions()) with { Text = Unesc(p[16]) };
        var request = new MovingRequest {
            Source = from, Part = new Part(start, end), Width = width, Height = height, Crop = new CropFraction(x, y, w, h),
            Turn = turn, Adjust = adjust, Spots = AdjustSpots.Parse(Unesc(p[14])), Options = options,
        };
        SaveMoving(request, null, null, (MadeHow)howNumber, null, item, kept: true).ContinueWith(task => {
            var (file, problem, over) = task.IsCompletedSuccessfully ? task.Result : (null, "", 0);
            if (!closed) GifResumed?.Invoke(file, problem, over, options);
        }, TaskScheduler.Default);
    }
}
