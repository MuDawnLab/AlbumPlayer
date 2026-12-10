using AlbumPlayer.Data;
namespace AlbumPlayer.Tests;

public class OldRecordsTests {
    [Fact]
    public async Task The_old_records_are_copied_once_and_the_old_folder_stays_as_it_was() {
        string top = Path.Combine(Path.GetTempPath(), "ganjik-old-" + Guid.NewGuid().ToString("N"));
        string old = Path.Combine(top, "a"), mine = Path.Combine(top, "b");
        try {
            var store = new LibraryStore(Path.Combine(old, "library.sqlite"));
            await store.Opened;
            await store.SaveSetting("theme", "light");
            Directory.CreateDirectory(Path.Combine(old, "covers", "01"));
            File.WriteAllText(Path.Combine(old, "covers", "01", "x.jpg"), "x");
            // (The old program is still open while it is copied.)
            await Task.Run(() => OldRecords.CopyOnce(mine, old));
            Assert.True(File.Exists(Path.Combine(mine, "covers", "01", "x.jpg")));
            var copy = new LibraryStore(Path.Combine(mine, "library.sqlite"));
            Assert.Equal(DbOpenState.Ready, await copy.Opened);
            Assert.Equal("light", (await copy.LoadSettings()).Stored("theme"));
            await copy.SaveSetting("theme", "dark");
            await Task.Run(() => OldRecords.CopyOnce(mine, old));
            Assert.Equal("dark", (await copy.LoadSettings()).Stored("theme"));
            Assert.Equal("light", (await store.LoadSettings()).Stored("theme"));
            copy.Close(); store.Close();
            await Task.WhenAll(copy.Closed, store.Closed);
        } finally { try { Directory.Delete(top, true); } catch (IOException) { } }
    }
}
