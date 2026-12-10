using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using static AlbumPlayer.Media.Mpv.MpvNative;

namespace AlbumPlayer.Media.Mpv;

/// <summary>One picture of a tile that is moving: plain rows of blue, green, red and one unused byte, for the tile
/// it was asked for (<see cref="Token"/>). Give it back with <see cref="TilePlayer.Return"/> once it is drawn.</summary>
public sealed class TileFrame {
    internal byte[] Block = [];
    internal int Offset;
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public int Stride { get; internal set; }
    /// <summary>What the caller gave with the request: a picture that comes late is told from the tile on now by this.</summary>
    public long Token { get; internal set; }
    public ReadOnlySpan<byte> Pixels => Block.AsSpan(Offset, Stride * Height);

    /// <summary>Copies the picture into memory whose rows are <paramref name="rowBytes"/> apart (a screen bitmap's).</summary>
    public unsafe void CopyTo(nint target, int rowBytes) {
        int row = Math.Min(Width * 4, rowBytes);
        for (int y = 0; y < Height; y++) Block.AsSpan(Offset + y * Stride, row).CopyTo(new Span<byte>((byte*)target + y * rowBytes, row));
    }
}

/// <summary>What an original has to be to move in its tile (a short video read into memory): no longer than <see
/// cref="MostMs"/> (0: any length), of this shape (width / height as it shows, after its turn) and not HDR (drawn
/// without a window its colors come out wrong). One that is not shows nothing and is let go (<see
/// cref="TilePlayer.Refused"/>).</summary>
public sealed record TileCheck(double MostMs, double Shape);

/// <summary>
/// The tile player (design 6.3, 9.6): one player without a window that plays the few seconds of video kept under a
/// cover, for the one tile the mouse is on. It draws in software, at the size the tile has on screen and no bigger,
/// and hands over only the newest picture: one that was not fetched in time is simply replaced. No sound, no
/// subtitles. It starts the first time a tile is hovered and goes away again after a while of not being used.
/// Everything here returns at once; the screen thread never waits for the player.
/// </summary>
public sealed unsafe class TilePlayer : IDisposable {
    const int RestMs = 20000;

    readonly Lock gate = new();
    Worker? worker;
    bool closed;
    long requests;   // how many times a tile was asked for (under the gate)

    /// <summary>A new picture is ready to be fetched with <see cref="Take"/>. Raised on the player's worker.</summary>
    public event Action? FrameReady;
    /// <summary>A file asked for with a <see cref="TileCheck"/> is not one that moves, and nothing of it was shown: the token it was
    /// asked with, the length it was found to have (ms; 0 when not known), and whether it never moves whatever its length (HDR,
    /// another shape, it can't be played). Raised on the player's worker.</summary>
    public event Action<long, double, bool>? Refused;

    /// <summary>Plays this file, round and round, drawn this big (screen pixels). A request before it is replaced.</summary>
    /// <param name="trim">Of a cover's few seconds that were made with black around the picture, only the picture is handed over.</param>
    /// <param name="options">More of the player's options for opening this file (a moving WebP handed over picture by picture has some).</param>
    /// <param name="check">What the file has to be before anything of it is shown (an original; null for a cover's few seconds). It is
    /// also turned upright here: drawn without a window, a picture comes as it is stored.</param>
    public void Play(string file, int width, int height, long token, CoverTrim? trim = null, string options = "", TileCheck? check = null) {
        Worker mine;
        long number;
        lock (gate) {
            if (closed) return;
            number = ++requests;
            if (worker == null || worker.Over) worker = new Worker(this);
            mine = worker;
        }
        mine.Play(file, width, height, token, trim, number, options, check);
    }

    /// <summary>Stops playing. Pictures of the request that was on are no longer handed over.</summary>
    public void Stop() {
        Worker? mine;
        lock (gate) mine = worker;
        mine?.Stop();
    }

    /// <summary>The newest picture not fetched yet, or null.</summary>
    public TileFrame? Take() {
        Worker? mine;
        lock (gate) mine = worker;
        return mine?.Take();
    }

    /// <summary>Gives a picture's memory back, to be drawn into again.</summary>
    public void Return(TileFrame frame) {
        Worker? mine;
        lock (gate) mine = worker;
        mine?.Recycle(frame);
    }

    /// <summary>For the checks: pictures drawn so far, and how long drawing took (milliseconds: the last, and the longest).</summary>
    public (long Count, double LastMs, double MostMs) DrawnForChecks {
        get { Worker? mine; lock (gate) mine = worker; return mine == null ? (0, 0, 0) : (mine.Drawn, mine.LastDrawMs, mine.MostDrawMs); }
    }
    /// <summary>For the checks: more options for the player, to try what a change does.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ExtraOptionsForChecks { get; set; } = [];
    /// <summary>For the checks: is a player up right now?</summary>
    public bool AliveForChecks { get { lock (gate) return worker is { Over: false }; } }
    /// <summary>For the checks: the player is let go, so the next request makes a new one (with other options).</summary>
    public void ResetForChecks() {
        Worker? mine;
        lock (gate) { mine = worker; worker = null; }
        mine?.Close();
    }

    public void Dispose() {
        Worker? mine;
        lock (gate) { closed = true; mine = worker; worker = null; }
        mine?.Close();
    }

    sealed class Worker : IMpvListener {
        readonly TilePlayer owner;
        readonly MpvSession session;
        readonly ConcurrentBag<byte[]> spare = new();
        nint render;
        GCHandle self;
        int signal;
        string file = "", loaded = "", more = "";
        int width, height;
        long token;
        CoverTrim? trim;
        // The file on has black around its picture (it was made before): it is drawn this big, and this part of it is handed over.
        (int Width, int Height, int X, int Y, int Wide, int Tall)? part;
        bool playing, ready;
        // What the file on has to be (see TileCheck), how far it is turned before it is handed over (clockwise: 0, 90, 180 or 270),
        // and, while what it is is not known yet, when it is asked again and until when.
        TileCheck? check;
        int turn;
        long checkAt, checkUntil;
        bool checking;
        // The file asked for has not shown a picture of its own yet: what the renderer holds until then is the file
        // before it, or nothing (a black picture), and neither may go into the new tile.
        bool awaiting;
        long lastUsed = Environment.TickCount64;
        TileFrame? newest;
        volatile bool over, closing;
        long handled;   // the number of the last request taken up

        /// <summary>It has ended or is about to: a new request needs a new player.</summary>
        public bool Over => over || closing;
        public long Drawn;
        public double LastDrawMs, MostDrawMs;

        public Worker(TilePlayer owner) {
            this.owner = owner;
            session = new MpvSession(new MpvSetup {
                Name = "tile player",
                Options = [
                    new("vo", "libmpv"), new("ao", "null"), new("aid", "no"), new("sid", "no"), new("pause", "no"),
                    new("hwdec", "auto-copy-safe"), new("loop-file", "inf"), new("keep-open", "no"), new("force-window", "no"),
                    // Stretched to exactly the size asked for (that size has the video's own shape, rounded to whole dots).
                    new("keepaspect", "no"),
                    // The picture is wanted the moment it is due, not ahead of time, and drawing never waits for the clock.
                    new("video-timing-offset", "0"), new("video-sync", "audio"), new("framedrop", "vo"),
                    new("sws-scaler", "bilinear"), new("sws-fast", "yes"),
                    new("demuxer-max-bytes", "16MiB"), new("demuxer-max-back-bytes", "4MiB"), new("cache", "no"),
                    .. ExtraOptionsForChecks,
                ],
            }, this);
            session.Start();
        }

        public void Play(string path, int w, int h, long requestToken, CoverTrim? pictureOnly, long number, string options = "", TileCheck? toCheck = null) => session.Post(() => {
            more = options;
            check = toCheck;
            handled = number;
            lastUsed = Environment.TickCount64;
            file = path;
            width = SceneSource.SizeFor(w);
            height = SceneSource.SizeFor(h);
            token = requestToken;
            trim = pictureOnly;
            playing = true;
            Drop();
            if (!ready) return;   // asked for again once the player is up
            Load();
        });

        void Load() {
            loaded = file;
            part = null;
            awaiting = true;
            turn = 0;
            checking = false;
            Interlocked.Exchange(ref signal, 0);
            session.Command("loadfile", file, "replace", "-1", more.Length > 0 ? "pause=no,loop-file=inf," + more : "pause=no,loop-file=inf");
        }

        public void Stop() => session.Post(() => {
            lastUsed = Environment.TickCount64;
            if (!playing) return;
            playing = false;
            token = 0;
            loaded = "";
            checking = false;
            Drop();
            if (ready) session.Command("stop");
        });

        void Drop() {
            var old = Interlocked.Exchange(ref newest, null);
            if (old != null) Recycle(old);
        }

        public TileFrame? Take() => Interlocked.Exchange(ref newest, null);

        public void Recycle(TileFrame frame) {
            if (over || spare.Count >= 4) return;
            spare.Add(frame.Block);
        }

        public void Close() => session.Shutdown();

        void IMpvListener.Started(bool ok, string problem) {
            if (!ok) { ErrorLog.Note("Tile player", problem); return; }
            render = session.CreateSoftwareRenderer();
            if (render == 0) { ErrorLog.Note("Tile player", "the software renderer could not be made"); return; }
            self = GCHandle.Alloc(this);
            mpv_render_context_set_update_callback(render, &Updated, (void*)GCHandle.ToIntPtr(self));
            ready = true;
            if (playing && file.Length > 0) Load();
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        static void Updated(void* data) {
            try {
                if (GCHandle.FromIntPtr((nint)data).Target is Worker worker) { Interlocked.Exchange(ref worker.signal, 1); worker.session.Wake(); }
            } catch (Exception) { }
        }

        void IMpvListener.Closing() {
            if (render != 0) { mpv_render_context_free(render); render = 0; }
        }

        void IMpvListener.Ended() {
            if (self.IsAllocated) self.Free();
            over = true;
            newest = null;
            while (spare.TryTake(out _)) { }
        }

        void IMpvListener.Property(string name, object? value) { }
        void IMpvListener.StartFile(long entryId) { }
        void IMpvListener.FileLoaded() { }
        void IMpvListener.EndFile(long entryId, int reason, int error) {
            // The file could not be played (gone, or damaged): nothing moves, the cover stays as it is.
            if (reason == 4) {
                bool told = check != null && playing && loaded.Length > 0;
                long was = token;
                playing = false; loaded = ""; checking = false;
                if (told) Tell(was, 0, true);
            }
        }
        void IMpvListener.VideoReconfig() { }
        void IMpvListener.PlaybackRestart() {
            if (!awaiting || loaded.Length == 0) return;
            // Which file has just started? (A file asked for and replaced at once starts too.)
            string wanted = loaded;
            session.Get("path", value => {
                if (value is not string now || !string.Equals(now, wanted, StringComparison.OrdinalIgnoreCase) || loaded != wanted) return;
                if (check != null) { checking = true; checkAt = 0; checkUntil = Environment.TickCount64 + 1500; Check(wanted); return; }
                if (trim is not { } cut) { awaiting = false; return; }
                // How big the file is says whether the black is in it.
                session.Get("width", w => session.Get("height", h => {
                    if (loaded != wanted || !ReferenceEquals(trim, cut)) return;
                    if (w is long videoWidth && h is long videoHeight) part = PartOf(cut, videoWidth, videoHeight);
                    awaiting = false;
                }));
            });
        }

        // An original that is to move is looked at before anything of it is shown: its length, its shape as it shows, its turn and
        // whether it is HDR. What the player knows of its picture may come a moment after its first scene: asked again until then.
        void Check(string wanted) {
            var asked = check;
            if (asked == null || !checking) return;
            session.Get("duration", length => session.Get("video-params", parameters => {
                if (loaded != wanted || !checking || !ReferenceEquals(check, asked)) return;
                var p = parameters as Dictionary<string, object?> ?? [];
                long dw = p.GetValueOrDefault("dw") as long? ?? 0, dh = p.GetValueOrDefault("dh") as long? ?? 0;
                double ms = length is double seconds && seconds > 0 ? seconds * 1000 : 0;
                if (dw <= 0 || dh <= 0) {
                    if (Environment.TickCount64 < checkUntil) { checkAt = Environment.TickCount64 + 50; return; }
                    checking = false;
                    Refuse(ms, true);
                    return;
                }
                checking = false;
                object? rotate = p.GetValueOrDefault("rotate");
                int quarters = rotate is null ? 0 : rotate is long r && r % 90 == 0 ? (int)((r % 360 + 360) % 360) : -1;
                bool sideways = quarters % 180 != 0;
                double shape = sideways ? dh / (double)dw : dw / (double)dh;
                string gamma = p.GetValueOrDefault("gamma") as string ?? "";
                // (The shape of its still picture, and the one it shows, may differ by a dot of rounding.)
                // (A length that can't be told is no length that is short enough.)
                bool never = quarters < 0 || asked.Shape <= 0 || Math.Abs(shape / asked.Shape - 1) > 0.02 || gamma is "pq" or "hlg" || asked.MostMs > 0 && ms <= 0;
                if (never || asked.MostMs > 0 && ms > asked.MostMs) { Refuse(ms, never); return; }
                turn = quarters;
                awaiting = false;
            }));
        }

        // Nothing of it is shown: it is stopped, and whoever asked is told.
        void Refuse(double ms, bool never) {
            long was = token;
            playing = false;
            token = 0;
            loaded = "";
            Drop();
            if (ready) session.Command("stop");
            Tell(was, ms, never);
        }

        void Tell(long was, double ms, bool never) {
            try { owner.Refused?.Invoke(was, ms, never); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }

        // Drawn so much bigger that the picture in it is as big as was asked.
        (int, int, int, int, int, int)? PartOf(CoverTrim cut, long videoWidth, long videoHeight) {
            if (!cut.IsWholeClip(videoWidth, videoHeight)) return null;
            var (x, y, wide, tall) = cut.Dots((int)videoWidth, (int)videoHeight);
            int w = SceneSource.SizeFor(width * (double)videoWidth / wide), h = SceneSource.SizeFor(height * (double)videoHeight / tall);
            int left = (int)Math.Ceiling(x * (double)w / videoWidth), top = (int)Math.Ceiling(y * (double)h / videoHeight);
            int right = (int)Math.Floor((x + wide) * (double)w / videoWidth), bottom = (int)Math.Floor((y + tall) * (double)h / videoHeight);
            // (Made smaller, the dot beside the black has some of it.)
            if (x > 0) left++;
            if (y > 0) top++;
            if (x + wide < videoWidth) right--;
            if (y + tall < videoHeight) bottom--;
            return right - left < 1 || bottom - top < 1 ? null : (w, h, left, top, right - left, bottom - top);
        }

        int IMpvListener.Idle() {
            if (render != 0 && Interlocked.Exchange(ref signal, 0) == 1) {
                bool frame = (mpv_render_context_update(render) & RenderUpdateFrame) != 0;
                if (frame) Draw();
            }
            if (checking && loaded.Length > 0) {
                if (checkAt != 0 && Environment.TickCount64 >= checkAt) { checkAt = 0; Check(loaded); }
                if (checkAt != 0) { lastUsed = Environment.TickCount64; return (int)Math.Max(1, checkAt - Environment.TickCount64); }
            }
            if (playing) { lastUsed = Environment.TickCount64; return -1; }
            long idle = Environment.TickCount64 - lastUsed;
            if (idle >= RestMs) {
                // Decided together with whoever may be asking this very moment: a request handed to this player
                // and not taken up yet keeps it up, and one that comes after this goes to a new player.
                lock (owner.gate) {
                    if (owner.requests != handled && ReferenceEquals(owner.worker, this)) return 50;
                    closing = true;
                }
                session.Shutdown();
                return -1;
            }
            return (int)Math.Max(100, RestMs - idle);
        }

        // Draws the picture that is due into memory of our own. While nothing is playing the player is still told
        // "drawn" (so it never waits for us), into nothing.
        void Draw() {
            if (!playing || awaiting || width < 4 || height < 4 || loaded.Length == 0) { Skip(); return; }
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            var only = part;
            // (A picture stored lying on its side is drawn as it is stored, and turned upright below.)
            bool sideways = only == null && turn % 180 != 0;
            int w = only?.Width ?? (sideways ? height : width), h = only?.Height ?? (sideways ? width : height), stride = (w * 4 + 63) / 64 * 64, need = stride * (only == null ? h : h + 1) + 64;
            if (!spare.TryTake(out byte[]? block) || block.Length < need) block = GC.AllocateUninitializedArray<byte>(need, pinned: true);
            using var text = new Strings();
            int* dims = stackalloc int[2];
            dims[0] = w; dims[1] = h;
            nuint line = (nuint)stride;
            int noWait = 0;
            // (The block is pinned for its whole life, so its address holds while the renderer writes.)
            byte* start = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(block));
            byte* aligned = (byte*)(((nint)start + 63) / 64 * 64);
            var parameters = stackalloc RenderParam[6];
            parameters[0] = new RenderParam { Type = RenderSwSize, Data = dims };
            parameters[1] = new RenderParam { Type = RenderSwFormat, Data = text.Add("bgr0") };
            parameters[2] = new RenderParam { Type = RenderSwStride, Data = &line };
            parameters[3] = new RenderParam { Type = RenderSwPointer, Data = aligned };
            parameters[4] = new RenderParam { Type = RenderBlockForTargetTime, Data = &noWait };
            parameters[5] = default;
            if (mpv_render_context_render(render, parameters) < 0) { spare.Add(block); return; }
            if (only == null && turn != 0) {
                int upW = sideways ? h : w, upH = sideways ? w : h, upStride = (upW * 4 + 63) / 64 * 64, upNeed = upStride * upH + 64;
                if (!spare.TryTake(out byte[]? upright) || upright.Length < upNeed) upright = GC.AllocateUninitializedArray<byte>(upNeed, pinned: true);
                byte* upStart = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(upright));
                byte* upAligned = (byte*)(((nint)upStart + 63) / 64 * 64);
                Turn(aligned, w, h, stride, upAligned, upStride, turn);
                if (spare.Count < 4) spare.Add(block);
                block = upright;
                start = upStart;
                aligned = upAligned;
                (w, h, stride) = (upW, upH, upStride);
            }
            var made = new TileFrame {
                Block = block, Offset = (int)(aligned - start) + (only is { } p ? p.Y * stride + p.X * 4 : 0), Width = only?.Wide ?? w, Height = only?.Tall ?? h, Stride = stride, Token = token,
            };
            var old = Interlocked.Exchange(ref newest, made);
            if (old != null) Recycle(old);
            Drawn++;
            LastDrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (LastDrawMs > MostDrawMs) MostDrawMs = LastDrawMs;
            try { owner.FrameReady?.Invoke(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }

        // Turns a picture clockwise by a quarter, a half or three quarters of a turn into another block.
        static void Turn(byte* from, int w, int h, int stride, byte* to, int toStride, int quarters) {
            for (int y = 0; y < h; y++) {
                uint* row = (uint*)(from + (nint)y * stride);
                for (int x = 0; x < w; x++) {
                    var (tx, ty) = quarters switch { 90 => (h - 1 - y, x), 180 => (w - 1 - x, h - 1 - y), _ => (y, w - 1 - x) };
                    *(uint*)(to + (nint)ty * toStride + tx * 4) = row[x];
                }
            }
        }

        void Skip() {
            int skip = 1, noWait = 0;
            var parameters = stackalloc RenderParam[3];
            parameters[0] = new RenderParam { Type = RenderSkipRendering, Data = &skip };
            parameters[1] = new RenderParam { Type = RenderBlockForTargetTime, Data = &noWait };
            parameters[2] = default;
            mpv_render_context_render(render, parameters);
        }
    }
}
