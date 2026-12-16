using System.Diagnostics;
using AlbumPlayer.Core;
using AlbumPlayer.Data;

namespace AlbumPlayer.App.Background;

/// <summary>
/// What is read at start, off the screen thread, beginning the moment the program starts: the records are opened
/// and the changed settings read while the screen toolkit is still getting ready. The window never waits for
/// this; if the settings are there by the time it is shown they are used from the first frame, otherwise it
/// shows with the first values and takes the settings when they arrive.
/// </summary>
public static class Startup {
    public sealed record Result(AppPaths Paths, LibraryStore Library, CacheStore Cache, DbOpenState LibraryState,
        SettingsSnapshot Settings, double ReadMs) {
        /// <summary>What is behind the folder windows, with what the first screen needs already in memory.</summary>
        public Catalog? Catalog { get; init; }
    }

    /// <summary>Where the old app's records are looked for: at their real place only by the program in its own real place (the
    /// Store package, or without --data); else nowhere but where the command line says.</summary>
    internal static Func<IReadOnlyList<string>>? WhereOldAppIs(StartArgs args, AppPaths paths) =>
        args.DataRoot != null ? args.OldApp is { } given ? () => OldAppReader.HasRecords(given) ? [given] : [] : null
        : args.NoFocus || args.Check != null ? null
        : AlbumPlayer.Windows.Packaging.IsPackaged || PathText.Same(paths.Root, AppPaths.DefaultRoot()) ? OldAppReader.RealRoots : null;

    /// <summary>Is this the Store's copy in its own place, as the person runs it? Then it brings over, once, the records of the copy from
    /// GitHub (never for a check, nor a folder given on the command line).</summary>
    internal static bool BringsFromGitHub(StartArgs args) =>
        AlbumPlayer.Windows.Packaging.IsPackaged && args.DataRoot == null && args.Check == null && !args.NoFocus;

    public static Task<Result> Begin(AppPaths paths, Func<IReadOnlyList<string>>? oldApp = null, bool fromGitHub = false) => Task.Run(async () => {
        var clock = Stopwatch.StartNew();
        // What was learned of the drives' waits before (a small file of its own; nothing else reads it).
        DriveWaits.Load(paths.DriveWaitsFile);
        // What [내 컴퓨터에서 재 보기] measured, if it ever was.
        DrawPower.Load(paths.DrawPowerFile);
        // What helped each kind of 4K video, and each file, on this computer.
        PlayKinds.Load(paths.PlayKindsFile);
        // What a scene last took the graphics card while a video played (the sound buffer of the first large view).
        DrawJitter.Load(paths.DrawJitterFile);
        // Programs a run that ended suddenly left lower for a video go back.
        AlbumPlayer.Windows.GiveWay.Start(paths.GiveWayFile);
        // The Store's copy: the records of the copy from GitHub come over once, before its own are opened, so they are never
        // used before all of them are here. The first window waits for it: a small window says so while files are copied
        // (App.ShowImporting). All of it on this one thread, which takes and lets go of the GitHub copy's lock.
        if (fromGitHub) {
            string github = StoreImport.FindGitHubRoot(AppPaths.DefaultRoot(), AppPaths.LegacyRoot());
            StoreImport.Run(github, paths.Root, () => AlbumPlayer.Windows.SingleInstance.HoldOther(github));
        }
        // This copy's own records, begun from a copy of what was there (never for a check's or a package's folder).
        if (!AlbumPlayer.Windows.Packaging.IsPackaged && PathText.Same(paths.Root, AppPaths.DefaultRoot())) {
            // Tried a few times: once this copy has made records of its own, the old ones are not copied any more.
            for (int attempt = 0; attempt < 4; attempt++) {
                try { OldRecords.CopyOnce(paths.Root); break; }
                catch (Exception problem) { ErrorLog.Quiet(problem); await Task.Delay(700).ConfigureAwait(false); }
            }
        }
        // Apply any staged full backup restore atomically before LibraryStore, CacheStore, or FaceStore opens any file.
        BackupEngine.ApplyPendingFullRestore(paths);
        var library = new LibraryStore(paths.LibraryDb);
        var cache = new CacheStore(paths.CacheDb);
        var state = await library.Opened.ConfigureAwait(false);
        var settings = SettingsSnapshot.Empty;
        if (state != DbOpenState.Failed) {
            try { settings = FaceSearch.WithStoredLikeness(paths, await library.LoadSettings().ConfigureAwait(false)); }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
        }
        // What the first screen needs and nothing more: the records in memory and the remembered list of the folder
        // that was on screen last. No drive is asked anything here.
        Catalog? catalog = null;
        if (state != DbOpenState.Failed) {
            catalog = new Catalog(paths, library, cache, state);
            if (oldApp != null) catalog.FindOldApp = oldApp;
            await catalog.LoadFirst(Place.Parse(settings.Ui("lastPlace"))).ConfigureAwait(false);
        }
        return new Result(paths, library, cache, state, settings, clock.Elapsed.TotalMilliseconds) { Catalog = catalog };
    });

    /// <summary>
    /// Closing: no more work is taken, what is queued is finished and the files are closed. Completes when both
    /// are closed, or after five seconds (written down) so a stuck disk can't keep the program from ending.
    /// All of it runs on a worker, whoever calls. If the window was closed before the start-up reading had
    /// arrived, the stores that reading made are waited for and closed just the same.
    /// </summary>
    public static Task Close(Task<Result>? loading, LibraryStore? library, CacheStore? cache, Catalog? catalog = null) => Task.Run(async () => {
        if (loading != null && (library == null || cache == null)) {
            try {
                var result = await loading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                library ??= result.Library;
                cache ??= result.Cache;
                catalog ??= result.Catalog;
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }
        // Every player stops first (their windows are gone already; a scene source may still be up).
        try { await AlbumPlayer.Media.Mpv.MpvSessions.ShutdownAll(5000).ConfigureAwait(false); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        // What was learned of the drives' waits, now that no video plays (C: only, never while one does).
        var where = catalog?.Paths ?? (loading is { IsCompletedSuccessfully: true } ? loading.Result.Paths : null);
        if (where != null) { DriveWaits.Save(where.DriveWaitsFile); DrawJitter.Save(where.DrawJitterFile); }
        // The file queue lets go of the file it is sending (it is kept half-copied and goes on at the next
        // start); every step it had begun is in the journal before the records are closed.
        if (catalog != null) {
            try {
                var stopped = catalog.StopFileWork();
                if (await Task.WhenAny(stopped, Task.Delay(8000)).ConfigureAwait(false) != stopped)
                    ErrorLog.Note("Closing", "the file queue did not stop within 8 seconds");
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }
        // The work behind stops first, so nothing is still writing when the files are closed.
        try { catalog?.Close(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        var waits = new List<Task>();
        if (library != null) { library.Close(); waits.Add(library.Closed); }
        if (cache != null) { cache.Close(); waits.Add(cache.Closed); }
        if (catalog != null) waits.Add(catalog.FacesClosed);
        var all = Task.WhenAll(waits);
        if (await Task.WhenAny(all, Task.Delay(5000)).ConfigureAwait(false) != all)
            ErrorLog.Note("Closing", "the records were not closed within 5 seconds");
        ErrorLog.Flush(1000);
    });
}
