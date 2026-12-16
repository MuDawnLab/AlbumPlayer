using AlbumPlayer.App.Background;
using AlbumPlayer.Core;

namespace AlbumPlayer.UiTests;

/// <summary>Which stretch of a video's sound is heard next.</summary>
public class SubtitleNextTests {
    [Theory]
    [InlineData("안녕하세요", "ja", "ko", true)]
    [InlineData("こんにちは", "ko", "ko", false)]
    [InlineData("123", "ko", "ko", true)]
    [InlineData("Alex", "ja", "en", false)]
    [InlineData("Alex", "en", "en", true)]
    [InlineData("Ah!", "", "en", false)]
    public void Subtitle_language_uses_the_clip_when_letters_are_ambiguous(string text, string clip, string target, bool copy) =>
        Assert.Equal(copy, SubtitleMaking.InTarget(text, clip, target));

    [Fact]
    public void Adaptive_audio_preserves_a_short_opening_and_obeys_the_buffer_and_playback_speed() {
        Assert.Equal((0d, 10d), SubtitleMaking.Next([], 0, 59, 10, adaptive: true));
        Assert.Equal((26d, 36d), SubtitleMaking.Next([], 30, 59, 10, adaptive: true));
        Assert.Equal(10, SubtitleMaking.AdaptiveLength(0, 0, 1, 0, 0, 900, true, 10));
        Assert.Equal(40, SubtitleMaking.AdaptiveLength(40, 40, 1, .1, .2, 900, true, 10));
        Assert.Equal(30, SubtitleMaking.AdaptiveLength(40, 15, 1, .2, .3, 900, false, 10));
        Assert.Equal(15, SubtitleMaking.AdaptiveLength(40, 15, 2, .2, .3, 900, false, 10));
        Assert.Equal(10, SubtitleMaking.AdaptiveLength(40, 1, 1, .2, .3, 900, false, 10));
        Assert.Equal(10, SubtitleMaking.AdaptiveLength(0, 0, 1, .2, .3, 900, false, 10, behind: 1200));
        Assert.Equal(80, SubtitleMaking.AdaptiveLength(40, 0, 1, .2, .3, 900, false, 10, behind: 1130));
        Assert.Equal(29, SubtitleMaking.AdaptiveLength(40, 0, 1, .2, .3, 900, false, 10, behind: 29.5));
        Assert.Equal(10, SubtitleMaking.AdaptiveLength(40, 0, 1, .2, .3, 900, false, 10, behind: 6));
        Assert.Equal((0d, 900d), SubtitleMaking.Next([(1196, 2400)], 1200, 2400, 900, adaptive: true));
        Assert.Equal(60, SubtitleMaking.AdaptiveLength(40, 1, 1, .1, .3, 900, false, 5, pending: 20));
        Assert.Equal(80, SubtitleMaking.AdaptiveLength(40, 0, 0, .1, .3, 900, false, 5, shown: true));
        Assert.Equal(10, SubtitleMaking.AdaptiveLength(40, 0, 0, .1, .3, 900, false, 5));
        Assert.Equal(10, SubtitleMaking.AdaptiveLength(2, 0, 1, .1, .3, 900, false, 5));
        Assert.True(SettingsSnapshot.Empty.AdaptiveSubtitles);
        var automatic = SettingsSnapshot.Empty.With(AppSettings.SttFirstPieceMinutes, 17).With(AppSettings.SttPieceMinutes, 20);
        Assert.True(automatic.AdaptiveSubtitles);
        Assert.True(automatic.With(AppSettings.SubPieceMode, AppSettings.SubSizeAuto).AdaptiveSubtitles);
        var manual = automatic.With(AppSettings.SubPieceMode, AppSettings.SubSizeFixed);
        Assert.False(manual.AdaptiveSubtitles);
        Assert.True(manual.With(AppSettings.SubPieceMode, AppSettings.SubSizeAdaptive).AdaptiveSubtitles);
    }

    [Fact]
    public void Duplicate_phrases_at_the_cut_are_joined_without_removing_replies_or_separated_repetitions() {
        var options = new SttSplitOptions();
        Assert.Equal(new SrtEntry(9000, 11000, "안녕하세요."),
            SubtitleMaking.JoinAtCut(new(9000, 10000, "안녕하세요."), new(10000, 11000, "안녕하세요."), 10, options));
        Assert.Null(SubtitleMaking.JoinAtCut(new(9000, 10000, "네."), new(10000, 11000, "네."), 10, options));
        Assert.Null(SubtitleMaking.JoinAtCut(new(9000, 10000, "조심해."), new(10200, 11000, "조심해."), 10, options));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(604)]
    public void The_ending_belongs_to_the_word_even_if_the_next_piece_was_heard_first(double at) {
        var spans = new List<(double From, double To)>();
        var lines = new List<SrtEntry>();
        var options = new SttSplitOptions();
        while (SubtitleMaking.Next(spans, at, 1200, 600) is { } span) {
            spans.Add(span);
            SttChunkResult heard = span.From == 0
                ? new([], [new("늦었거", 598.7, 600.12, 0), new("든.", 600, 600.3, 0)], "")
                : new([], [new("든.", 0, .2, 0), new("네.", .25, .55, 0)], "");
            lines.AddRange(SubtitleMaking.HeardIn(heard, span.From, span.To, options));
        }
        Assert.Equal(3, lines.Count);
        Assert.Equal(600000, lines.Single(l => l.Text == "늦었거").EndMs);
        var joined = SubtitleSplitter.JoinEndings(lines.OrderBy(l => l.StartMs).ToList(), options);
        Assert.Equal([new SrtEntry(598700, 600200, "늦었거든."), new(600250, 600550, "네.")], joined);
    }
    [Theory]
    [InlineData(0, 7200)]
    [InlineData(1800, 7200)]
    [InlineData(7100, 7200)]
    [InlineData(12, 30)]
    [InlineData(5000, 4000)]
    public void Every_second_is_heard_once_wherever_it_begins(double at, double duration) {
        var covered = new List<(double From, double To)>();
        double length = 600;
        while (SubtitleMaking.Next(covered, at, duration, length) is { } span) {
            Assert.True(span.To > span.From && span.From >= 0 && span.To <= duration + 0.01);
            Assert.DoesNotContain(covered, c => span.From < c.To - 0.01 && span.To > c.From + 0.01);
            covered.Add(span);
            Assert.True(covered.Count < 60);
            length = 900;
        }
        Assert.Equal(duration, covered.Sum(c => c.To - c.From), 0);
        if (at > 600 && at < duration) Assert.InRange(covered[0].From, at - 60, at);
    }

    [Fact]
    public void Going_elsewhere_moves_what_is_heard_next() {
        var covered = new List<(double From, double To)> { (1795, 2395) };
        Assert.Equal(2395, SubtitleMaking.Next(covered, 2000, 7200, 900)!.Value.From, 0);
        Assert.InRange(SubtitleMaking.Next(covered, 5000, 7200, 900)!.Value.From, 4940, 5000);
    }
}
