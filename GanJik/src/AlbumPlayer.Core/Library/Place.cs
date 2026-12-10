namespace AlbumPlayer.Core;

/// <summary>What kind of page a folder window is on.</summary>
public enum PlaceKind {
    /// <summary>One folder: what is right inside it.</summary>
    Folder,
    /// <summary>A folder with everything under it in one page ("show subfolders too"), inside an added folder.</summary>
    Scope,
    /// <summary>Everything in the folders added to GanJik, cover or not.</summary>
    Everything,
    /// <summary>Every cover.</summary>
    Covered,
    /// <summary>Everything that has no cover yet.</summary>
    Uncovered,
    /// <summary>The drives of this computer.</summary>
    ThisPc,
    /// <summary>Every original that carries one of some tags, whatever folder it is in. The tags are in
    /// <see cref="Place.Path"/>, with a tab between them.</summary>
    Tagged,
    /// <summary>The covers in the cover bin.</summary>
    CoverBin,
    /// <summary>Groups of the same pictures in the folders chosen for it (the similar-photo collection).</summary>
    Similar,
    /// <summary>Only the folders the person chose, their files in one page ("특정폴더만 모아 보기"). The folders are in <see
    /// cref="Place.Path"/>, with a tab between them, in the order they were chosen; with everything under each when <see
    /// cref="Place.Deep"/>.</summary>
    Together,
    /// <summary>The files looked at in a large view, the newest first (최근 본 것).</summary>
    Recent,
}

/// <summary>
/// Where a folder window is: a folder, a folder with everything under it, or one of the collections. The window
/// asks this what it shows, instead of telling pages apart by their names.
/// </summary>
/// <param name="Deep">A page of chosen folders (<see cref="PlaceKind.Together"/>) shows what is under each of them too ("하위 폴더까지 한 번에
/// 보기"). Always false for every other page.</param>
public sealed record Place(PlaceKind Kind, string Path = "", bool Deep = false) {
    public static readonly Place Everything = new(PlaceKind.Everything);
    public static readonly Place Covered = new(PlaceKind.Covered);
    public static readonly Place Uncovered = new(PlaceKind.Uncovered);
    public static readonly Place ThisPc = new(PlaceKind.ThisPc);

    public static readonly Place CoverBin = new(PlaceKind.CoverBin);
    public static readonly Place Similar = new(PlaceKind.Similar);
    public static readonly Place Recent = new(PlaceKind.Recent);

    public static Place Folder(string path) => new(PlaceKind.Folder, PathText.TrimEnd(path));
    public static Place Scope(string path) => new(PlaceKind.Scope, PathText.TrimEnd(path));
    /// <summary>The originals that carry any of these tags (in the order given).</summary>
    public static Place Tagged(IEnumerable<string> tags) => new(PlaceKind.Tagged, string.Join("\t", tags.Select(TagTable.Clean).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)));

    /// <summary>The tags of a tag page; empty for any other page.</summary>
    public IReadOnlyList<string> Tags => Kind == PlaceKind.Tagged && Path.Length > 0 ? Path.Split('\t') : [];

    /// <summary>Only these folders, in one page (each folder once, in the order given).</summary>
    public static Place Together(IEnumerable<string> folders, bool deep) =>
        new(PlaceKind.Together, string.Join("\t", folders.Where(f => f.Length > 0).Select(PathText.TrimEnd).Distinct(StringComparer.OrdinalIgnoreCase)), deep);

    /// <summary>The folders of a page of chosen folders; empty for any other page.</summary>
    public IReadOnlyList<string> Members => Kind == PlaceKind.Together && Path.Length > 0 ? Path.Split('\t') : [];

    /// <summary>The folders this page shows the files of (with what is under them where it shows that too): a folder's own, the chosen
    /// ones of a page of chosen folders; empty for a collection.</summary>
    public IReadOnlyList<string> Folders => HasPath ? [Path] : Members;

    /// <summary>Shows what is under its folders too.</summary>
    public bool ShowsUnder => Kind == PlaceKind.Scope || Kind == PlaceKind.Together && Deep;

    /// <summary>The page of these folders: one folder by itself (with what is under it when <paramref name="deep"/>), or the chosen ones
    /// together. Null for none.</summary>
    public static Place? Of(IReadOnlyList<string> folders, bool deep) => folders.Count switch {
        0 => null,
        1 => deep ? Scope(folders[0]) : Folder(folders[0]),
        _ => Together(folders, deep),
    };

    /// <summary>The same page after a folder got another path (its own, one of its chosen folders, or one above them).</summary>
    public Place Moved(string from, string to) {
        string was = PathText.TrimEnd(from), now = PathText.TrimEnd(to);
        string Now(string path) => PathText.IsUnder(path, was) ? now + PathText.TrimEnd(path)[was.Length..] : path;
        if (HasPath) return PathText.IsUnder(Path, was) ? this with { Path = Now(Path) } : this;
        if (Kind != PlaceKind.Together || !Members.Any(m => PathText.IsUnder(m, was))) return this;
        return Together(Members.Select(Now), Deep);
    }

    /// <summary>The names of the chosen folders as they are shown. A name that two of them share gets the name of the folder it is in
    /// ("짤 (사진)"), and its whole path when that is the same too.</summary>
    public static IReadOnlyList<string> NamesOf(IReadOnlyList<string> folders) {
        static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static string Above(string path) => PathText.Parent(path) is { } parent ? PathText.NameOf(parent) : "";
        var names = folders.Select(PathText.NameOf).ToList();
        var shown = new string[folders.Count];
        for (int i = 0; i < folders.Count; i++) {
            bool shared = false, sharedAbove = false;
            for (int k = 0; k < folders.Count; k++) {
                if (k == i || !Eq(names[k], names[i])) continue;
                shared = true;
                sharedAbove |= Eq(Above(folders[k]), Above(folders[i]));
            }
            string above = Above(folders[i]);
            shown[i] = !shared ? names[i] : sharedAbove || above.Length == 0 ? names[i] + " (" + folders[i] + ")" : names[i] + " (" + above + ")";
        }
        return shown;
    }

    public bool IsFolder => Kind == PlaceKind.Folder;
    /// <summary>A page of the app's own (shown under <see cref="PlaceTexts.Own"/> in the address bar), not a place on a disk.</summary>
    public bool IsCollection => Kind is PlaceKind.Everything or PlaceKind.Covered or PlaceKind.Uncovered or PlaceKind.Tagged or PlaceKind.CoverBin or PlaceKind.Similar or PlaceKind.Together or PlaceKind.Recent;
    /// <summary>A page that gathers files of many folders (the cover filter at the bottom then filters without reading again).</summary>
    public bool Gathers => Kind is PlaceKind.Scope or PlaceKind.Everything or PlaceKind.Covered or PlaceKind.Uncovered or PlaceKind.Tagged or PlaceKind.CoverBin or PlaceKind.Similar or PlaceKind.Together or PlaceKind.Recent;
    public bool HasPath => Kind is PlaceKind.Folder or PlaceKind.Scope;

    public bool Equals(Place? other) => other != null && Kind == other.Kind && Deep == other.Deep && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(Kind, Deep, StringComparer.OrdinalIgnoreCase.GetHashCode(Path));

    /// <summary>How it is remembered between runs ("the last place").</summary>
    public string ToStored() => Kind switch {
        PlaceKind.Folder => "folder|" + Path,
        PlaceKind.Scope => "scope|" + Path,
        PlaceKind.Everything => "everything",
        PlaceKind.Covered => "covered",
        PlaceKind.Uncovered => "uncovered",
        PlaceKind.Tagged => "tag|" + Path,
        PlaceKind.CoverBin => "coverbin",
        PlaceKind.Similar => "similar",
        PlaceKind.Together => "together|" + (Deep ? "1|" : "0|") + Path,
        PlaceKind.Recent => "recent",
        _ => "pc",
    };

    public static Place? Parse(string? stored) {
        if (string.IsNullOrEmpty(stored)) return null;
        if (stored.StartsWith("folder|", StringComparison.Ordinal) && stored.Length > 7) return Folder(stored[7..]);
        if (stored.StartsWith("scope|", StringComparison.Ordinal) && stored.Length > 6) return Scope(stored[6..]);
        if (stored.StartsWith("tag|", StringComparison.Ordinal) && stored.Length > 4) return Tagged(stored[4..].Split('\t'));
        if (stored.StartsWith("together|", StringComparison.Ordinal) && stored.Length > 11)
            return Of(stored[11..].Split('\t', StringSplitOptions.RemoveEmptyEntries).Select(PathText.TrimEnd).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), stored[9] == '1');
        return stored switch { "everything" => Everything, "covered" => Covered, "uncovered" => Uncovered, "pc" => ThisPc, "coverbin" => CoverBin, "similar" => Similar, "recent" => Recent, _ => null };
    }

    /// <summary>The window's title: the folder's name, or the collection's.</summary>
    public string Title => Kind switch {
        PlaceKind.Folder or PlaceKind.Scope => PathText.NameOf(Path),
        PlaceKind.Everything => PlaceTexts.Everything.Now,
        PlaceKind.Covered => PlaceTexts.Covered.Now,
        PlaceKind.Uncovered => PlaceTexts.Uncovered.Now,
        PlaceKind.Tagged => PlaceTexts.Tagged.Format(string.Join(", ", Tags)),
        PlaceKind.CoverBin => PlaceTexts.CoverBin.Now,
        PlaceKind.Similar => PlaceTexts.Similar.Now,
        PlaceKind.Together => string.Join(" + ", NamesOf(Members)),
        PlaceKind.Recent => PlaceTexts.Recent.Now,
        _ => PlaceTexts.ThisPc.Now,
    };

    /// <summary>What the address bar shows as text when typed into ("간직하기\전체 모음", "E:\Photos").</summary>
    public string AddressText => Kind switch {
        PlaceKind.Folder or PlaceKind.Scope => Path,
        PlaceKind.ThisPc => PlaceTexts.ThisPc.Now,
        // (Typed back in, "#dog#cat" is read as those tags again.)
        PlaceKind.Tagged => PlaceTexts.Own.Now + "\\#" + string.Join("#", Tags.Select(t => t.Replace("#", "##"))),
        _ => PlaceTexts.Own.Now + "\\" + Title,
    };

    // "#dog#cat": two tags. A # that is part of a name is written twice ("#C##" is the tag C#), which is also how
    // the address bar writes it.
    static List<string> TypedTags(string typed) {
        var tags = new List<string>();
        var one = new System.Text.StringBuilder();
        for (int i = 1; i < typed.Length; i++) {
            char c = typed[i];
            if (c != '#') { one.Append(c); continue; }
            if (i + 1 < typed.Length && typed[i + 1] == '#') { one.Append('#'); i++; continue; }
            tags.Add(one.ToString());
            one.Clear();
        }
        tags.Add(one.ToString());
        return tags;
    }

    /// <summary>What was typed into the address bar, read as a place: a collection by its name in either language
    /// (with or without the name of the app's own places before it, or the app's), "This PC", or a path. Null when it is none of these.</summary>
    public static Place? FromTyped(string typed) {
        string text = typed.Trim().Trim('"').Trim();
        if (text.Length == 0) return null;
        string tail = text;
        foreach (string app in new[] { PlaceTexts.Own.Ko, PlaceTexts.Own.En, AppInfo.NameKo, AppInfo.Name })
            if (tail.StartsWith(app + "\\", StringComparison.OrdinalIgnoreCase)) tail = tail[(app.Length + 1)..];
        foreach (var (place, name) in new[] {
            (Everything, PlaceTexts.Everything), (Covered, PlaceTexts.Covered), (Uncovered, PlaceTexts.Uncovered), (ThisPc, PlaceTexts.ThisPc), (CoverBin, PlaceTexts.CoverBin), (Similar, PlaceTexts.Similar), (Recent, PlaceTexts.Recent) })
            if (string.Equals(tail, name.Ko, StringComparison.OrdinalIgnoreCase) || string.Equals(tail, name.En, StringComparison.OrdinalIgnoreCase)) return place;
        // "#dog" (or "#dog #cat") goes to the page of those tags.
        if (tail.StartsWith('#') && tail.Length > 1) return Tagged(TypedTags(tail));
        string path = PathText.Clean(Environment.ExpandEnvironmentVariables(text));
        return PathText.LooksLikePath(path) ? Folder(path) : null;
    }
}

public static class PlaceTexts {
    public static string AppName => L.P(AppInfo.NameKo, AppInfo.Name);
    /// <summary>Root label for the app's own virtual collections in the folder tree and address bar.
    /// The program itself is called <see cref="AppName"/>.</summary>
    public static readonly LocalText Own = new("간직하기", AppInfo.Name);
    public static readonly LocalText Everything = new("전체 모음", "Everything");
    public static readonly LocalText Covered = new("썸네일 O 모음", "Thumbnails");
    public static readonly LocalText Uncovered = new("썸네일 X 모음", "No thumbnail yet");
    public static readonly LocalText ThisPc = new("내 PC", "This PC");
    public static readonly LocalText Network = new("네트워크", "Network");
    public static readonly LocalText Tagged = new("태그: {0}", "Tag: {0}");
    public static readonly LocalText CoverBin = new("썸네일 휴지통", "Thumbnail bin");
    public static readonly LocalText Similar = new("비슷한 사진 모음", "Similar photos");
    public static readonly LocalText Recent = new("최근 본 것", "Recently viewed");
    /// <summary>The order of the files looked at, as the sort button says it.</summary>
    public static readonly LocalText RecentOrder = new("최근 본 순서", "Recently viewed first");
    public static readonly LocalText ClearRecent = new("최근 본 것 지우기", "Clear recently viewed");
    public static readonly LocalText ClearRecentAsk = new("최근 본 것을 지울까요?", "Clear recently viewed?");
    public static readonly LocalText ClearRecentBody = new("본 파일 목록과 폴더마다 마지막으로 본 파일이 지워지고, 되돌릴 수 없어요. 파일은 그대로예요.",
        "The list of files viewed and, for every folder, the file viewed last are deleted, and this can't be undone. The files stay as they are.");
    public static readonly LocalText ClearRecentYes = new("지우기", "Clear");
    public static readonly LocalText RecentEmpty = new("아직 뷰어창에서 본 파일이 없어요", "No files viewed yet");
    public static readonly LocalText RecentEmptyNote = new("뷰어창에서 파일을 열면 여기에 최근 것부터 나와요. 이 컴퓨터에만 저장돼요.",
        "Files you open in the viewer show here, the newest first. They are kept on this computer only.");
    public static readonly LocalText RecentOffNote = new("설정의 ‘최근 본 것 기억하기’가 꺼져 있어서 기억하지 않아요.",
        "‘Remember what you viewed’ is off in the settings, so nothing is remembered.");
    public static readonly LocalText Together = new("특정폴더만 모아 보기", "View only certain folders together");
}

/// <summary>Where a window has been: back and forward, like File Explorer. Each visit remembers how its page was
/// left (where it was scrolled to, which formats were shown), so coming back puts it as it was.</summary>
public sealed class PlaceHistory {
    public sealed class Visit {
        public required Place Place { get; set; }
        /// <summary>The drive (its record) the place was on when it was gone to; 0 when it has none. Letters change, this does not.</summary>
        public long VolumeId { get; set; }
        /// <summary>The tile at the top of the page when it was left, to scroll back to.</summary>
        public string TopTile { get; set; } = "";
        public IReadOnlySet<string>? Formats { get; set; }
        public string Search { get; set; } = "";
    }

    readonly List<Visit> visits = new();
    int at = -1;
    const int Most = 200;

    public Visit? Current => at >= 0 ? visits[at] : null;
    public bool CanGoBack => at > 0;
    public bool CanGoForward => at >= 0 && at < visits.Count - 1;

    /// <summary>Goes to a new place: what was ahead is forgotten. Going to the place already on screen adds nothing.</summary>
    public Visit Go(Place place) {
        if (Current != null && Current.Place.Equals(place)) return Current;
        if (at < visits.Count - 1) visits.RemoveRange(at + 1, visits.Count - at - 1);
        visits.Add(new Visit { Place = place });
        if (visits.Count > Most) visits.RemoveAt(0);
        at = visits.Count - 1;
        return visits[at];
    }

    /// <summary>Each visit is asked where its place is now (a folder got another path, a drive another letter).</summary>
    public void Rewrite(Func<Visit, Place> now) { foreach (var visit in visits) visit.Place = now(visit); }

    /// <summary>Another place takes the one of the visit on screen: no step is added, and what is ahead stays.</summary>
    public Visit Replace(Place place) {
        if (at < 0) return Go(place);
        return visits[at] = new Visit { Place = place };
    }

    public Visit? Back() => CanGoBack ? visits[--at] : null;
    public Visit? Forward() => CanGoForward ? visits[++at] : null;

    /// <summary>The places behind and ahead, nearest first (for a list under the buttons).</summary>
    public IReadOnlyList<Place> Behind => visits.Take(Math.Max(0, at)).Reverse().Select(v => v.Place).ToList();
    public IReadOnlyList<Place> Ahead => visits.Skip(at + 1).Select(v => v.Place).ToList();

    /// <summary>A place that no longer exists is taken out of the history (its folder was removed).</summary>
    public void Forget(Func<Place, bool> gone) {
        for (int i = visits.Count - 1; i >= 0; i--) {
            if (i == at || !gone(visits[i].Place)) continue;
            visits.RemoveAt(i);
            if (i < at) at--;
        }
    }
}
