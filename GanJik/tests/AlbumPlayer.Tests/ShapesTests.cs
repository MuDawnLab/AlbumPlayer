namespace AlbumPlayer.Tests;

public class LightTests {
    [Theory]
    [InlineData(0, LightStyle.Soft, 0)]
    [InlineData(40, LightStyle.Soft, 40)]
    [InlineData(-40, LightStyle.Soft, -40)]
    [InlineData(40, LightStyle.Sheet, 1040)]
    [InlineData(-40, LightStyle.Sheet, -1040)]
    [InlineData(100, LightStyle.Dark, 2100)]
    [InlineData(-100, LightStyle.Dark, -2100)]
    [InlineData(250, LightStyle.Soft, 100)]
    public void A_value_carries_the_level_and_the_style(int level, LightStyle style, int value) {
        Assert.Equal(value, Light.Encode(level, style));
        if (value != 0) {
            Assert.Equal(style, Light.Style(value));
            Assert.Equal(Math.Clamp(level, -100, 100), Light.Level(value));
        }
    }

    [Fact]
    public void The_4_key_goes_through_the_five_types_and_round() {
        Assert.Equal(LightStyle.Even, Light.NextStyle(LightStyle.Soft));
        Assert.Equal(LightStyle.Dark, Light.NextStyle(LightStyle.Even));
        Assert.Equal(LightStyle.Clean, Light.NextStyle(LightStyle.Dark));
        Assert.Equal(LightStyle.Sheet, Light.NextStyle(LightStyle.Clean));
        Assert.Equal(LightStyle.Soft, Light.NextStyle(LightStyle.Sheet));
    }

    [Fact]
    public void Zero_changes_nothing() {
        byte[] table = Light.Table(0);
        for (int v = 0; v < 256; v++) Assert.Equal(v, table[v]);
        Assert.Equal(Light.Curve.Identity, Light.CurveOf(0));
    }

    [Fact]
    public void Soft_brighter_lays_a_thin_veil_and_never_passes_white() {
        byte[] table = Light.Table(Light.Encode(100, LightStyle.Soft));
        Assert.Equal(10, table[0]);      // the veil at +100: black becomes 10 of 255
        Assert.Equal(255, table[255]);
        for (int v = 1; v < 256; v++) Assert.True(table[v] >= table[v - 1]);   // never turns back
        // +63 is the square curve (n=2) with a veil of 0.0252: 0.5 → 0.0252 + 0.9748·0.75
        var curve = Light.CurveOf(63);
        Assert.Equal(Math.Pow(3, 0.63), curve.S, 12);
        Assert.Equal(0.04 * 0.63, curve.B, 12);
    }

    [Fact]
    public void Soft_darker_never_goes_below_black_or_changes_white() {
        byte[] table = Light.Table(Light.Encode(-100, LightStyle.Soft));
        Assert.Equal(0, table[0]);
        Assert.Equal(255, table[255]);
        Assert.True(table[128] < 128);
    }

    [Fact]
    public void Milky_is_a_sheet_over_the_picture_at_most_half_thick() {
        // The sheet is at most half (SheetCap 0.5): +100 is x·0.5 + 0.5, −50 is x·(1 − 0.25).
        byte[] white = Light.Table(Light.Encode(100, LightStyle.Sheet));
        Assert.Equal(128, white[0]);
        Assert.Equal(255, white[255]);
        byte[] half = Light.Table(Light.Encode(-50, LightStyle.Sheet));
        Assert.Equal(0, half[0]);
        Assert.Equal(191, half[255]);
    }

    [Fact]
    public void See_in_the_dark_lifts_the_dark_parts_most() {
        byte[] table = Light.Table(Light.Encode(100, LightStyle.Dark));
        Assert.Equal(0, table[0]);
        Assert.Equal(255, table[255]);
        Assert.True(table[32] - 32 > table[224] - 224);
        var curve = Light.CurveOf(Light.Encode(100, LightStyle.Dark));
        Assert.Equal(Math.Pow(3.5, -1), curve.P, 12);
        Assert.Equal(0.01, curve.E);
    }

    [Fact]
    public void The_five_numbers_travel_as_text() {
        var values = new AdjustValues(Light.Encode(30, LightStyle.Dark), -20, 15, -100, 60);
        Assert.Equal("2030:-20:15:-100:60", values.KeyText());
        Assert.True(AdjustValues.TryParse(values.KeyText(), out var back));
        Assert.Equal(values, back);
        Assert.False(AdjustValues.TryParse("1:2:3", out _));
        Assert.False(AdjustValues.TryParse("a:b:c:d:e", out _));
        Assert.False(AdjustValues.TryParse(null, out _));
    }

    [Fact]
    public void Numbers_out_of_range_are_brought_back_in() {
        // 5000 is past the last type's mark (Even, 4000): that type at its most.
        var clamped = new AdjustValues(5000, 300, -300, 101, -5).Clamped();
        Assert.Equal(new AdjustValues(Light.Encode(100, LightStyle.Even), 100, -100, 100, 0), clamped);
        Assert.True(AdjustValues.None.IsIdentity);
        Assert.False(new AdjustValues(Sharpness: 1).IsIdentity);
        Assert.True(new AdjustValues(Sharpness: 1).HasBeyondBrightness);
        Assert.False(new AdjustValues(Brightness: 10).HasBeyondBrightness);
    }
}

public class PlacesTests {
    static readonly VolumeRecord External = new() { Id = 7, Serial = 0xABCD1234, TotalBytes = 2_000_000_000_000, FileSystem = "NTFS", LastLetter = "E" };
    static readonly VolumeRecord Stick = new() { Id = 9, Serial = 0x11112222, TotalBytes = 64_000_000_000, FileSystem = "exFAT", LastLetter = "F" };

    static MountedVolume Drive(string letter, VolumeRecord like, DriveKind kind = DriveKind.Fixed) =>
        new() { Letter = letter, Serial = like.Serial, TotalBytes = like.TotalBytes, FileSystem = like.FileSystem, Kind = kind };

    [Fact]
    public void A_new_drive_letter_changes_nothing_in_the_records() {
        var place = new StoredPath(7, @"\Photos\Trip\a.mp4");
        var before = new VolumeTable([External, Stick], [Drive("E", External)]);
        var after = new VolumeTable([External, Stick], [Drive("G", External)]);
        Assert.Equal(@"E:\Photos\Trip\a.mp4", before.FullPath(place));
        Assert.Equal(@"G:\Photos\Trip\a.mp4", after.FullPath(place));
        Assert.True(after.TryStore(@"G:\Photos\Trip\a.mp4", out var stored));
        Assert.Equal(place, stored);
    }

    [Fact]
    public void An_unplugged_drive_has_no_path_right_now() {
        var table = new VolumeTable([External, Stick], [Drive("E", External)]);
        Assert.True(table.IsPluggedIn(7));
        Assert.False(table.IsPluggedIn(9));
        Assert.Null(table.FullPath(new StoredPath(9, @"\a.jpg")));
        Assert.False(table.TryStore(@"F:\a.jpg", out _));
    }

    [Fact]
    public void Two_disks_with_the_same_numbers_are_not_linked_by_themselves() {
        // A disk cloned whole has the same serial, size and file system.
        var table = new VolumeTable([External], [Drive("E", External), Drive("H", External)]);
        Assert.True(table.IsUnclear(7));
        Assert.False(table.IsPluggedIn(7));
        Assert.Null(table.FullPath(new StoredPath(7, @"\a.jpg")));
        Assert.False(table.TryStore(@"E:\a.jpg", out _));
        Assert.Empty(table.Unknown);
    }

    [Fact]
    public void One_disk_that_fits_two_records_is_not_linked_either() {
        var twin = External with { Id = 8 };
        var table = new VolumeTable([External, twin], [Drive("E", External)]);
        Assert.True(table.IsUnclear(7));
        Assert.True(table.IsUnclear(8));
        Assert.Null(table.FullPath(new StoredPath(7, @"\a.jpg")));
    }

    [Fact]
    public void Size_and_file_system_tell_apart_drives_with_the_same_serial() {
        var other = new MountedVolume { Letter = "K", Serial = External.Serial, TotalBytes = 500_000_000_000, FileSystem = "NTFS" };
        var table = new VolumeTable([External], [Drive("E", External), other]);
        Assert.True(table.IsPluggedIn(7));
        Assert.Equal("K", Assert.Single(table.Unknown).Letter);
    }

    [Fact]
    public void A_network_place_keeps_its_whole_path() {
        var table = new VolumeTable([External], []);
        Assert.True(table.TryStore(@"\\nas\media\clips\a.mp4", out var place));
        Assert.True(place.IsNetwork);
        Assert.Equal(@"\\nas\media\clips\a.mp4", table.FullPath(place));
        Assert.True(table.TryStore(@"\\?\UNC\nas\media\b.mp4", out var longForm));
        Assert.Equal(@"\\nas\media\b.mp4", longForm.Path);
    }

    [Theory]
    [InlineData(@"E:\Photos\", @"\Photos")]
    [InlineData(@"E:\", @"\")]
    [InlineData(@"E:/Photos/Trip", @"\Photos\Trip")]
    [InlineData(@"\\?\E:\Photos", @"\Photos")]
    public void Paths_are_stored_one_way(string full, string stored) {
        var table = new VolumeTable([External], [Drive("E", External)]);
        Assert.True(table.TryStore(full, out var place));
        Assert.Equal(stored, place.Path);
        Assert.Equal(7, place.VolumeId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a.jpg")]
    [InlineData(@"..\a.jpg")]
    [InlineData("E:a.jpg")]
    public void What_is_not_a_drive_or_network_path_is_not_stored(string path) {
        var table = new VolumeTable([External], [Drive("E", External)]);
        Assert.False(table.TryStore(path, out _));
    }

    [Fact]
    public void Inside_a_folder_means_the_folder_or_below_not_a_longer_name() {
        var folder = new StoredPath(7, @"\Photos");
        Assert.True(new StoredPath(7, @"\Photos").IsUnder(folder));
        Assert.True(new StoredPath(7, @"\photos\Trip\a.jpg").IsUnder(folder));
        Assert.False(new StoredPath(7, @"\Photos2\a.jpg").IsUnder(folder));
        Assert.False(new StoredPath(9, @"\Photos\a.jpg").IsUnder(folder));
        Assert.True(new StoredPath(7, @"\a.jpg").IsUnder(new StoredPath(7, @"\")));
    }

    [Fact]
    public void Places_compare_without_regard_to_case() {
        Assert.Equal(new StoredPath(7, @"\Photos\A.JPG"), new StoredPath(7, @"\photos\a.jpg"));
        Assert.Equal(new StoredPath(7, @"\Photos\A.JPG").GetHashCode(), new StoredPath(7, @"\photos\a.jpg").GetHashCode());
        Assert.Equal("a.jpg", new StoredPath(7, @"\Photos\a.jpg").Name);
        Assert.Equal(new StoredPath(7, @"\Photos"), new StoredPath(7, @"\Photos\a.jpg").Parent);
        Assert.Equal(new StoredPath(7, @"\"), new StoredPath(7, @"\Photos").Parent);
        Assert.Equal(new StoredPath(7, @"\Photos\a.jpg"), new StoredPath(7, @"\Photos").Child("a.jpg"));
        Assert.Equal(new StoredPath(7, @"\a.jpg"), new StoredPath(7, @"\").Child("a.jpg"));
    }

    [Fact]
    public void File_numbers_are_trusted_only_on_local_ntfs() {
        Assert.True(Drive("E", External, DriveKind.Removable).FileIdsTrusted);
        Assert.False(Drive("F", Stick, DriveKind.Removable).FileIdsTrusted);
        Assert.False(Drive("E", External, DriveKind.Unknown).FileIdsTrusted);
    }

    [Fact]
    public void Cover_files_sit_in_small_folders_by_number_and_revision() {
        var paths = new AppPaths(@"C:\data\GanJik");
        Assert.Equal(@"C:\data\GanJik\covers\2c\300\cover-1.jpg", paths.CoverFile(300, 1));
        Assert.Equal(@"C:\data\GanJik\covers\2c\300\clip-3.mp4", paths.ClipFile(300, 3));
        Assert.Equal(@"C:\data\GanJik\tiles\ab\abcdef.jpg", paths.TileFile("abcdef"));
        Assert.Equal(@"C:\data\GanJik\library.sqlite", paths.LibraryDb);
        Assert.Equal(@"C:\data\GanJik\cache.sqlite", paths.CacheDb);
    }

    [Fact]
    public void A_cut_knows_its_shape() {
        var crop = new CropFraction(0.25, 0, 0.5, 1);
        Assert.Equal(960.0 / 1080, crop.AspectOn(1920, 1080), 12);
        Assert.False(crop.IsEmpty);
        Assert.True(new CropFraction(0, 0, 0, 1).IsEmpty);
        var cover = new CoverRecord { ItemId = 1, Width = 1350, Height = 2400 };
        Assert.Equal(0.5625, cover.Aspect);
        Assert.Equal(2400, CoverRecord.LongestSide);
    }
}

public class StartArgsTests {
    [Fact]
    public void A_helper_run_is_told_apart_before_anything_else() {
        var args = StartArgs.Parse(["--faces", "models", "--data", "x"]);
        Assert.Equal(ChildJob.Faces, args.Child);
        Assert.Equal(["models"], args.ChildArgs);
        Assert.Equal("x", args.DataRoot);
        var similar = StartArgs.Parse(["--similar", "a", "b", "3", "4.5", "--data", @"C:\test folder\가"]);
        Assert.Equal(ChildJob.Similar, similar.Child);
        Assert.Equal(["a", "b", "3", "4.5"], similar.ChildArgs);
        Assert.Equal(@"C:\test folder\가", similar.DataRoot);
        Assert.Empty(StartArgs.Parse(["--faces", "m", "--data"]).ChildArgs);
        Assert.Null(StartArgs.Parse(["--similar", "a", "b"]).DataRoot);
    }

    [Fact]
    public void A_path_is_kept_as_the_text_it_came_as() {
        // Whether it exists, and whether it is a file or a folder, is found out later off the screen thread.
        var args = StartArgs.Parse([@"Z:\sleeping drive\not there.mp4"]);
        Assert.Equal(@"Z:\sleeping drive\not there.mp4", args.OpenPath);
        Assert.Equal(ChildJob.None, args.Child);
    }

    [Fact]
    public void Switches_for_the_checks_are_read() {
        var args = StartArgs.Parse(["--data", @"C:\t", "--nofocus", "--check", "frame", "--out", "r.txt", "--width", "960", "--height", "672", @"C:\a.jpg", @"C:\b.jpg"]);
        Assert.Equal(@"C:\t", args.DataRoot);
        Assert.True(args.NoFocus);
        Assert.Equal("frame", args.Check);
        Assert.Equal("r.txt", args.CheckOut);
        Assert.Equal(960, args.Width);
        Assert.Equal(672, args.Height);
        Assert.Equal(@"C:\a.jpg", args.OpenPath);
    }

    [Fact]
    public void Nothing_given_means_nothing_asked() {
        var args = StartArgs.Parse([]);
        Assert.Null(args.OpenPath);
        Assert.Null(args.DataRoot);
        Assert.False(args.NoFocus);
    }
}
