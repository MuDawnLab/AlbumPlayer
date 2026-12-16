using System.Net;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

/// <summary>What making subtitles rests on: waits, languages and their names, which file goes with a video, and model names that were taken away.</summary>
public class SubtitleMakingTests {
    [Theory]
    [InlineData(960)]
    [InlineData(1138)]
    [InlineData(1280)]
    public void Subtitle_progress_shares_the_bar_without_moving_controls(int width) {
        var renderer = new OsdRenderer();
        var state = new OsdState { Size = new(width, 660), Motion = true, BarVisible = true };
        var before = renderer.Layout(state);
        var active = state with { SubtitleWork = "현재 장면 번역 중 · 00:00:01", SubtitleShort = "번역 중" };
        var after = renderer.Layout(active);
        Assert.Equal(before.Bar, after.Bar);
        Assert.Equal(before.Track, after.Track);
        Assert.Equal(before.Of(OsdHit.Controls), after.Of(OsdHit.Controls));
        Assert.Equal(OsdHit.SubtitleWork, after.HitAt(after.Of(OsdHit.SubtitleWork).Middle));
        Assert.True(renderer.Layout(active with { Work = "Saving" }).Of(OsdHit.SubtitleWork).IsEmpty);
        Assert.True(renderer.Layout(active with { BarVisible = false }).Of(OsdHit.SubtitleWork).IsEmpty);
    }

    [Fact]
    public void Syllable_and_word_timestamps_agree_at_the_character_limit() {
        var options = SttSplitOptions.From(SettingsSnapshot.Empty);
        Assert.Equal(new SttSplitOptions(), options);
        string before = new string('가', 28) + " 조금 늦었거";
        Assert.Equal(35, before.Length);
        before = before[1..];
        var text = before + "든";
        var syllables = new SttChunkResult([new(before, 0, 1.4), new("든", 1.4, 1.6)], [], text);
        var word = new SttChunkResult([new(text, 0, 1.6)], [], text);
        var result = SubtitleSplitter.SplitChunk(syllables, 10, options);
        Assert.Equal(new SrtEntry(10000, 11600, text), Assert.Single(result));
        Assert.Equal(SubtitleSplitter.SplitChunk(word, 10, options), result);
    }

    [Fact]
    public void Transcript_spacing_rejoins_syllables_but_does_not_remove_word_spaces() {
        var words = new SttChunkResult([new("이", 0, .2), new("제", .2, .4), new("출", .4, .6),
            new("발", .6, .8), new("해", .8, 1), new("요", 1, 1.2), new("!", 1.2, 1.3)], [], "이제 출발해요!");
        var result = SubtitleSplitter.SplitChunk(words, 0, new(MaxChars: 5));
        Assert.Equal([new SrtEntry(0, 400, "이제"), new(400, 1300, "출발해요!")], result);
        Assert.Equal("이제 출발해요!", Assert.Single(SubtitleSplitter.SplitChunk(words, 0, new())).Text);
    }

    [Theory]
    [InlineData("조금 늦었거", "든.", 0, 1)]
    [InlineData("모르겠거", " 든요!", .449, 1)]
    [InlineData("알겠습", "니다.", 0, 1)]
    [InlineData("고맙습니", "다.", 0, 1)]
    [InlineData("어디입니", "까?", 0, 1)]
    [InlineData("시작했어", "요.", 0, 1)]
    [InlineData("보겠습니", "다.", 1, 2)]
    [InlineData("산책할까?", "네", 0, 2)]
    [InlineData("그거", "네", 0, 2)]
    [InlineData("말했거.", "든", 0, 2)]
    [InlineData("그거", "든든해", 0, 2)]
    [InlineData("몰랐거", "든", .45, 2)]
    [InlineData("몰랐거", "든", 1.9, 2)]
    public void Segment_and_word_boundaries_respect_silence_and_replies(string left, string right, double gap, int count) {
        SttChunkResult[] sources = [
            new([new(left, 0, 4.5), new(right, 4.5 + gap, 4.9 + gap)], [], ""),
            new([], [new(left, 0, 4.5, 0), new(right, 4.5 + gap, 4.9 + gap, 0)], "")
        ];
        foreach (var source in sources) {
            var rows = SubtitleSplitter.SplitChunk(source, 0, new());
            Assert.Equal(count, rows.Count);
            Assert.Equal(left + right.Trim(), string.Concat(rows.Select(r => r.Text)));
            Assert.Equal(0, rows[0].StartMs);
            Assert.Equal(4900 + (int)Math.Round(gap * 1000), rows[^1].EndMs);
            if (count == 2) Assert.Equal(4500 + (int)Math.Round(gap * 1000), rows[1].StartMs);
        }
    }

    [Fact]
    public void Word_time_and_space_limits_apply_before_a_whole_word_and_keep_the_persons_settings() {
        var stored = SettingsSnapshot.From(new Dictionary<string, string> {
            ["sttMaxChars"] = "4", ["sttMaxSeconds"] = "1.5", ["sttPauseSeconds"] = "0.2" });
        var options = SttSplitOptions.From(stored);
        Assert.Equal(new SttSplitOptions(4, 1.5, .2), options);
        var message = new SttChunkResult([new("또", 0, .4), new("늦었거", .4, 1.5), new("든", 1.5, 1.6),
            new("네", 1.8, 2)], [], "또 늦었거든 네");
        var expected = new SrtEntry[] { new(0, 400, "또"), new(400, 1600, "늦었거든"), new(1800, 2000, "네") };
        Assert.Equal(expected, SubtitleSplitter.SplitChunk(message, 0, options));
        Assert.Equal(expected, SubtitleSplitter.SplitChunk(message, 0, options with { MaxChars = 35 }));
        var noPause = new SttChunkResult([new("빨리", 0, .4), new("가", 1, 1.2)], [], "빨리 가");
        Assert.Equal("빨리 가", Assert.Single(SubtitleSplitter.SplitChunk(noPause, 0, new(PauseSeconds: 0))).Text);
    }

    [Fact]
    public void An_independent_reply_is_kept_even_when_the_words_are_close() {
        var message = new SttChunkResult([new("됐어요", 0, .7), new("네", .71, .88), new("다음", .89, 1.5)],
            [new("됐어요", 0, .7, 0), new("네", .71, .88, 0), new("다음", .89, 1.5, 0)], "됐어요 네 다음");
        Assert.Equal(new SrtEntry(710, 880, "네"), SubtitleSplitter.SplitChunk(message, 0, new())[1]);
    }

    [Fact]
    public void Without_word_times_long_segments_split_at_spaces_and_retain_their_time_span() {
        var message = new SttChunkResult([], [new("또 늦었거든.", 1, 9, 0)], "");
        var rows = SubtitleSplitter.SplitChunk(message, 0, new());
        Assert.Equal(["또", "늦었거든."], rows.Select(r => r.Text));
        Assert.Equal(1000, rows[0].StartMs);
        Assert.Equal(rows[0].EndMs, rows[1].StartMs);
        Assert.Equal(9000, rows[1].EndMs);
        var plain = new SttChunkResult([], [], "늦었거든.");
        Assert.Equal("늦었거든.", Assert.Single(SubtitleSplitter.SplitChunk(plain, 0, new(MaxChars: 3))).Text);
    }

    [Fact]
    public void A_short_utterance_does_not_overlap_its_neighbor_and_explicit_times_can_be_kept() {
        SrtEntry[] rows = [new(500, 650, "네."), new(560, 640, "아.")];
        List<SubtitleCue> Reopen(bool preserve) => SubtitleFile.Parse("test.srt",
            Encoding.UTF8.GetBytes(SubtitleSplitter.BuildSrt(rows, preserve)))!.Cues;
        Assert.Equal([560, 640], Reopen(false).Select(c => c.EndMs));
        Assert.Equal([650, 640], Reopen(true).Select(c => c.EndMs));
        var tied = SubtitleSplitter.SplitChunk(new([], [new("갈까?", .5, .9, 0), new("네.", .5, 1, 0)], ""), 0, new());
        Assert.Equal(["갈까?", "네."], tied.Select(c => c.Text));
        Assert.Equal(tied[0].EndMs, tied[1].StartMs);
        Assert.Equal(1000, tied[1].EndMs);
    }

    [Theory]
    [InlineData("""{"error":{"message":"Rate limit reached … Please try again in 7m12.5s."}}""", 432.5)]
    [InlineData("""{"error":{"message":"Please try again in 800ms"}}""", 0.8)]
    [InlineData("""{"error":{"details":[{"retryDelay": "23s"}]}}""", 23.0)]
    [InlineData("Please try again in 1h2m3s", 3723.0)]
    [InlineData("too many requests", null)]
    public void The_wait_is_read_from_the_answer(string body, double? seconds) => Assert.Equal(seconds, RateLimits.RetryAfterInBody(body));

    [Fact]
    public void A_wait_is_kept_to_up_to_an_hour_and_a_bit() {
        Assert.Equal(24, RateLimits.WaitBefore(23, 1)!.Value.TotalSeconds, 3);
        Assert.Equal(5, RateLimits.WaitBefore(null, 1)!.Value.TotalSeconds, 3);
        Assert.Equal(60, RateLimits.WaitBefore(null, 9)!.Value.TotalSeconds, 3);
        Assert.NotNull(RateLimits.WaitBefore(3600, 1));
        Assert.Null(RateLimits.WaitBefore(86400, 1));
        Assert.Null(RateLimits.WaitBefore(null, RateLimits.MostTries + 1));
    }

    [Theory]
    [InlineData("japanese", "ja", "jap")]
    [InlineData("ja-JP", "ja", "jap")]
    [InlineData("KO", "ko", "kor")]
    [InlineData("chinese", "zh", "chi")]
    [InlineData("klingon", "", "orig")]
    public void A_language_and_its_word_in_a_name(string said, string code, string tag) {
        Assert.Equal(code, SpokenLanguage.Code(said));
        Assert.Equal(tag, SpokenLanguage.Tag(code));
    }

    [Fact]
    public void Letters_tell_the_language() {
        Assert.Equal("ko", SpokenLanguage.ByLetters(["안녕하세요", "OK"]));
        Assert.Equal("ja", SpokenLanguage.ByLetters(["日本語の台詞です"]));
        Assert.Equal("zh", SpokenLanguage.ByLetters(["你好，世界"]));
        Assert.Equal("", SpokenLanguage.ByLetters(["hello"]));
    }

    [Theory]
    [InlineData("clip (jap).srt|clip.srt", "clip.srt")]
    [InlineData("clip (jap).srt|clip (kor).srt", "clip (kor).srt")]
    [InlineData("clip (kor).srt|clip.en.srt", "clip.en.srt")]
    [InlineData("clip (jap).srt", "clip (jap).srt")]
    [InlineData("clip (2023).srt|clip (kor) old.srt", null)]
    public void The_file_that_goes_with_a_video(string names, string? picked) =>
        Assert.Equal(picked, FolderListing.PickSubtitle("clip.mp4", names.Split('|'), StringComparison.OrdinalIgnoreCase));

    [Theory]
    [InlineData("deepseek-v4-flash", "deepseek-flash")]
    [InlineData("deepseek-chat", "deepseek-flash")]
    [InlineData("deepseek-reasoner", "deepseek-flash")]
    [InlineData("deepseek-v4-pro", "deepseek-v4-pro")]
    public void Old_DeepSeek_names_are_read_as_the_new_ones(string saved, string now) {
        Assert.Equal(now, AppSettings.CurrentAiModelName(AppSettings.AiDeepSeek, saved));
        Assert.Equal(saved, AppSettings.CurrentAiModelName(AppSettings.AiOpenRouter, saved));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AiClient_stops_when_the_selected_model_is_missing(bool stream) {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var asked = new List<string>();
        _ = Task.Run(async () => {
            while (true) {
                System.Net.Sockets.TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(); } catch { return; }
                using var connection = client;
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.Latin1);
                string path = (await reader.ReadLineAsync())!.Split(' ')[1];
                int length = 0;
                while (await reader.ReadLineAsync() is { Length: > 0 } header)
                    if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        length = int.Parse(header[15..], System.Globalization.CultureInfo.InvariantCulture);
                char[] data = new char[length];
                if (length > 0) await reader.ReadBlockAsync(data);
                string body = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(data));
                var (status, json) = path.EndsWith("/models", StringComparison.Ordinal) ? (200, """{"data":[{"id":"deepseek-next-pro"},{"id":"deepseek-next-flash"}]}""")
                    : body.Contains("test-error", StringComparison.Ordinal) ? (503, """{"error":{"message":"service paused made-up"}}""")
                    : body.Contains("deepseek-next", StringComparison.Ordinal) ? (200, """{"choices":[{"message":{"role":"assistant","content":"done"}}]}""")
                    : (400, """{"error":{"message":"Model Not Exist"}}""");
                lock (asked) asked.Add(body);
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Response\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                stream.Write(bytes);
            }
        });
        string real = AiClient.DeepSeekBase;
        AiClient.DeepSeekBase = $"http://{listener.LocalEndpoint}";
        try {
            var config = new AiConfig(AppSettings.AiDeepSeek, "made-up", "deepseek-flash", "", AppSettings.EffortHigh) { ForSubtitles = stream };
            var answer = stream ? await AiClient.SendStreamingAsync(config, "s", "u") : await AiClient.SendAsync(config, "s", "u");
            Assert.False(answer.Ok);
            Assert.True(answer.Fatal);
            Assert.Equal(AiServiceIssue.Model, answer.Issue);
            Assert.Contains("deepseek-flash", answer.Error);
            Assert.Contains(stream ? L.P("자막 만들기·번역", "Make & translate subtitles") : L.P("AI 연결", "AI connection"), answer.Error);
            Assert.Contains("deepseek-flash", Assert.Single(asked));
            var unknown = await AiClient.SendAsync(config with { Model = "test-error" }, "s", "u");
            Assert.Contains("service paused", unknown.Error);
            Assert.DoesNotContain(config.ApiKey, unknown.Error);
            foreach (string model in new[] { "deepseek-flash", "deepseek-v4-pro" }) {
                foreach (string effort in new[] { AppSettings.SubAiEffort.Default, "off", "low", "medium", "high", "max" }) {
                    var request = config with { Model = model, Effort = effort, ForSubtitles = true };
                    if (stream) await AiClient.SendStreamingAsync(request, "s", "u");
                    else await AiClient.SendAsync(request, "s", "u");
                    using var sent = System.Text.Json.JsonDocument.Parse(asked[^1]);
                    bool off = effort is "auto" or "off";
                    Assert.Equal(off ? "disabled" : "enabled", sent.RootElement.GetProperty("thinking").GetProperty("type").GetString());
                    Assert.Equal(!off, sent.RootElement.TryGetProperty("reasoning_effort", out var value));
                    if (!off) Assert.Equal(effort == "medium" ? "high" : effort, value.GetString());
                }
            }
        } finally {
            AiClient.DeepSeekBase = real;
            listener.Stop();
        }
    }
}
