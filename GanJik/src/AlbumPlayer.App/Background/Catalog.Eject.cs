using System.Collections.Concurrent;
using Avalonia.Threading;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

// Taking drives out. First the program lets go of the drive itself: what it watches, the pictures it is reading, the
// video that is on. Then Windows is asked. Nothing is forced, and "you can unplug it" is said only when Windows said
// yes. When it did not, everything goes on as it was.
public sealed partial class Catalog {
    readonly ConcurrentDictionary<string, EjectState> ejects = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, byte> ejectingLetters = new(StringComparer.OrdinalIgnoreCase);
    volatile IReadOnlyList<DriveDevice> devices = [];
    readonly UiSignal devicesSignal;
    int devicesAsking;

    /// <summary>The devices that can be taken out, or how taking one out stands, changed. Raised on the screen thread.</summary>
    public event Action? DevicesChanged;

    /// <summary>The devices that can be taken out. Asks Windows, not the drives. The checks put made-up ones here.</summary>
    public Func<IReadOnlyList<DriveDevice>> ReadDevices { get; set; } = DriveDevices.Read;
    /// <summary>Asks Windows to take a device out. The checks always put their own here.</summary>
    public Func<DriveDevice, EjectAnswer> EjectDevice { get; set; } = DriveDevices.Eject;
    /// <summary>Blinks a drive's activity LED with short read-only bursts (116-나). The checks put their own here.</summary>
    public Func<IReadOnlyList<string>, IEnumerable<string>?, CancellationToken, bool> BlinkDevice { get; set; } = DriveDevices.Blink;

    readonly Lock blinkGate = new();
    CancellationTokenSource? blinkStop;
    string? blinkingId;
    readonly ConcurrentDictionary<string, string> blinkNotes = new(StringComparer.OrdinalIgnoreCase);

    public string? BlinkingDeviceId { get { lock (blinkGate) return blinkingId; } }
    public string? BlinkNoteOf(string deviceId) => blinkNotes.GetValueOrDefault(deviceId);

    /// <summary>Starts or stops blinking a drive's activity light (116-나). Runs only when clicked; never writes.</summary>
    public void ToggleBlink(DriveDevice device) {
        lock (blinkGate) {
            if (string.Equals(blinkingId, device.Id, StringComparison.OrdinalIgnoreCase)) {
                StopBlinkLocked();
                blinkNotes.TryRemove(device.Id, out _);
                devicesSignal.Raise();
                return;
            }
        }
        if (ejects.TryGetValue(device.Id, out var ejectState) && ejectState.Phase is EjectPhase.Working or EjectPhase.Done) return;
        string? busy = BlinkBusy(device.Letters);
        if (busy != null) {
            blinkNotes[device.Id] = busy;
            devicesSignal.Raise();
            return;
        }
        var hints = HintFilesOn(device.Letters);
        CancellationTokenSource cts;
        lock (blinkGate) {
            StopBlinkLocked();
            blinkNotes.Clear();
            cts = new CancellationTokenSource();
            blinkStop = cts;
            blinkingId = device.Id;
            blinkNotes[device.Id] = DriveTexts.Blinking.Now;
        }
        devicesSignal.Raise();
        _ = Task.Run(() => {
            bool ok = false;
            try { ok = BlinkDevice(device.Letters, hints, cts.Token); }
            catch (OperationCanceledException) { }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            finally {
                bool cancelled = cts.IsCancellationRequested;
                lock (blinkGate) {
                    if (ReferenceEquals(blinkStop, cts)) {
                        blinkStop = null;
                        blinkingId = null;
                        if (cancelled || ok) blinkNotes.TryRemove(device.Id, out _);
                        else blinkNotes[device.Id] = DriveTexts.BlinkNoFile.Now;
                    }
                }
                cts.Dispose();
                devicesSignal.Raise();
            }
        });
    }

    public void StopBlink(string? deviceId = null) {
        bool changed = false;
        lock (blinkGate) {
            if (deviceId == null || string.Equals(blinkingId, deviceId, StringComparison.OrdinalIgnoreCase)) {
                if (blinkingId != null) {
                    blinkNotes.TryRemove(blinkingId, out _);
                    StopBlinkLocked();
                    changed = true;
                }
            }
            if (deviceId == null && !blinkNotes.IsEmpty) { blinkNotes.Clear(); changed = true; }
        }
        if (changed) devicesSignal.Raise();
    }

    void StopBlinkLocked() {
        try { blinkStop?.Cancel(); } catch (ObjectDisposedException) { }
        blinkStop = null;
        blinkingId = null;
    }

    string? BlinkBusy(IReadOnlyList<string> letters) {
        var now = model;
        if (files is { } engine) {
            var ids = now.Volumes.PluggedIn.Where(p => letters.Contains(p.Drive.Letter, StringComparer.OrdinalIgnoreCase)).Select(p => p.Record.Id).ToHashSet();
            foreach (var batch in engine.Batches) {
                if (batch.State is not (BatchState.Waiting or BatchState.Running)) continue;
                if (batch.Files.Any(f => !f.Ended && (ids.Contains(f.Source.VolumeId) || ids.Contains(f.TargetFolder.VolumeId)))) return DriveTexts.BlinkBusySending.Now;
            }
        }
        if (going.Keys.Any(path => On(letters, path))) return DriveTexts.BlinkBusySending.Now;
        if (Dispatcher.UIThread.CheckAccess()) {
            if (ViewerWindows.Open_.Any(w => w.Engine != null && w.Status.Motion && !w.Status.Paused && !w.Status.Failed && On(letters, w.Status.Item?.Path)))
                return DriveTexts.BlinkBusyPlaying.Now;
        }
        return null;
    }

    List<string> HintFilesOn(IReadOnlyList<string> letters) {
        var found = new List<string>();
        var now = model;
        foreach (var item in now.Items) {
            if (now.PathOf(item) is { } path && On(letters, path)) {
                found.Add(path);
                if (found.Count >= 5) break;
            }
        }
        return found;
    }

    public IReadOnlyList<DriveDevice> Devices => devices;
    public DriveDevice? DeviceOf(string letter) => devices.FirstOrDefault(d => d.Letters.Contains(letter, StringComparer.OrdinalIgnoreCase));
    public IReadOnlyCollection<EjectState> Ejects => ejects.Values.ToList();
    public EjectState? EjectOf(string deviceId) => ejects.GetValueOrDefault(deviceId);

    /// <summary>What a device is called: the names of the drives on it.</summary>
    public string NameOf(DriveDevice device) => string.Join(", ", device.Letters.Select(letter =>
        DriveTexts.Name(drives.FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase))?.Label ?? "", letter)));

    /// <summary>Has the devices looked up again, behind.</summary>
    public void RefreshDevices() {
        if (closed || Interlocked.Exchange(ref devicesAsking, 1) != 0) return;
        _ = Task.Run(() => {
            try {
                var now = ReadDevices();
                // What was taken out and is plugged in again begins anew.
                bool changed = false;
                foreach (var device in now)
                    if (ejects.TryGetValue(device.Id, out var state) && state.Phase == EjectPhase.Done && ejectGone.ContainsKey(device.Id)) {
                        changed |= ejects.TryRemove(device.Id, out _);
                        ejectGone.TryRemove(device.Id, out _);
                    }
                foreach (var state in ejects.Values)
                    if (state.Phase == EjectPhase.Done && now.All(d => d.Id != state.Id)) ejectGone[state.Id] = 0;
                var before = devices;
                changed |= now.Count != before.Count || now.Where((d, i) => !d.Same(before[i])).Any();
                devices = now;
                changed |= SeeGuide(now);
                if (changed) devicesSignal.Raise();
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
            finally { Volatile.Write(ref devicesAsking, 0); }
        });
    }

    // ----- a drive connected slowly: what to try, one thing at a time -----

    readonly Lock guideGate = new();
    volatile SpeedGuide? guide;

    /// <summary>What the person is trying with a drive that is connected slowly; null when nothing. It goes on while
    /// the list is closed.</summary>
    public SpeedGuide? Guide => guide;

    public void StartGuide(DriveDevice device) {
        var disks = drives.Where(d => device.Letters.Contains(d.Letter, StringComparer.OrdinalIgnoreCase)).Select(d => (d.Serial, d.TotalBytes)).ToList();
        lock (guideGate) guide = new SpeedGuide { DeviceId = device.Id, Disks = disks, Name = NameOf(device) };
        devicesSignal.Raise();
    }

    public void NextInGuide() { lock (guideGate) guide = guide?.Next(); devicesSignal.Raise(); }
    public void EndGuide() { lock (guideGate) guide = null; devicesSignal.Raise(); }

    // Is the drive there, and how is it connected now? It may have another letter, and at another port another name.
    bool SeeGuide(IReadOnlyList<DriveDevice> now) {
        lock (guideGate) {
            if (guide is not { } before) return false;
            var known = drives;
            var device = now.FirstOrDefault(d => string.Equals(d.Id, before.DeviceId, StringComparison.OrdinalIgnoreCase)) ??
                now.FirstOrDefault(d => known.Any(k => d.Letters.Contains(k.Letter, StringComparer.OrdinalIgnoreCase) && before.Disks.Contains((k.Serial, k.TotalBytes))));
            guide = before.See(device?.Speed);
            return !Equals(guide, before);
        }
    }

    // Taken out, and seen to be away since.
    readonly ConcurrentDictionary<string, byte> ejectGone = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The list was closed: what is over and done is not shown the next time.</summary>
    public void ForgetEnded() {
        StopBlink();
        foreach (var state in ejects.Values) if (state.Phase != EjectPhase.Working) ejects.TryRemove(state.Id, out _);
    }

    void Set(EjectState state) {
        ejects[state.Id] = state;
        devicesSignal.Raise();
    }

    /// <summary>Takes a device out, on its own: another one that takes long is not waited for. The answer is also in
    /// <see cref="EjectOf"/>.</summary>
    public Task<EjectState> Eject(DriveDevice device) {
        StopBlink(device.Id);
        string name = NameOf(device);
        var working = new EjectState(device.Id, device.Letters, name, EjectPhase.Working);
        // (Pressed twice.)
        if (ejects.TryGetValue(device.Id, out var already) && already.Phase == EjectPhase.Working) return Task.FromResult(already);
        Set(working);
        return Task.Run(async () => {
            EjectState end;
            try { end = await EjectNow(device, working).ConfigureAwait(false); }
            catch (Exception problem) { ErrorLog.Quiet(problem); end = working with { Phase = EjectPhase.Failed, Why = DriveTexts.EjectRefused.Now }; }
            Set(end);
            return end;
        });
    }

    static bool On(IReadOnlyList<string> letters, string? path) =>
        path is { Length: >= 2 } && path[1] == ':' && letters.Contains(path[..1], StringComparer.OrdinalIgnoreCase);

    // Why the device must not be taken out now; null when nothing speaks against it.
    string? Busy(IReadOnlyList<string> letters) {
        var now = model;
        if (files is { } engine) {
            var ids = now.Volumes.PluggedIn.Where(p => letters.Contains(p.Drive.Letter, StringComparer.OrdinalIgnoreCase)).Select(p => p.Record.Id).ToHashSet();
            foreach (var batch in engine.Batches) {
                if (batch.State is not (BatchState.Waiting or BatchState.Running)) continue;
                if (batch.Files.Any(f => !f.Ended && (ids.Contains(f.Source.VolumeId) || ids.Contains(f.TargetFolder.VolumeId)))) return DriveTexts.EjectSending.Now;
            }
        }
        if (going.Keys.Any(path => On(letters, path))) return DriveTexts.EjectSending.Now;
        // A window that makes a thumbnail or a moving picture may hold work that is not saved: it is never closed for this.
        if (letters.Any(letter => Guard.HoldsUnder(letter + @":\"))) return DriveTexts.EjectMaking.Now;
        if (similar is { } search && (search.Busy || search.Working) && search.Folders.Any(f => On(letters, f))) return DriveTexts.EjectSimilar.Now;
        bool scanning;
        lock (scanGate) scanning = scanRunning;
        return scanning ? DriveTexts.EjectScanning.Now : null;
    }

    async Task<EjectState> EjectNow(DriveDevice device, EjectState working) {
        EjectState Failed(string why, EjectAnswer? answer = null) => working with { Phase = EjectPhase.Failed, Why = why, Answer = answer };
        var letters = device.Letters;
        if (Busy(letters) is { } busy) return Failed(busy);
        // The windows that are open are the screen's: asked there.
        if (await Dispatcher.UIThread.InvokeAsync(() => OpenWindowOn(letters)) is { } open) return Failed(open);
        var roots = letters.Select(l => l + @":\").ToList();
        foreach (string letter in letters) ejectingLetters[letter] = 0;
        var viewers = new List<ViewerWindow>();
        bool done = false;
        try {
            // No new work for the drive begins, and what is being read now is waited for.
            foreach (string root in roots) { Disk.Hold(root); Tiles.HoldLine(root); }
            foreach (var watch in watches.Values) if (On(letters, watch.Path)) StopWatching(watch);
            var (ok, held) = await Dispatcher.UIThread.InvokeAsync(() => LetGoInViewers(letters));
            viewers = held;
            if (!await ok.ConfigureAwait(false)) return Failed(DriveTexts.EjectSubtitle.Now);
            // (A drive that was asleep may take a while to finish what it is reading.)
            for (int waited = 0; waited < 20000 && roots.Any(r => Disk.Running(r) || Tiles.Running(r)); waited += 50) await Task.Delay(50).ConfigureAwait(false);
            if (roots.Any(r => Disk.Running(r) || Tiles.Running(r))) return Failed(DriveTexts.EjectReading.Now);
            // (Work that came up meanwhile.)
            if (Busy(letters) is { } late) return Failed(late);
            try { if (On(letters, Environment.CurrentDirectory)) Environment.CurrentDirectory = Environment.SystemDirectory; } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            // Pictures Windows made for us keep files open until they are cleaned up.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            EjectAnswer answer = EjectAnswer.Refused;
            for (int attempt = 0; attempt < 3; attempt++) {
                // Only for what closes a moment later by itself (a player that has just been told to let go).
                if (attempt > 0) await Task.Delay(500).ConfigureAwait(false);
                answer = EjectDevice(device);
                if (answer != EjectAnswer.InUse) break;
            }
            done = answer == EjectAnswer.Done;
            if (done) {
                // Let the letters go from Windows' list before anything here reads again.
                for (int waited = 0; waited < 5000 && DriveLetters().Any(l => letters.Contains(l, StringComparer.OrdinalIgnoreCase)); waited += 100) await Task.Delay(100).ConfigureAwait(false);
                return working with { Phase = EjectPhase.Done };
            }
            return Failed((answer switch {
                EjectAnswer.InUse => DriveTexts.EjectInUse, EjectAnswer.NoRights => DriveTexts.EjectNoRights, EjectAnswer.Changed => DriveTexts.EjectChanged, _ => DriveTexts.EjectRefused,
            }).Now, answer);
        } finally {
            foreach (string letter in letters) ejectingLetters.TryRemove(letter, out _);
            bool gone = done;
            Dispatcher.UIThread.Post(() => {
                foreach (var viewer in viewers) if (gone) viewer.Close(); else viewer.Engine?.TakeFileBack();
            });
            foreach (string root in roots) { Disk.Release(root); Tiles.ReleaseLine(root); }
            if (!done) RestartWatches(letters);
            if (done) RefreshDevices();
        }
    }

    string? OpenWindowOn(IReadOnlyList<string> letters) {
        if (MovingPane.AnyOn(path => On(letters, path))) return DriveTexts.EjectMaking.Now;
        if (SimilarCompareWindow.AnyOpen) return DriveTexts.EjectSimilar.Now;
        return null;
    }

    // Every large view that shows a file of the drive lets it go. False: one of them has subtitle changes not saved.
    (Task<bool> Ok, List<ViewerWindow> Held) LetGoInViewers(IReadOnlyList<string> letters) {
        var held = ViewerWindows.Open_.Where(w => w.Engine != null && On(letters, w.Status.Item?.Path)).ToList();
        async Task<bool> All() {
            foreach (var viewer in held)
                if (viewer.Engine is { } engine) {
                    var answer = engine.LetGoOfFile();
                    if (await Task.WhenAny(answer, Task.Delay(5000)) == answer && !answer.Result) return false;
                }
            return true;
        }
        return (All(), held);
    }

    // ----- watching, stopped and begun again -----

    static void StopWatching(Watch watch) {
        var watcher = watch.Watcher;
        watch.Watcher = null;
        try { watcher?.Dispose(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // Folders on screen whose watching was stopped (or whose drive was away) are watched again.
    void RestartWatches(IReadOnlyList<string> letters) {
        foreach (var watch in watches.Values)
            if (On(letters, watch.Path) && watch.Watcher == null && Volatile.Read(ref watch.Users) > 0) StartWatching(watch);
    }
}
