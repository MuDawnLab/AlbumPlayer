namespace AlbumPlayer.Tests;

public class SubtitleViewTests {
    [Fact]
    public void SubtitleView() {
        FileEntry Video(string name) => new() { Name = name, Kind = MediaKind.Video };
        var folder = new FolderListing {
            Path = @"C:\Sample", Files = [Video("A.mp4"), Video("A.2.mp4"), Video("B.mp4"), Video("C.mkv")],
            Subtitles = ["A.2.en.srt", "A.2.ko.srt", "B (kor 2).srt", "B (2).srt"]
        };
        Assert.Null(folder.SubtitleFor("A.mp4"));
        Assert.Equal("A.2.ko.srt", folder.SubtitleFor("A.2.mp4"));
        Assert.Equal("B (kor 2).srt", Assert.Single(folder.MatchingSubtitles("B.mp4")));
        var session = new ViewSession(TileComposer.Compose([folder], LibraryModel.Empty));
        var dates = new Dictionary<string, SubtitleDates> {
            [session.Source[1].Path] = new(11, 12),
            [session.Source[2].Path] = new(14, 14),
            [session.Source[3].Path] = default
        };
        var query = new ViewQuery { Sort = SortKind.SubtitleOrder, Subtitles = dates, Descending = true };
        Assert.Equal(["B.mp4", "A.2.mp4", "C.mkv", "A.mp4"], session.Apply(query).Tiles.Select(t => t.Name));
        var filtered = query with { SubtitlesOnly = true, Descending = false };
        Assert.Equal(["A.2.mp4", "B.mp4", "C.mkv"], session.Apply(filtered).Tiles.Select(t => t.Name));
        Assert.Equal("B.mp4", Assert.Single(session.Apply(filtered with { Search = "B", Formats = new HashSet<string> { "MP4" } }).Tiles).Name);
        Assert.Equal(4, session.Apply(ViewQuery.Plain).Originals);
    }

    [Fact]
    public void Recently_viewed_puts_the_last_viewed_first_and_the_rest_by_name() {
        FileEntry Photo(string name) => new() { Name = name, Kind = MediaKind.Photo };
        var folder = new FolderListing { Path = @"C:\Sample", Files = [Photo("a.jpg"), Photo("b.jpg"), Photo("c.jpg"), Photo("d.jpg")] };
        var session = new ViewSession(TileComposer.Compose([folder], LibraryModel.Empty));
        string Path(string name) => session.Source.First(t => t.Name == name).Path;
        var viewed = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { [Path("c.jpg").ToUpperInvariant()] = 30, [Path("b.jpg")] = 50 };
        var query = new ViewQuery { Sort = SortKind.RecentlyViewed, Descending = ViewQuery.NaturalDirection(SortKind.RecentlyViewed), Viewed = viewed };
        Assert.Equal(["b.jpg", "c.jpg", "a.jpg", "d.jpg"], session.Apply(query).Tiles.Select(t => t.Name));
        Assert.Equal(["c.jpg", "b.jpg", "a.jpg", "d.jpg"], session.Apply(query with { Descending = false }).Tiles.Select(t => t.Name));
        Assert.Equal(["a.jpg", "b.jpg", "c.jpg", "d.jpg"], session.Apply(query with { Viewed = null }).Tiles.Select(t => t.Name));
        Assert.Null(Place.Parse("recent"));
    }
}
