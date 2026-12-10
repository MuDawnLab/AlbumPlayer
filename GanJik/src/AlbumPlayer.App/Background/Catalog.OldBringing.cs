using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

public sealed partial class Catalog {
    // Where the drives are, by the numbers the old app wrote down.
    sealed class OldDrives(Catalog owner) {
        readonly List<MountedVolume> mounted = Ask(owner);
        /// <summary>The numbers of drives that are not here and hold something that did not come in yet (and "E:" where only
        /// the letter is known).</summary>
        public readonly HashSet<string> WaitsFor = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, StoredPath?> known = new(StringComparer.OrdinalIgnoreCase);

        static List<MountedVolume> Ask(Catalog owner) {
            if (owner.drives.Count > 0) return owner.drives.ToList();
            var all = new ConcurrentBag<MountedVolume>();
            owner.ReadDrives(all.Add).GetAwaiter().GetResult();
            return all.ToList();
        }

        public IEnumerable<MountedVolume> All => mounted;
        MountedVolume? On(string letter) => mounted.FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase));

        MountedVolume? Only(uint serial) {
            var with = serial == 0 ? [] : mounted.Where(d => d.Serial == serial).ToList();
            return with.Count == 1 ? with[0] : null;
        }

        public void Waits(uint serial) { if (serial != 0) WaitsFor.Add(serial.ToString(CultureInfo.InvariantCulture)); }

        /// <summary>
        /// Where a folder of the old app is, as this program's records write it: on its own drive, under whatever letter that
        /// has now, also while it is not plugged in when the records know it. Null when that can't be told: then its drive is
        /// noted as one that is waited for. It never comes out on another drive that merely has the letter now.
        /// </summary>
        /// <param name="first">The number of the drive the folder was on when the old app last looked; <paramref name="second"/>:
        /// the one its file was on. 0: not known.</param>
        public StoredPath? Place(string source, uint first, uint second) {
            string key = source + "|" + first.ToString(CultureInfo.InvariantCulture) + "|" + second.ToString(CultureInfo.InvariantCulture);
            if (!known.TryGetValue(key, out var found)) known[key] = found = Find(source, first, second);
            // (Asked for again: it is waited for again.)
            if (found == null) { Waits(first); Waits(second); if (first == 0 && second == 0 && source.Length > 1) WaitsFor.Add(source[..2].ToUpperInvariant()); }
            return found;
        }

        StoredPath? Find(string source, uint first, uint second) {
            string path = PathText.TrimEnd(source.Replace('/', '\\'));
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return new StoredPath(StoredPath.NoVolume, path);
            if (path.Length < 2 || path[1] != ':') return null;
            string letter = path[..1].ToUpperInvariant(), rest = path.Length > 2 ? path[2..] : "\\";
            if (!rest.StartsWith('\\')) rest = "\\" + rest;
            var here = letter == "?" ? null : On(letter);
            if (here != null && (first == 0 && second == 0 || first != 0 && here.Serial == first || second != 0 && here.Serial == second)) return Store(here, rest);
            foreach (uint serial in new[] { second, first }) if (Only(serial) is { } other) return Store(other, rest);
            // Not plugged in: its place is known when the records have met that very drive before.
            foreach (uint serial in new[] { second, first }) {
                if (serial == 0 || mounted.Any(d => d.Serial == serial)) continue;
                var met = owner.model.Volumes.Known.Where(v => v.Serial == serial).ToList();
                if (met.Count == 1) return new StoredPath(met[0].Id, rest.Length > 1 ? rest.TrimEnd('\\') : rest);
            }
            return null;
        }

        StoredPath? Store(MountedVolume drive, string rest) {
            try { return owner.StoreFor(drive.Letter + ":" + rest).GetAwaiter().GetResult(); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return null; }
        }

        // A letter → the numbers of the drives that had it when the old app wrote its records.
        readonly Dictionary<string, HashSet<uint>> written = new(StringComparer.OrdinalIgnoreCase);
        // Files whose letter is another drive's now, and whose own drive is not here.
        readonly Dictionary<string, List<uint>> others = new(StringComparer.OrdinalIgnoreCase);
        // Files of covers that name their own drive, which is not here, whatever has its letter now: they are waited for.
        readonly Dictionary<string, List<uint>> away = new(StringComparer.OrdinalIgnoreCase);

        static bool Has(string path, string letter) => string.Equals(VolumeTable.LetterOf(path), letter, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The old app writes where a cover's files are with a letter only. Where that drive has another letter by now (told by
        /// the numbers written beside the folders and originals that had the letter), the files are looked for under the new one.
        /// </summary>
        public void Learn(OldAppData data) {
            void Saw(string path, uint serial) {
                if (serial == 0 || VolumeTable.LetterOf(path) is not { } letter) return;
                if (!written.TryGetValue(letter, out var numbers)) written[letter] = numbers = [];
                numbers.Add(serial);
            }
            foreach (var folder in data.Folders) Saw(folder.Source, folder.Volume);
            foreach (var cover in data.Covers) {
                Saw(cover.Album.Source, cover.Album.Volume);
                if (cover.Origin is { } origin) Saw(origin.Path, origin.Volume);
            }
            for (int i = 0; i < data.Covers.Count; i++) {
                var c = data.Covers[i];
                data.Covers[i] = c with { CoverFile = Now(c.CoverFile, c), UpscaleFile = Now(c.UpscaleFile, c), MotionFile = Now(c.MotionFile, c),
                    Origin = c.Origin is { } origin ? origin with { Path = Now(origin.Path, c) } : null };
            }
        }

        string Now(string file, OldAppCover cover) {
            if (VolumeTable.LetterOf(file) is not { } letter) return file;
            var here = On(letter);
            // (What this very cover says of the letter comes before what others say.)
            var own = new List<uint>();
            if (cover.Origin is { Volume: not 0 } origin && Has(origin.Path, letter)) own.Add(origin.Volume);
            if (cover.Album.Volume != 0 && Has(cover.Album.Source, letter)) own.Add(cover.Album.Volume);
            var all = written.TryGetValue(letter, out var numbers) ? numbers.ToList() : [];
            foreach (var some in new[] { own, all }) {
                if (some.Count == 0) continue;
                if (here != null && some.Contains(here.Serial)) return file;
                var now = some.Distinct().Select(Only).Where(d => d != null).ToList();
                if (now.Count == 1) return now[0]!.Letter + file[1..];
                // The cover names its drive, and that is not here: it is waited for. (Another one that had the letter at some time
                // is not it, and what is at the same place there may be a copy.)
                if (some == own && !mounted.Any(d => own.Contains(d.Serial))) { away[file] = own; return file; }
            }
            if (here != null && all.Count > 0) others[file] = own.Count > 0 ? own : all;
            return file;
        }

        /// <summary>The cover this file is of names its drive, and that is not here: it is waited for.</summary>
        public bool Away(string file) {
            if (!away.TryGetValue(file, out var numbers)) return false;
            foreach (uint n in numbers) Waits(n);
            return true;
        }

        /// <summary>Is the drive this file was on (by its letter) here? If not, it is waited for.</summary>
        public bool Plugged(string file) {
            if (Away(file)) return false;
            string? letter = VolumeTable.LetterOf(file);
            if (letter == null) return file.StartsWith(@"\\", StringComparison.Ordinal);
            if (On(letter) != null) return true;
            WaitsFor.Add(letter + ":");
            if (written.TryGetValue(letter, out var numbers)) foreach (uint n in numbers) Waits(n);
            return false;
        }

        /// <summary>The file is not there, and its letter is another drive's now: its own is waited for.</summary>
        public bool Another(string file) {
            if (!others.TryGetValue(file, out var numbers)) return false;
            foreach (uint n in numbers) Waits(n);
            return true;
        }
    }

    // One time of bringing things over. On a thread of its own (see BringOldApp), where waiting for the records and the drives is fine.
    sealed class OldBringing(Catalog owner, JobRegistry.Handle job, bool byItself) {
        const int Portion = 48;
        readonly LibraryStore library = owner.library;
        readonly Dictionary<OldAppWhy, (int Count, List<string> Names)> left = new();
        readonly OldDrives drives = new(owner);
        OldAppKnown known = new([], new HashSet<string>(), "", "", new());
        // An original of the old app ("…\folder-…\p-…", what the folders of its covers begin with) → its record here.
        readonly Dictionary<string, long> originals = new(StringComparer.OrdinalIgnoreCase);
        int folders, covers, tags, files, done, all;
        long told;
        readonly HashSet<long> newItems = new();
        // A new thumbnail → where the old app last saw its original, when that is not its folder; then the original's record → the same.
        readonly Dictionary<long, string> seenAt = new(), seenElsewhere = new();

        public string Waiting => string.Join(' ', drives.WaitsFor);

        public OldAppReport Report() => new() {
            Folders = folders, Covers = covers, Tags = tags, Files = files, ByItself = byItself,
            Left = left.OrderBy(p => p.Key).Select(p => (p.Key, p.Value.Count, (IReadOnlyList<string>)p.Value.Names)).ToList(),
        };

        void Leave(OldAppWhy why, string name) {
            var (count, names) = left.GetValueOrDefault(why, (0, new List<string>()));
            if (names.Count < 500) names.Add(name);
            left[why] = (count + 1, names);
        }

        // Between two pieces of work: stops when asked, and rests while a video plays.
        void Rest() {
            while (true) {
                job.Stop.ThrowIfCancellationRequested();
                if (owner.closed) throw new OperationCanceledException();
                if (!owner.Playing.Busy) return;
                job.Report(all > 0 ? Math.Min(1, done / (double)all) : -1, OldAppTexts.JobWaits.Now);
                try { owner.Playing.WhenFree().WaitAsync(TimeSpan.FromSeconds(1), job.Stop).GetAwaiter().GetResult(); } catch (TimeoutException) { }
            }
        }

        void Tell(string what, bool now = false) {
            if (!now && Environment.TickCount64 - told < 200) return;
            told = Environment.TickCount64;
            job.Report(all > 0 ? Math.Min(1, done / (double)all) : -1, what);
        }

        T On<T>(string path, Func<T> work) => owner.Disk.Run(path, WorkRank.Behind, work, job.Stop).GetAwaiter().GetResult();

        public void Run() {
            var data = new OldAppData();
            Tell(OldAppTexts.JobReading.Now, now: true);
            foreach (string root in owner.oldRoots) OldAppReader.Read(root, data, job.Stop, Rest);
            drives.Learn(data);
            known = library.LoadOldApp().GetAwaiter().GetResult();
            foreach (var (why, folder) in data.Troubles) Leave(why == OldAppTrouble.Damaged ? OldAppWhy.Damaged : OldAppWhy.InsideTheProgram, folder);
            foreach (var row in known.Covers) if (row.ItemId != 0) originals[OldAppReader.OriginalOf(row.Folder)] = row.ItemId;
            all = data.Covers.Count + data.Tags.Count;
            if (data.TileShape is { } shape && !byItself) Avalonia.Threading.Dispatcher.UIThread.Post(() => owner.TakeOldShape(shape));
            BringFolders(data);
            BringTags(data);
            BringCovers(data);
            WholePictures(data);
            Ties(data);
            LookForOriginals();
            // (Files of its [Save as new file] beside their originals, in the folders that are in memory by now.)
            try { owner.TieByName(owner.Listings.All.ToList()); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }

        // ----- the folders of its list, in its order -----

        void BringFolders(OldAppData data) {
            foreach (var folder in data.Folders.Where(f => f.Shown).OrderBy(f => f.Place)) {
                Rest();
                if (known.Folders.Contains(folder.Source)) continue;
                var place = drives.Place(folder.Source, folder.Volume, 0);
                if (place is not { } at || owner.model.Volumes.FullPath(at) is not { } path) {
                    if (place is { } away && owner.model.Volumes.Find(away.VolumeId) is { } drive) drives.Waits(drive.Serial);
                    Leave(OldAppWhy.DriveAway, folder.Source);
                    continue;
                }
                if (!On(path, () => Directory.Exists(path))) { Leave(OldAppWhy.FolderGone, path); continue; }
                bool had = owner.model.ShelfAt(at) != null;
                if (!had && owner.AddFolder(path).GetAwaiter().GetResult() == null) { Leave(OldAppWhy.Failed, path); continue; }
                library.NoteOldFolder(folder.Source, at).GetAwaiter().GetResult();
                owner.oldFolders = [.. owner.oldFolders, (at, Clock.NowUtc())];
                if (!had) folders++;
            }
        }

        // An original's record as it would be made: from the list of its folder when that is in memory, else from what the old
        // app wrote down of it. (A record that is there already is used as it is.)
        ItemRecord ItemFor(StoredPath place, uint volume, ulong id, long birth, long length, byte[]? signature) {
            var now = owner.model;
            if (now.Volumes.FullPath(place) is { } path) {
                var (file, caseExact) = owner.Listed(path);
                // (Not when the file that has the name now is certainly another one: the record is then of the old app's, which is
                // looked for at the end by its number or by what is in it.)
                bool another = file != null && length > 0 && file.Size != length && !OriginalRules.SizeNear(place.Name, length, file.Size) && !(id != 0 && file.FileId == id && file.CreatedFt == birth);
                if (file != null && !another) return RecordFor(place, file, caseExact) with { Signature = file.Size == length ? signature : null };
            }
            var drive = now.Volumes.Find(place.VolumeId);
            bool numbers = drive != null && drive.Serial == volume && volume != 0 && drive.Kind != DriveKind.Unknown && string.Equals(drive.FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase);
            return new ItemRecord {
                Place = place, Size = Math.Max(0, length), CreatedFt = Math.Max(0, birth), FileId = numbers ? id : 0, Signature = signature,
                Kind = (ItemKind)(int)FileKinds.Of(place.Name),
            };
        }

        void Take(IReadOnlyList<ItemRecord> items, LibraryModel before, Func<LibraryModel, LibraryModel> more) {
            var fresh = items.Where(i => before.Item(i.Id) == null).ToList();
            foreach (var item in fresh) newItems.Add(item.Id);
            // (Records that are in memory already stay the ones in memory: they may have been moved meanwhile.)
            owner.Swap(m => more(m.WithItems(fresh.Where(i => m.Item(i.Id) == null).ToList())));
        }

        // ----- tags -----

        void BringTags(OldAppData data) {
            var portion = new List<OldTagsToAdd>();
            foreach (var one in data.Tags) {
                Rest();
                done++;
                Tell(OldAppTexts.JobTags.Now);
                string source = Path.Combine(one.Album.Source, one.Name);
                // (Its record is known from before, by its tags or by its covers.)
                long had = known.TagItems.TryGetValue(source, out long id) ? id : originals.GetValueOrDefault(Path.Combine(one.Album.Records, "p-" + OldAppReader.KeyOf(one.Name)));
                if (drives.Place(one.Album.Source, one.Album.Volume, one.Volume) is { } folder)
                    portion.Add(new OldTagsToAdd(ItemFor(folder.Child(one.Name), one.Volume, one.Id, one.Birth, one.Length, null) with { Id = had }, source, one.Tags));
                else Leave(OldAppWhy.DriveAway, source);
                if (portion.Count >= 400) Flush();
            }
            Flush();

            void Flush() {
                if (portion.Count == 0) return;
                var before = owner.model;
                var (items, added) = library.AddOldTags(portion).GetAwaiter().GetResult();
                portion.Clear();
                tags += added.Count;
                Take(items, before, m => m.WithTags(added.GroupBy(a => a.Tag, StringComparer.OrdinalIgnoreCase)
                    .Aggregate(m.Tags, (table, group) => table.With(group.Select(a => a.ItemId).ToList(), table.SpellingOf(group.Key)))));
            }
        }

        // ----- covers -----

        void BringCovers(OldAppData data) {
            // The same cover is known by its picture's name (new each time it is saved) or by the moment it was made (kept when
            // it is saved again): whichever of its records moved or was saved again since, it does not come in twice.
            static bool Own(string revision) => revision.StartsWith("grid-", StringComparison.OrdinalIgnoreCase);
            var revisions = known.Covers.Where(r => Own(r.Revision)).Select(r => r.Revision).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var made = known.Covers.Where(r => r.MadeTicks != 0).Select(r => r.MadeTicks).ToHashSet();
            var places = known.Covers.Where(r => r.MadeTicks == 0).Select(r => r.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var portion = new List<OldAppCover>();
            foreach (var cover in data.Covers) {
                Rest();
                if (Own(cover.Revision) && !revisions.Add(cover.Revision) || (cover.MadeTicks != 0 ? !made.Add(cover.MadeTicks) : !places.Add(cover.Folder))) { done++; continue; }
                portion.Add(cover);
                if (portion.Count >= Portion) { AddPortion(portion); portion.Clear(); }
            }
            if (portion.Count > 0) AddPortion(portion);
            // At the end those whose file is on a drive that sleeps: it is woken for them, once.
            mayWake = true;
            foreach (var some in asleep.Chunk(Portion)) AddPortion(some.ToList());
        }

        readonly List<OldAppCover> asleep = new();
        bool mayWake;

        void AddPortion(List<OldAppCover> portion) {
            var (first, leftover) = library.ReserveCoverNumbers(portion.Count).GetAwaiter().GetResult();
            foreach (long id in leftover) DeleteFolderQuietly(owner.paths.CoverFolder(id));
            var ready = new List<OldCoverToAdd>();
            try {
                for (int i = 0; i < portion.Count; i++) {
                    Rest();
                    done++;
                    Tell(OldAppTexts.JobCovers.Format(done, all));
                    OldCoverToAdd? one = null;
                    try { one = Prepare(portion[i], first + i); }
                    catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) {
                        ErrorLog.Quiet(problem);
                        Leave(OldAppWhy.Failed, Path.Combine(portion[i].Album.Source, portion[i].Name));
                    }
                    if (one != null) ready.Add(one); else DeleteFolderQuietly(owner.paths.CoverFolder(first + i));
                }
            } finally {
                // (Stopped in the middle: what is ready comes in, the rest the next time.)
                if (ready.Count > 0) Put(ready);
            }
        }

        void Put(List<OldCoverToAdd> ready) {
            var before = owner.model;
            List<ItemRecord> items;
            List<CoverRecord> added;
            try { (items, added) = library.AddOldCovers(ready).GetAwaiter().GetResult(); }
            catch (Exception) {
                foreach (var one in ready) DeleteFolderQuietly(owner.paths.CoverFolder(one.Cover.Id));
                throw;
            }
            covers += added.Count;
            foreach (var (one, cover) in ready.Zip(added)) {
                originals[OldAppReader.OriginalOf(one.Row.Folder)] = cover.ItemId;
                if (seenAt.Remove(cover.Id, out string? at)) seenElsewhere[cover.ItemId] = at;
            }
            Take(items, before, m => m.WithCovers(added));
        }

        // One cover's picture is made and put in the folder of its number; what is to be written comes back. Null: not now.
        OldCoverToAdd? Prepare(OldAppCover cover, long id) {
            string name = cover.Album.Source.StartsWith('?') ? cover.Name : PathText.Join(cover.Album.Source, cover.Name);
            if (drives.Place(cover.Album.Source, cover.Album.Volume, cover.Origin?.Volume ?? 0) is not { } folder) { Leave(OldAppWhy.DriveAway, name); return null; }
            var place = folder.Child(cover.Name);
            var item = ItemFor(place, cover.Origin?.Volume ?? 0, cover.Origin?.Id ?? 0, cover.Origin?.Birth ?? 0, cover.Origin?.Length ?? 0, cover.Origin?.Signature);
            if (cover.Origin is { Path.Length: > 0 } origin && owner.model.Volumes.FullPath(place) is { } at && !PathText.Same(origin.Path, at)) seenAt[id] = origin.Path;
            if (originals.TryGetValue(OldAppReader.OriginalOf(cover.Folder), out long known)) item = item with { Id = known };
            var have = owner.model.Item(item.Id) ?? owner.model.ItemAt(place) ?? item;
            var (cut, state, later) = MakeStill(cover, id, 1, have.Width, have.Height, cover.IsOutside, mayWake);
            if (cut == null) {
                // Its file is on a drive that sleeps (its turn comes at the end) or is not here (it waits for it). The old app
                // keeps no small picture of covers made in its later versions.
                string own = cover.UseUpscale && cover.UpscaleFile.Length > 0 ? cover.UpscaleFile : cover.CoverFile;
                if (later && !mayWake && drives.Plugged(own)) { asleep.Add(cover); done--; }
                else Leave(later ? OldAppWhy.DriveAway : OldAppWhy.NoPicture, name);
                return null;
            }
            string outside = "";
            CropFraction crop = cover.Crop;
            double turn = cover.Rotation;
            var adjust = cover.Adjust;
            int width = cut.Frame.Width, height = cut.Frame.Height;
            if (cover.IsOutside) {
                string extension = Path.GetExtension(cover.Picture).ToLowerInvariant();
                string copy = Path.Combine(owner.paths.CoverFolder(id), "outside" + extension);
                try {
                    CopyShared(cover.PictureFile, copy);
                    outside = "outside" + extension;
                    if (CoverRender.SizeOf(copy, owner.FfmpegPath, owner.FfprobePath) is { } own) {
                        var plan = CoverPlan.From(own.Width, own.Height, crop, turn);
                        (width, height) = (plan.Width, plan.Height);
                    }
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                    // The picture it was cut from is gone: the thumbnail's own picture stands for it, whole.
                    ErrorLog.Quiet(problem);
                    File.Copy(owner.paths.CoverFile(id, 1), Path.Combine(owner.paths.CoverFolder(id), "outside.jpg"), true);
                    (outside, crop, turn, adjust, width, height) = ("outside.jpg", CropFraction.Whole, 0, AdjustValues.None, cut.Width, cut.Padded);
                }
            }
            // A photo has no scenes (the old app wrote 0 for it too); a WebP may move: it does when its scene is not the first.
            double? scene = SceneOf(cover);
            bool moves = scene != null && cover.Drawings.Length == 0;
            // A GIF cover's few seconds move in the part its GIF did there, as a part the person chose here: as long as it is,
            // not 1 to 10 seconds. Its length stands for the few seconds until they are made. Others: from the scene.
            var part = moves && !cover.IsOutside ? cover.GifPart(scene) : null;
            long createdUtc = cover.MadeTicks > DateTime.UnixEpoch.Ticks ? (cover.MadeTicks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond : Clock.NowUtc();
            return new OldCoverToAdd(item, new CoverRecord {
                Id = id, ItemId = 0, Rank = cover.Rank, SceneMs = scene, Width = Math.Max(1, width), Height = Math.Max(1, height), Crop = crop, Rotation = turn, Adjust = adjust,
                Drawings = new Drawings(cover.Drawings), Hidden = cover.Hidden, OutsidePicture = outside, Revision = 1, CreatedUtc = createdUtc, UpdatedUtc = createdUtc,
                ClipFromMs = part?.FromMs, ClipMs = part?.LengthMs ?? 0,
            }, new OldCoverRow {
                Folder = cover.Folder, Revision = cover.Revision, MadeTicks = cover.MadeTicks, State = state, Clip = moves ? OldClip.Wanted : OldClip.None,
                CoverFile = cover.CoverFile, MotionFile = cover.MotionFile, Xml = cover.Xml,
            });
        }

        internal static double? SceneOf(OldAppCover cover) => cover.IsOutside ? null
            : FileKinds.Of(cover.Name) is MediaKind.Video or MediaKind.Animation ? cover.SceneMs
            : cover.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) && cover.SceneMs > 0 ? cover.SceneMs : null;

        // ----- its files -----

        static FileStream Shared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 256 * 1024, FileOptions.SequentialScan);

        static void CopyShared(string from, string to) {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var source = Shared(from);
            using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
            source.CopyTo(target);
        }

        // The bytes of one of the old app's picture files: null when it is not there (or can't be read). On its drive's own line.
        byte[]? Bytes(string file) {
            if (file.Length == 0) return null;
            byte[]? Look() {
                try {
                    SlowDiskSim.Touch(file);
                    if (!File.Exists(file)) return null;
                    using var stream = Shared(file);
                    var bytes = new byte[stream.Length];
                    stream.ReadExactly(bytes);
                    return bytes;
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return null; }
            }
            return string.Equals(VolumeQueues.LineOf(file), VolumeQueues.LineOf(owner.paths.Root), StringComparison.OrdinalIgnoreCase) ? Look() : On(file, Look);
        }

        // How wide a JPEG is, from its first few bytes (0: can't be read).
        int WidthOf(string file) => On(file, () => {
            try {
                if (!File.Exists(file)) return 0;
                using var stream = Shared(file);
                using var codec = SkiaSharp.SKCodec.Create(stream);
                return codec?.Info.Width ?? 0;
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return 0; }
        });

        // The cover's picture from the best file that can be read without waking or waiting for anything: its own file (the
        // upscaled one where that was chosen), else the small picture in the record.
        (OldCoverCut? Cut, OldCoverState State, bool Later) MakeStill(OldAppCover cover, long id, int revision, int sourceWidth, int sourceHeight, bool outside, bool mayWake) {
            string target = owner.paths.CoverFile(id, revision), full = AppState.Settings.Get(AppSettings.CoverFull) ? owner.paths.FullFile(id, revision) : "";
            if (outside) (sourceWidth, sourceHeight) = (0, 0);
            bool later = false, missing = false;
            foreach (bool bigger in new[] { true, false }) {
                string file = bigger ? cover.UseUpscale ? cover.UpscaleFile : "" : cover.CoverFile;
                // (The upscaled one may still come: the other one is not looked at meanwhile.)
                if (file.Length == 0 || later) continue;
                if (!drives.Plugged(file) || !mayWake && !owner.Awake(file)) { later = true; continue; }
                if (Bytes(mayWake ? Elsewhere(file) : file) is not { } bytes) {
                    if (drives.Another(file)) later = true;
                    missing = true;
                    continue;
                }
                int native = bigger && cover.CoverFile.Length > 0 && drives.Plugged(cover.CoverFile) ? WidthOf(cover.CoverFile) : 0;
                if (OldStill.Make(bytes, cover.Crop, cover.Rotation, cover.Aspect, target, native, sourceWidth, sourceHeight, full) is { } cut) return (cut, OldCoverState.Whole, false);
            }
            // An old cover without a file of its own has its picture in the record; every cover has the small one there.
            foreach (string file in new[] { cover.CoverFile.Length == 0 ? Path.ChangeExtension(cover.Thumb, ".view.png") : "", cover.Thumb }) {
                if (Bytes(file) is not { } bytes) continue;
                if (OldStill.Make(bytes, cover.Crop, cover.Rotation, cover.Aspect, target, 0, sourceWidth, sourceHeight) is { } cut) return (cut, later ? OldCoverState.Small : OldCoverState.Whole, later);
            }
            // (Not where it was: the other drives are looked through for it at the end, with those that sleep.)
            if (missing && !mayWake && drives.All.Skip(1).Any()) later = true;
            return (null, OldCoverState.Whole, later);
        }

        // Where one of the old app's cover files is: at its place, or (a name of its kind is there once) at the same place of
        // another drive that is plugged in. "": nowhere. Asks the drives, and may wake them.
        string Elsewhere(string file) {
            if (file.Length == 0 || drives.Away(file)) return "";
            bool There(string path) => On(path, () => { SlowDiskSim.Touch(path); return File.Exists(path); });
            if (drives.Plugged(file) && There(file)) return file;
            if (VolumeTable.LetterOf(file) is not { } letter || !OldAppReader.IsCoverName(PathText.NameOf(file))) return "";
            foreach (var drive in drives.All)
                if (!string.Equals(drive.Letter, letter, StringComparison.OrdinalIgnoreCase) && There(drive.Letter + file[1..])) return drive.Letter + file[1..];
            return "";
        }

        Dictionary<string, OldAppCover> ByRevision(OldAppData data) {
            var found = new Dictionary<string, OldAppCover>(StringComparer.OrdinalIgnoreCase);
            foreach (var cover in data.Covers) found.TryAdd(cover.Revision, cover);
            return found;
        }

        // ----- thumbnails that came in with the small picture get their whole one -----

        void WholePictures(OldAppData data) {
            var rows = library.LoadOldApp().GetAwaiter().GetResult().Covers.Where(r => r.State == OldCoverState.Small && r.CoverId != 0).ToList();
            if (rows.Count == 0) return;
            var byRevision = ByRevision(data);
            (all, done) = (rows.Count, 0);
            foreach (var row in rows) {
                Rest();
                done++;
                Tell(OldAppTexts.JobWhole.Format(done, all));
                void Finish() => library.MarkOldCovers([row.CoverId], state: OldCoverState.Whole).GetAwaiter().GetResult();
                // (Its record is gone from the old app, or the person changed the thumbnail here: it stays as it is.)
                if (!byRevision.TryGetValue(row.Revision, out var cover) || owner.model.Cover(row.CoverId) is not { Revision: 1, TrashedUtc: 0 } here) { Finish(); continue; }
                string own = cover.UseUpscale && cover.UpscaleFile.Length > 0 ? cover.UpscaleFile : cover.CoverFile;
                if (!drives.Plugged(own)) continue;
                string found = Elsewhere(own);
                if (found.Length == 0 && own != cover.CoverFile) found = Elsewhere(cover.CoverFile);
                if (found.Length == 0 && drives.Away(cover.CoverFile)) continue;
                if (found.Length == 0) { Finish(); continue; }   // (its drive is here and it is not: the small picture is all there is)
                var moved = own != cover.CoverFile && !PathText.Same(found, cover.CoverFile) ? cover with { UpscaleFile = found } : cover with { CoverFile = found, UseUpscale = false };
                var item = owner.model.Item(here.ItemId);
                var (cut, state, _) = MakeStill(moved, here.Id, 2, item?.Width ?? 0, item?.Height ?? 0, here.IsOutside, mayWake: true);
                if (cut == null || state != OldCoverState.Whole) { DeleteQuietly(owner.paths.CoverFile(here.Id, 2)); continue; }
                var whole = here with { Width = here.IsOutside ? here.Width : cut.Frame.Width, Height = here.IsOutside ? here.Height : cut.Frame.Height, Revision = 2 };
                if (library.WholeOldCover(whole, 1).GetAwaiter().GetResult() == null) { DeleteQuietly(owner.paths.CoverFile(here.Id, 2)); continue; }
                long id = here.Id;
                var catalog = owner;
                _ = Task.Delay(20000).ContinueWith(_ => { DeleteQuietly(catalog.paths.CoverFile(id, 1)); catalog.DeleteFull(catalog.paths.FullFile(id, 1)); }, TaskScheduler.Default);
                owner.Swap(m => m.Cover(id) is { Revision: 1 } now ? m.WithCover(now with { Width = whole.Width, Height = whole.Height, Revision = 2 }) : m);
            }
        }

        // ----- the cover files, for the column at the left of the large view -----

        void Ties(OldAppData data) {
            var rows = library.LoadOldApp().GetAwaiter().GetResult().Covers.Where(r => !r.Tied && r.ItemId != 0).ToList();
            if (rows.Count == 0) return;
            var byRevision = ByRevision(data);
            // (Drives that are awake come first.)
            rows = rows.OrderBy(r => owner.Awake(r.CoverFile.Length > 0 ? r.CoverFile : owner.paths.Root) ? 0 : 1).ToList();
            (all, done) = (rows.Count, 0);
            var found = new List<LibraryStore.FoundMade>();
            var settled = new List<long>();
            foreach (var row in rows) {
                Rest();
                done++;
                Tell(OldAppTexts.JobFiles.Format(done, all));
                byRevision.TryGetValue(row.Revision, out var cover);
                var item = owner.model.Item(row.ItemId);
                if (item == null) { settled.Add(row.Id); continue; }
                double? scene = cover == null ? null : SceneOf(cover);
                bool waits = false;
                foreach (var (file, moving) in new[] { (cover?.CoverFile ?? row.CoverFile, false), (cover?.UpscaleFile ?? "", false), (cover?.MotionFile ?? row.MotionFile, true) }) {
                    if (file.Length == 0) continue;
                    if (!drives.Plugged(file)) { waits = true; continue; }
                    if (Tie(Elsewhere(file), item, scene, moving ? cover : null) is { } tie) found.Add(tie);
                    else if (drives.Another(file)) waits = true;
                }
                if (!waits) settled.Add(row.Id);
                if (found.Count >= 150 || settled.Count >= 300) Flush();
            }
            Flush();

            void Flush() {
                if (found.Count > 0) {
                    var (items, made) = library.AddFoundMade(found).GetAwaiter().GetResult();
                    found.Clear();
                    files += made.Count;
                    if (made.Count > 0 || items.Count > 0) owner.Swap(m => m.WithItems(items.Where(i => m.Item(i.Id) == null).ToList()).WithMade(m.Made.With(made)));
                }
                if (settled.Count > 0) library.MarkOldRowsTied(settled).GetAwaiter().GetResult();
                settled.Clear();
            }
        }

        LibraryStore.FoundMade? Tie(string at, ItemRecord item, double? scene, OldAppCover? moving) {
            if (at.Length == 0) return null;
            var (stamp, trusted) = On(at, () => (FileIdentity.Of(at), FileIdentity.IdsTrusted(at)));
            if (stamp is not { IsFolder: false } now || owner.StoreFor(at).GetAwaiter().GetResult() is not { } place || place.Equals(item.Place)) return null;
            // (Another file's record is at that place: it goes to its own file first, where that is found.)
            var (_, caseExact) = owner.Listed(at);
            if (owner.model.ItemAt(place, caseExact) is { } had && !OriginalRules.LooksSame(had, now.Size, now.ModifiedFt, now.CreatedFt, trusted ? now.FileId : 0))
                owner.StillAt(had, at, place, caseExact).GetAwaiter().GetResult();
            double? from = moving is { MotionBefore: > 0 } && scene is { } s ? Math.Max(0, s - moving.MotionBefore * 1000) : scene;
            double? to = moving is { MotionAfter: > 0 } && scene is { } e ? e + moving.MotionAfter * 1000 : null;
            return new LibraryStore.FoundMade(
                new ItemRecord { Place = place, Size = now.Size, ModifiedFt = now.ModifiedFt, CreatedFt = now.CreatedFt, FileId = trusted ? now.FileId : 0, Kind = (ItemKind)(int)FileKinds.Of(place.Name) },
                item, new MadeRecord {
                    Kind = MadeRules.KindOf(place.Name), How = MadeHow.OldApp, SceneMs = from, EndMs = to,
                    CreatedUtc = now.CreatedFt > 0 ? Math.Max(1, DateTimeOffset.FromFileTime(now.CreatedFt).ToUnixTimeMilliseconds()) : 0,
                });
        }

        // ----- the originals that came in: are they there? -----

        // Found by their numbers or by what is in them where they were renamed or moved; those that can't be found are noted as
        // missing, with their thumbnails. Drive by drive; one that sleeps is woken once, at the very end.
        void LookForOriginals() {
            var items = newItems.Select(owner.model.Item).Where(i => i != null && owner.model.PathOf(i) != null).Select(i => i!)
                .OrderBy(i => owner.Awake(owner.model.PathOf(i)!) ? 0 : 1).ThenBy(i => i.Place.VolumeId).ThenBy(i => i.Place.Path, StringComparer.OrdinalIgnoreCase).ToList();
            (all, done) = (items.Count, 0);
            var lost = new List<(long Id, string Path)>();
            foreach (var item in items) {
                Rest();
                done++;
                Tell(OldAppTexts.JobLooking.Format(done, all));
                if (owner.model.PathOf(item) is not { } path) continue;
                try {
                    var check = On(path, () => OriginalFinder.Check(item, owner.model.Volumes));
                    // The old app had found it elsewhere, and wrote that down.
                    if (check.State == OriginalState.Missing && seenElsewhere.TryGetValue(item.Id, out string? seen) && drives.Plugged(seen)
                        && On(seen, () => (Stamp: FileIdentity.Of(seen), Trusted: FileIdentity.IdsTrusted(seen))) is { Stamp: { IsFolder: false } there } asked && there.Size == item.Size
                        && owner.StoreFor(seen).GetAwaiter().GetResult() is { } at && at.VolumeId == item.Place.VolumeId)
                        check = new OriginalCheck(item, OriginalState.Followed, seen, new FileFacts(there.Size, there.ModifiedFt, there.CreatedFt, asked.Trusted ? there.FileId : 0));
                    OriginalFinder.Note(library, owner, check).GetAwaiter().GetResult();
                    if (check.State == OriginalState.Missing) lost.Add((item.Id, path));
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            }
            // (By what is in them, among the files of the folders in memory.)
            foreach (var group in lost.GroupBy(l => VolumeQueues.LineOf(l.Path))) owner.LookSoon(group.First().Path, group.Select(l => l.Id).ToList());
        }
    }
}
