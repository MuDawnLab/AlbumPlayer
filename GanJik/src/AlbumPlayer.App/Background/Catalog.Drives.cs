using System.Collections.Concurrent;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

// How much room is left on the drives. A sleeping drive is never woken for it: what was seen last is shown, and the
// drive is asked again only right after something else has used it, and while the queue is sending files to or from it.
public sealed partial class Catalog {
    const string SpaceKey = "driveSpace.";
    readonly ConcurrentDictionary<long, DriveSpace> spaces = new();
    readonly ConcurrentDictionary<long, byte> spaceAsking = new();
    readonly ConcurrentDictionary<long, long> spaceAskedTick = new(), spaceSavedTick = new();
    readonly HashSet<long> sending = new();      // the drive timer's thread only
    UiSignal? spaceSignal;

    /// <summary>How much room some drive has is known anew. Raised on the screen thread.</summary>
    public event Action? SpaceChanged;

    /// <summary>The room on one drive, asked now. Only used on a drive that was just used, so it is awake.</summary>
    public Func<string, (long Free, long Total)?> ReadSpace { get; set; } = Volumes.Space;

    /// <summary>The room a drive has, as it was seen last (perhaps in an earlier run); null when it never was.</summary>
    public DriveSpace? SpaceOf(long volumeId) {
        if (spaces.TryGetValue(volumeId, out var known)) return known;
        return DriveSpace.Parse(AppState.Settings.Ui(SpaceKey + volumeId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    void StartSpace() => spaceSignal = new UiSignal(() => SpaceChanged?.Invoke());

    // The drives have answered: what they said about their room is taken in, without asking again.
    void NoteSpaces(VolumeTable table) {
        foreach (var (record, drive) in table.PluggedIn)
            if (drive.FreeBytes >= 0) NoteSpace(record.Id, drive.FreeBytes, drive.TotalBytes);
        // One that has left keeps what was seen last.
        foreach (long id in spaces.Keys) if (!table.IsPluggedIn(id)) SaveSpace(id, always: true);
    }

    void NoteSpace(long id, long free, long total) {
        if (total <= 0 || free < 0 || free > total) return;
        spaces.TryGetValue(id, out var before);
        spaces[id] = new DriveSpace(free, total, DateTime.UtcNow.Ticks);
        SaveSpace(id, always: before == null);
        if (before == null || before.Free != free || before.Total != total) spaceSignal?.Raise();
    }

    void SaveSpace(long id, bool always) {
        if (!canWrite || !spaces.TryGetValue(id, out var space)) return;
        long now = Environment.TickCount64;
        if (!always && spaceSavedTick.TryGetValue(id, out long last) && now - last < 30000) return;
        spaceSavedTick[id] = now;
        library.SaveSetting(AppSettings.UiPrefix + SpaceKey + id.ToString(System.Globalization.CultureInfo.InvariantCulture), space.ToStored())
            .ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
    }

    // Every two seconds, from the drives' timer.
    void SpaceTick() {
        var table = model.Volumes;
        var now = new HashSet<long>();
        if (files is { Running: true } engine)
            foreach (var batch in engine.Batches) {
                if (batch.State != AlbumPlayer.Files.BatchState.Running || batch.Files.Count == 0) continue;
                var file = batch.Files[Math.Min(batch.Position, batch.Files.Count - 1)];
                if (!file.Source.IsNetwork) now.Add(file.Source.VolumeId);
                if (!file.TargetFolder.IsNetwork) now.Add(file.TargetFolder.VolumeId);
            }
        foreach (var (record, drive) in table.PluggedIn) {
            // (And once more after the last file of a batch.)
            bool sends = now.Contains(record.Id) || sending.Contains(record.Id);
            long used = Disk.LastDone(drive.Letter + @":\");
            bool usedSince = used != 0 && used > spaceAskedTick.GetValueOrDefault(record.Id) && Environment.TickCount64 - used <= 5000;
            if (sends || usedSince) AskSpace(record, drive.Letter);
        }
        sending.Clear();
        sending.UnionWith(now);
    }

    void AskSpace(VolumeRecord record, string letter) {
        if (!spaceAsking.TryAdd(record.Id, 0)) return;
        spaceAskedTick[record.Id] = Environment.TickCount64;
        // Not on the drive's own line: asking must not count as the drive being used.
        _ = Task.Run(() => {
            try {
                // (Another disk may have come to this letter: its size tells.)
                if (ReadSpace(letter) is { } space && space.Total == record.TotalBytes) NoteSpace(record.Id, space.Free, space.Total);
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
            finally { spaceAsking.TryRemove(record.Id, out _); }
        });
    }

    /// <summary>For the checks: what the drives' timer does about room, done now.</summary>
    internal void SpaceTickForChecks() => SpaceTick();
    internal Task CheckChangedForChecks(string before, string now) => CheckChangedDrives(before, now);

    // ----- only what changed is asked -----

    static Dictionary<string, string> Entries(string signature) {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in signature.Split(';', StringSplitOptions.RemoveEmptyEntries)) map[part[..1]] = part;
        return map;
    }

    // A drive came, left or was swapped: only the letters that changed are asked. The others stay as they last
    // answered, so plugging one drive in or out does not wake the rest.
    async Task CheckChangedDrives(string before, string now) {
        var old = Entries(before);
        var map = Entries(now);
        var known = drives;
        var kept = known.Where(d => map.TryGetValue(d.Letter, out string? entry) && old.TryGetValue(d.Letter, out string? was) && was == entry).ToList();
        var ask = map.Where(p => !old.TryGetValue(p.Key, out string? was) || was != p.Value).Select(p => p.Key).ToList();
        var answers = await Task.WhenAll(ask.Select(letter => Task.Run(() => {
            try { return ReadDrive(letter); } catch (Exception problem) { ErrorLog.Quiet(problem); return null; }
        }))).ConfigureAwait(false);
        await ApplyDrives(kept.Concat(answers.Where(d => d != null).Select(d => d!)).ToList()).ConfigureAwait(false);
        // Folders on screen on a drive that came back are watched again.
        RestartWatches(ask);
        RefreshDevices();
    }
}
