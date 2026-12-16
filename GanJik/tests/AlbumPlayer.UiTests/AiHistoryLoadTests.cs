using System.IO;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;

namespace AlbumPlayer.UiTests;

/// <summary>A job history written by an older version, with jobs of retired kinds, still loads.</summary>
public class AiHistoryLoadTests {
    [Fact]
    public async Task Retired_job_kinds_are_skipped_and_the_rest_load() {
        var root = Directory.CreateTempSubdirectory("album-aihistory-").FullName;
        try {
            // Operation 18 was a retired remote job, 2 is subtitle translation. Fields the current record no longer has
            // (Usage, Stage, Area, ClearedAllowance) must be ignored.
            File.WriteAllText(Path.Combine(root, "ai-history.json"), """
                [
                  {"Id":"11111111-1111-1111-1111-111111111111","Source":"C:\\a\\old.mp4","Operation":18,"Title":"old",
                   "Started":"2026-12-01T00:00:00+09:00","Phase":3,"Progress":1,"Seconds":5,"Usage":{"Requested":true},"Stage":13,
                   "Area":{"Width":1}},
                  {"Id":"22222222-2222-2222-2222-222222222222","Source":"C:\\a\\keep.mp4","Operation":2,"Title":"keep",
                   "Started":"2026-12-02T00:00:00+09:00","Phase":3,"Progress":1,"Seconds":5},
                  {"Id":"00000000-0000-0000-0000-000000000000","Source":"","Operation":9,"Title":"",
                   "Started":"2026-12-02T00:00:00+09:00","Phase":3,"Progress":0,"Seconds":0,"ClearedAllowance":1.5}
                ]
                """);
            var history = new AiHistory(root, new JobRegistry());
            await history.Saved;
            Assert.False(history.StorageError);
            var rows = history.Snapshot();
            var row = Assert.Single(rows);
            Assert.Equal(AiOperation.Translate, row.Operation);
            Assert.Equal("keep", row.Title);
        } finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Stored_numbers_of_kept_kinds_do_not_move() {
        Assert.Equal(2, (int)AiOperation.Translate);
        Assert.Equal(11, (int)AiOperation.Restore);
        Assert.Equal(15, (int)AiOperation.Summary);
        Assert.Equal(20, (int)AiOperation.VideoErase);
        Assert.Equal(21, (int)AiOperation.VideoScale);
        Assert.Equal(6, (int)BatchTask.Restore);
        Assert.Equal(10, (int)BatchTask.Summary);
        Assert.Equal(11, (int)BatchTask.VideoScale);
    }
}
