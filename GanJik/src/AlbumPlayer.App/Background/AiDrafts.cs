using System.IO;
using System.Text.Json;
using AlbumPlayer.Core;
using Avalonia.Threading;

namespace AlbumPlayer.App.Background;

// A draft is a local selection. It carries neither executable work nor permission to send anything.
internal sealed record AiDraft(Guid Id, AiSource Source, bool Selected, BatchTask? Work = null);

internal sealed class AiDrafts {
    readonly string file;
    readonly Lock gate = new();
    AiDraft[] rows = [];
    bool writing, dirty;
    volatile bool unreadable, failed;
    Task saved;
    internal Task Ready { get; }
    internal Task Saved { get { lock (gate) return saved; } }
    internal bool Error => unreadable || failed;
    internal bool CanRetry => failed && !unreadable;
    internal event Action? Changed;
    internal AiDraft[] Snapshot { get { lock (gate) return rows; } }

    internal AiDrafts(string root) {
        file = Path.Combine(root, "ai-queue.json");
        saved = Ready = Task.Run(() => {
            try {
                var read = JsonSerializer.Deserialize(File.ReadAllBytes(file), AiJson.Default.AiDraftArray) ?? throw new InvalidDataException();
                if (read.Any(x => x?.Source == null || x.Id == Guid.Empty || string.IsNullOrEmpty(x.Source.Identity) ||
                    !Path.IsPathFullyQualified(x.Source.Path) || FileKinds.Of(x.Source.Path) is not (MediaKind.Photo or MediaKind.Video))
                    || read.DistinctBy(x => x.Id).Count() != read.Length) throw new InvalidDataException();
                lock (gate) rows = read.Select(d => d.Work is { } task && !task.Supported() ? d with { Work = null, Selected = false } : d).ToArray();
            } catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { }
            catch (Exception ex) { unreadable = true; ErrorLog.Quiet(ex); }
        });
    }

    // Mutations run on the screen thread after Ready. Each changes the latest list, never a window's old copy.
    internal int Add(IEnumerable<AiSource> items, BatchTask? work = null) {
        var existing = Snapshot;
        var paths = existing.Select(x => x.Source.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = existing.Select(x => x.Source.Identity).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = items.Where(x => paths.Add(x.Path) && ids.Add(x.Identity))
            .Select(x => new AiDraft(Guid.NewGuid(), x, true, work)).ToArray();
        if (added.Length > 0) Replace([..existing, ..added]);
        return added.Length;
    }

    internal void Assign(HashSet<Guid> ids, BatchTask? work) =>
        Replace(Snapshot.Select(x => ids.Contains(x.Id) ? x with { Work = work } : x).ToArray());
    internal void Select(HashSet<Guid> ids, bool selected) =>
        Replace(Snapshot.Select(x => ids.Contains(x.Id) ? x with { Selected = selected } : x).ToArray());
    internal void Remove(HashSet<Guid> ids) => Replace(Snapshot.Where(x => !ids.Contains(x.Id)).ToArray());
    internal void Move(Guid id, int by) {
        var next = Snapshot.ToArray();
        int i = Array.FindIndex(next, x => x.Id == id), j = i + Math.Sign(by);
        if (i < 0 || j < 0 || j >= next.Length) return;
        (next[i], next[j]) = (next[j], next[i]);
        Replace(next);
    }

    void Replace(AiDraft[] next) {
        if (!Ready.IsCompleted || unreadable) throw new InvalidOperationException();
        lock (gate) {
            rows = next;
            dirty = true;
            if (!writing) {
                writing = true;
                saved = Task.Run(Write);
            }
        }
        Changed?.Invoke();
    }

    internal void RetrySave() => Replace(Snapshot);
    void Write() {
        while (true) {
            AiDraft[] values;
            lock (gate) {
                if (!dirty) { writing = false; break; }
                dirty = false;
                values = rows;
            }
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(values, AiJson.Default.AiDraftArray));
                File.Move(file + ".tmp", file, true);
                failed = false;
            } catch (Exception ex) { failed = true; ErrorLog.Quiet(ex); }
        }
        Dispatcher.UIThread.Post(() => Changed?.Invoke());
    }

    internal static (List<AiSource> Files, int Missing, int Folders) Collect(string[] paths, bool recursive, CancellationToken stop) {
        var found = new List<AiSource>();
        int missing = 0, folders = 0;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(paths.Reverse());
        while (pending.TryPop(out var path)) {
            stop.ThrowIfCancellationRequested();
            try {
                if (path.Length == 2 && path[1] == ':') path += "\\";
                if (!Path.IsPathFullyQualified(path)) { missing++; continue; }
                path = Path.GetFullPath(path);
                var attributes = File.GetAttributes(path);
                if (attributes.HasFlag(FileAttributes.Directory)) {
                    if (attributes.HasFlag(FileAttributes.ReparsePoint)) { missing++; continue; }
                    if (!visited.Add(path)) continue;
                    ++folders;
                    var children = new List<string>();
                    var files = new List<string>();
                    foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos()) {
                        stop.ThrowIfCancellationRequested();
                        if ((item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        if (item is DirectoryInfo) { if (recursive) children.Add(item.FullName); }
                        else if (FileKinds.Of(item.Name) is MediaKind.Photo or MediaKind.Video) files.Add(item.FullName);
                    }
                    children.Sort(NaturalNameComparer.Instance);
                    files.Sort(NaturalNameComparer.Instance);
                    for (int i = children.Count - 1; i >= 0; --i) pending.Push(children[i]);
                    for (int i = files.Count - 1; i >= 0; --i) pending.Push(files[i]);
                } else if (FileKinds.Of(path) is MediaKind.Photo or MediaKind.Video && AiSource.Read(path) is { } source) found.Add(source);
                else missing++;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { missing++; }
        }
        return (found, missing, folders);
    }
}
