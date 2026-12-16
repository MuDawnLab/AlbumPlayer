using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

// Stored as numbers in the job history: keep every value. Records of retired operations are skipped on load.
internal enum AiOperation { Both = 0, Listen = 1, Translate = 2, Edit = 3, Korean = 4, English = 5, Polish = 6, HearEnglish = 7,
    Restore = 11, Enlarge = 12, Smooth = 13, Voice = 14, Summary = 15, VideoErase = 20, VideoScale = 21,
}

internal sealed record SubtitleProgress(string? SpeechModel, string? TranslationModel, string? Target, int SpeechRequests,
    bool OriginalComplete, int Lines, int Translated, int Resumed) {
    public string Describe() => string.Join(" · ", new[] {
        OriginalComplete ? L.PF("원문 {0}줄 완료", "Original complete, {0} lines", Lines) :
            L.PF("원문 {0}줄", "Original {0} lines", Lines),
        SpeechModel == null ? null : SpeechModel + L.PF(" 요청 {0}회", " · {0} requests", SpeechRequests),
        Target == null ? null : L.PF("번역 {0}/{1}줄", "Translation {0}/{1} lines", Translated, Lines) + " " + TranslationModel,
        Resumed == 0 ? null : L.PF("기존 번역 {0}줄 유지", "Kept {0} translated lines", Resumed)
    }.OfType<string>());
}

// Never serialize a request, provider response, key, transcript or message from a child process.
internal sealed record AiRecord(Guid Id, string Source, AiOperation Operation, string Title,
    DateTimeOffset Started, JobPhase Phase, double Progress, long Seconds) {
    public AiEstimate? Estimate { get; init; }
    public SubtitleProgress? Subtitles { get; init; }
    public ReviewResult Review { get; init; }
    public AiServiceIssue Issue { get; init; }
    public string? Original { get; init; }
    public ClipRange? Range { get; init; }
    public AiSource? Input { get; init; }
    public AiSource? Output { get; init; }
    public string? Target { get; init; }
    public string? Model { get; init; }
    public string? SpeechProvider { get; init; }
    public string? TranslationProvider { get; init; }
    public string? SpeechModel { get; init; }
    public string? TranslationModel { get; init; }
    public string? Language { get; init; }
    public int? FramesPerSecond { get; init; }
    public VideoPlan? Video { get; init; }
    public AiSource? Linked { get; init; }
    public bool UnreadProblem { get; init; }
    [JsonIgnore] public bool CanRetry => (Operation is AiOperation.Korean or AiOperation.English or AiOperation.Polish || Operation.TaskFor() != null) && !Active && Phase != JobPhase.Done && (Output == null || Subtitles != null);
    [JsonIgnore] public long Job { get; init; }
    [JsonIgnore] public string[] Lines { get; init; } = [];
    [JsonIgnore] public bool Active => Job != 0 && Phase is JobPhase.Running or JobPhase.Waiting;
    [JsonIgnore] public bool HasResultNotice => Operation is not (AiOperation.Edit or AiOperation.VideoErase or AiOperation.VideoScale);
}

[JsonSerializable(typeof(AiRecord[]))]
[JsonSerializable(typeof(AiDraft[]))]
internal partial class AiJson : JsonSerializerContext { }

internal sealed class AiHistory {
    readonly Lock gate = new();
    readonly JobRegistry jobs;
    readonly Dictionary<long, AiRecord> current = new();
    AiRecord[] previous = [];
    readonly string file;
    Task saving;
    bool dirty, writing;
    public bool StorageError { get; private set; }
    internal event Action<AiRecord[]>? Finished;
    internal event Action? AttentionChanged;
    internal void RestoreAttention() => AttentionChanged?.Invoke();
    readonly Dictionary<long, ResultGroup> groups = new();

    // A file may finish while the caller is still submitting others. Close enrollment before reporting the group.
    internal sealed class ResultGroup(AiHistory owner) : IDisposable {
        readonly List<long> ids = [];
        bool closed;
        int remaining;
        internal void Add(long id) {
            owner.groups.Add(id, this);
            ids.Add(id);
            remaining++;
        }
        internal void End() { remaining--; Publish(); }
        public void Dispose() {
            lock (owner.gate) { closed = true; Publish(); }
        }
        void Publish() {
            if (!closed || remaining != 0 || ids.Count == 0) return;
            var rows = ids.Select(i => owner.current.GetValueOrDefault(i)).OfType<AiRecord>().ToArray();
            ids.Clear();
            if (rows.Length > 0) owner.Report(rows);
        }
    }
    void Report(AiRecord[] rows) => Finished?.Invoke(rows);

    public AiHistory(string root, JobRegistry jobs) {
        this.jobs = jobs;
        file = Path.Combine(root, "ai-history.json");
        jobs.Updated += Update;
        saving = Task.Run(() => {
            try {
                if (!File.Exists(file)) return;
                var data = JsonSerializer.Deserialize(File.ReadAllBytes(file), AiJson.Default.AiRecordArray) ?? [];
                lock (gate) {
                    previous = data.Where(x => x != null && !string.IsNullOrWhiteSpace(x.Source) && x.Title != null && Enum.IsDefined(x.Operation)).ToArray();
                }
            } catch (Exception ex) { StorageError = true; ErrorLog.Quiet(ex); }
        });
    }

    public Task Saved { get { lock (gate) return saving; } }
    public AiRecord[] Snapshot() { lock (gate) return [.. current.Values, .. previous]; }
    public void Acknowledge(Guid id) {
        lock (gate) {
            if (current.Values.FirstOrDefault(r => r.Id == id && r.UnreadProblem) is { } row)
                current[row.Job] = row with { UnreadProblem = false };
            else {
                int index = Array.FindIndex(previous, r => r.Id == id && r.UnreadProblem);
                if (index < 0) return;
                previous[index] = previous[index] with { UnreadProblem = false };
            }
            Save();
        }
        AttentionChanged?.Invoke();
    }
    internal bool HasResultNotice(long id) {
        lock (gate) return current.TryGetValue(id, out var row) && row.HasResultNotice;
    }
    public void StopAll() {
        foreach (var row in Snapshot()) if (row.Active) jobs.Cancel(row.Job);
    }

    internal static IEnumerable<AiRecord> Latest(IEnumerable<AiRecord> rows) =>
        rows.OrderByDescending(r => r.Started).DistinctBy(r =>
            ((r.Input?.Identity ?? r.Source).ToUpperInvariant(), r.Operation, r.Range, r.Subtitles?.Target ?? r.Language));

    public void ClearFinished() {
        lock (gate) {
            previous = [];
            foreach (var id in current.Where(x => !x.Value.Active).Select(x => x.Key).ToArray()) current.Remove(id);
            Save();
        }
        AttentionChanged?.Invoke();
    }

    public JobRegistry.Handle? Begin(string path, AiOperation op, string title, string doing, ClipRange? range = null, AiSource? input = null, ResultGroup? results = null) {
        lock (gate) {
            if (current.Values.Any(x => x.Active && x.Operation == op &&
                (StringComparer.OrdinalIgnoreCase.Equals(x.Source, path) || input != null &&
                 StringComparer.OrdinalIgnoreCase.Equals(x.Input?.Identity, input.Identity)) && x.Range == range)) return null;
            var job = jobs.Start(JobKind2.Make, title, doing: doing);
            Track(job, path, op, range, input, results);
            return job;
        }
    }

    public void Track(JobRegistry.Handle job, string source, AiOperation operation, ClipRange? range = null, AiSource? input = null, ResultGroup? results = null) {
        lock (gate) {
            if (jobs.Find(job.Id) is not { } state) return;
            current[job.Id] = new(Guid.NewGuid(), source, operation, state.Title, DateTimeOffset.Now, state.Phase, state.Progress, 0) {
                Job = job.Id, Range = range, Input = input };
            results?.Add(job.Id);
            Save();
            Update(job.Id);
        }
    }


    public void SubtitleState(long id, SubtitleProgress progress) {
        lock (gate) {
            if (current.TryGetValue(id, out var item)) current[id] = item with { Subtitles = progress };
        }
    }

    public void Estimate(long id, AiEstimate estimate) {
        lock (gate) {
            if (current.TryGetValue(id, out var item)) current[id] = item with { Estimate = estimate };
        }
    }

    public void Details(long id, Func<AiRecord,AiRecord> set) {
        lock (gate) {
            if (!current.TryGetValue(id, out var item)) return;
            current[id] = set(item);
            Save();
        }
    }

    public void LinkedOutput(Guid id, AiSource output, bool moved = false) {
        AiRecord Relocate(AiRecord item) => moved ? item with { Output = output } : item with { Linked = output };
        lock (gate) {
            var index = Array.FindIndex(previous, r => r.Id == id);
            if (index >= 0) previous[index] = Relocate(previous[index]);
            else if (current.Values.FirstOrDefault(r => r.Id == id) is { } row) current[row.Job] = Relocate(row);
            Save();
        }
    }

    public void RecordedOutput(long id, AiSource output) {
        lock (gate) {
            if (!current.TryGetValue(id, out var item)) return;
            current[id] = item with { Output = output };
            Save();
        }
    }

    void Update(long id) {
        lock (gate) {
            if (!current.TryGetValue(id, out var row) || jobs.Find(id) is not { } info) return;
            var lines = row.Lines;
            var text = info.Error.Length > 0 ? info.Error : info.Detail.Length > 0 ? info.Detail : info.Doing;
            if (text.Length > 0 && (lines.Length == 0 || !lines[^1].AsSpan(Math.Min(9, lines[^1].Length)).SequenceEqual(text)))
                lines = [.. lines.TakeLast(99), $"{DateTime.Now:HH:mm:ss} {text}"];
            current[id] = row with { Phase = info.Phase, Progress = info.Progress, Lines = lines,
                Seconds = Math.Max(0, ((info.IsOpen ? Environment.TickCount64 : info.EndedAt) - info.StartedAt) / 1000) };
            if (row.Active && !info.IsOpen) {
                var terminal = current[id];
                if (terminal.HasResultNotice && Windows.AiCompletion.NeedsAttention(terminal)) {
                    current[id] = terminal with { UnreadProblem = true };
                    if (groups.ContainsKey(id)) AttentionChanged?.Invoke();
                }
                if (groups.Remove(id, out var group)) group.End();
                else Report([current[id]]);
            }
            if (row.Phase != info.Phase || !info.IsOpen) Save();
        }
    }

    // Serialize snapshots in order. A later mutation while writing needs just one more snapshot.
    void Save() {
        dirty = true;
        if (writing) return;
        writing = true;
        var before = saving;
        saving = Task.Run(async () => {
            await before.ConfigureAwait(false);
            while (true) {
                AiRecord[] data;
                lock (gate) {
                    if (!dirty) { writing = false; return; }
                    dirty = false;
                    data = Snapshot();
                }
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(data, AiJson.Default.AiRecordArray));
                    File.Move(file + ".tmp", file, true);
                    StorageError = false;
                } catch (Exception ex) { StorageError = true; ErrorLog.Quiet(ex); }
            }
        });
    }
}
