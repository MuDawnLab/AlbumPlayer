namespace AlbumPlayer.Tests;

public class AiGuideTests {
    [Theory]
    [InlineData(true, "원본 없이 움직이는 것만 보내려면", "[움직이는 썸네일]")]
    [InlineData(true, "실패한 번역만 다시 하려면", "[다시 시작…]")]
    [InlineData(true, "닫아도 계속되는 일은", "자동으로 재실행되지 않습니다")]
    [InlineData(true, "이름을 바꾼 뒤 다시 정렬하려면", "[다시 정렬]")]
    [InlineData(false, "Send only the moving thumbnail without the original", "[Moving thumbnail]")]
    [InlineData(false, "Retry only failed subtitle translations", "[Restart…]")]
    [InlineData(false, "What keeps running after I close the window?", "after the last window closes")]
    [InlineData(false, "Sort again after renaming", "[Sort again]")]
    public void Questions_include_the_relevant_steps(bool korean, string question, string expected) {
        var guide = AiGuideAsk.For(korean, SettingsSnapshot.Empty, question);
        Assert.Contains(expected, guide.Tasks);
        Assert.DoesNotContain("say the program does not have it", guide.Fixed);
        Assert.DoesNotContain("없다’고 말해", guide.Fixed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Changed_keys_and_numbers_are_shown_without_paths_or_connections(bool korean) {
        var settings = SettingsSnapshot.Empty
            .WithViewerKeys(KeyMap.Defaults.With(Commands.Play, new KeyChord(KeyCode.P, KeyMods.None)))
            .With(AppSettings.SttFirstPieceMinutes, 17)
            .With(AppSettings.AiEndpoint, "https://example.invalid/not-for-export")
            .With(AppSettings.SubAiModel, "not-for-export-model")
            .With(AppSettings.ImgEditEraseModel, "not-for-export-eraser")
            .With(AppSettings.GiveWayPrograms, "not-for-export.exe")
            .With(AppSettings.NewFilesFolder, @"C:\not-for-export\folder")
            .With(AppSettings.AiProvider, AppSettings.AiCustom)
            .WithStored("aiDraft", "not-for-export-draft");
        var standard = AiGuide.Write(korean, null);
        Assert.Equal(standard, AiGuide.Write(korean, null));
        string mine = AiGuide.Write(korean, new(settings, "test-version"));
        string changes = mine.Split("test-version").Last();
        Assert.Contains("17", changes);
        Assert.Contains("`P`", changes);
        Assert.DoesNotContain("not-for-export", mine);
        Assert.DoesNotContain(korean ? AppSettings.AiProvider.Title.Ko : AppSettings.AiProvider.Title.En, changes);
        Assert.DoesNotContain(korean ? "[썸네일 복사]" : "[Copy thumbnail]", standard);
        Assert.Contains(korean ? "[AI 대기열]" : "[AI queue]", standard);
        Assert.Contains(korean ? "[다시 정렬]" : "[Sort again]", standard);
        Assert.Contains(korean ? "37개 카드" : "37 cards", standard);
        Assert.DoesNotContain("test-version", standard);
    }
}
