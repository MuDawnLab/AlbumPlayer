using AlbumPlayer.Media;

namespace AlbumPlayer.Tests;

public class SpeechEdgeTests {
    static double? Cut(SpeechEdge edge, params (int Frames, double Level)[] parts) {
        foreach (var (frames, level) in parts)
            for (int i = 0; i < frames; i++)
                // Speech is never quite level.
                if (edge.Push(level * (i % 4 == 3 ? .6 : 1)) is { } cut) return cut;
        return null;
    }

    [Theory]
    // A phrase at once, followed by a pause.
    [InlineData(0, 0, 2000, 75, 1.66)]
    // One word with nothing after it.
    [InlineData(0, 0, 2000, 20, 1)]
    // A long silence before the phrase is kept.
    [InlineData(1600, 0, 2000, 75, 33.66)]
    // Room noise and steady sound do not count as speech.
    [InlineData(400, 60, 2000, 75, 9.66)]
    [InlineData(400, 600, 4000, 75, 9.66)]
    // A quiet voice.
    [InlineData(400, 3, 60, 75, 9.66)]
    public void Cuts_in_the_first_pause(int before, double noise, double speech, int frames, double expected) =>
        Assert.Equal(expected, Cut(new SpeechEdge(10), (before, noise), (frames, speech), (100, noise))!.Value, 2);

    [Fact]
    public void Speech_without_a_pause_is_cut_at_its_quietest_moment_before_the_limit() {
        double cut = Cut(new SpeechEdge(10), (20, 0), (420, 2000), (6, 300), (200, 2000))!.Value;
        Assert.InRange(cut, 8.8, 8.92);
    }

    [Fact]
    public void Steady_sound_without_speech_ends_after_twice_the_opening() =>
        Assert.InRange(Cut(new SpeechEdge(10), (3000, 900))!.Value, 17, 20);

    [Fact]
    public void A_click_is_not_the_first_phrase() =>
        Assert.Equal(7.66, Cut(new SpeechEdge(10), (50, 0), (3, 3000), (247, 0), (75, 2000), (100, 0))!.Value, 2);

    [Fact]
    public void A_pause_before_the_playback_position_does_not_end_the_clip() {
        double cut = Cut(new SpeechEdge(10, 4), (75, 2000), (100, 0), (75, 2000), (100, 0))!.Value;
        Assert.Equal(5.16, cut, 2);
    }

    [Fact]
    public void Silence_is_never_cut() => Assert.Null(Cut(new SpeechEdge(10), (5000, 0)));
}
