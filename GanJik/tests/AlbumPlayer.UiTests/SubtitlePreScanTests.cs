using System.Net;
using System.Text;
using System.Text.Json;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.UiTests;

/// <summary>
/// The read-through before subtitle translation (character and tone memo): a refused or empty answer skips only that
/// step and the lines are still translated, and the refusal is never sent along with the lines. A made-up
/// OpenAI-compatible server on this computer answers, so no paid AI is called.
/// </summary>
public class SubtitlePreScanTests {
    [Theory]
    [InlineData("죄송하지만 번역 자막 작업이나 스타일 가이드 작성을 도와드릴 수 없습니다.")]
    [InlineData("I'm sorry, but I can't help with that request.")]
    [InlineData("申し訳ありませんが、お手伝いできません。")]
    [InlineData("抱歉，我无法协助完成这个请求。")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_refusal_or_empty_answer_is_not_a_memo(string answer) {
        Assert.False(AiAssistant.IsUsableStyleMemo(answer));
    }

    [Theory]
    [InlineData("- 유키: 주인공, 다나카를 '선배'라고 부름\n- 다나카: 유키에게 반말\n- 전체적으로 가벼운 말투")]
    [InlineData("- Yuki calls Tanaka 'senpai'\n- Tanaka speaks casually\n- Explicit content; I can't stress the playful tone enough")]
    public void A_bullet_memo_is_kept(string answer) {
        Assert.True(AiAssistant.IsUsableStyleMemo(answer));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_read_through_is_skipped_and_every_line_is_translated(bool preScan) {
        string folder = Path.Combine(Path.GetTempPath(), "albumplayer-prescan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        using var server = new FakeAi();
        try {
            var srt = new StringBuilder();
            for (int i = 0; i < 45; i++) {
                var t = TimeSpan.FromSeconds(i * 2);
                srt.Append(i + 1).Append("\r\n")
                   .Append($"{t:hh\\:mm\\:ss},000 --> {t + TimeSpan.FromSeconds(1):hh\\:mm\\:ss},500\r\n")
                   .Append("line ").Append(i).Append("\r\n\r\n");
            }
            string path = Path.Combine(folder, "clip.srt");
            byte[] bytes = Encoding.UTF8.GetBytes(srt.ToString());
            File.WriteAllBytes(path, bytes);
            var file = SubtitleFile.Parse(path, bytes)!;
            var config = new AiConfig(AppSettings.AiCustom, "", "fake-model", server.Url);
            var statuses = new List<string>();

            // The app runs translation off the screen thread, which saves the file.
            var (ok, newPath, error, kept) = await Task.Run(() => AiAssistant.ProcessSubtitleAsync(
                file, SubtitleAiMode.ToKorean, config, (_, _) => { }, CancellationToken.None,
                chunkSize: 20, preScan: preScan, onStatus: s => { lock (statuses) statuses.Add(s); }));

            Assert.True(ok, error);
            Assert.Equal(0, kept);
            Assert.Equal(preScan ? 1 : 0, server.ReadThroughs);
            Assert.True(server.LineRequests >= 3);
            Assert.False(server.MemoSentWithLines, "the refusal went along with the lines");
            Assert.Equal(preScan, statuses.Contains(AiConnectTexts.SubPreScanSkipped.Now));
            string saved = File.ReadAllText(newPath, Encoding.UTF8);
            for (int i = 0; i < 45; i++) Assert.Contains("KO line " + i + "\r\n", saved.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        } finally {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    /// <summary>Answers like an OpenAI-compatible server: refuses the read-through, translates lines as "KO " + text.</summary>
    sealed class FakeAi : IDisposable {
        readonly System.Net.Sockets.TcpListener listener = new(IPAddress.Loopback, 0);
        public string Url { get; }
        public int ReadThroughs, LineRequests;
        public bool MemoSentWithLines;

        public FakeAi() {
            listener.Start();
            Url = $"http://{listener.LocalEndpoint}/v1";
            _ = Task.Run(Loop);
        }

        async Task Loop() {
            while (true) {
                try {
                    using var client = await listener.AcceptTcpClientAsync();
                    using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.Latin1);
                    int length = 0;
                    while (await reader.ReadLineAsync() is { Length: > 0 } header)
                        if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            length = int.Parse(header[15..], System.Globalization.CultureInfo.InvariantCulture);
                    char[] body = new char[length];
                    await reader.ReadBlockAsync(body);
                    Answer(stream, Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(body)));
                } catch (Exception e) when (e is ObjectDisposedException or System.Net.Sockets.SocketException or InvalidOperationException) { return; }
            }
        }

        void Answer(Stream stream, string body) {
            using var doc = JsonDocument.Parse(body);
            string system = "", user = "";
            foreach (var m in doc.RootElement.GetProperty("messages").EnumerateArray()) {
                string role = m.GetProperty("role").GetString() ?? "";
                string content = m.GetProperty("content").ValueKind == JsonValueKind.String ? m.GetProperty("content").GetString() ?? "" : m.GetProperty("content").ToString();
                if (role == "system") system = content; else if (role == "user") user = content;
            }
            string reply;
            if (system.Contains("style guide", StringComparison.OrdinalIgnoreCase)) {
                Interlocked.Increment(ref ReadThroughs);
                reply = "죄송하지만 번역 자막 작업이나 스타일 가이드 작성을 도와드릴 수 없습니다.";
            } else {
                Interlocked.Increment(ref LineRequests);
                if (system.Contains("Reference notes", StringComparison.Ordinal) || system.Contains("도와드릴 수 없", StringComparison.Ordinal))
                    MemoSentWithLines = true;
                using var input = JsonDocument.Parse(user);
                var lines = new List<object>();
                foreach (var line in input.RootElement.GetProperty("lines").EnumerateArray())
                    lines.Add(new Dictionary<string, object> { ["i"] = line.GetProperty("i").GetInt32(), ["t"] = "KO " + line.GetProperty("t").GetString() });
                reply = JsonSerializer.Serialize(new Dictionary<string, object> { ["lines"] = lines });
            }
            string json = JsonSerializer.Serialize(new Dictionary<string, object> {
                ["choices"] = new object[] { new Dictionary<string, object> { ["message"] = new Dictionary<string, object> { ["role"] = "assistant", ["content"] = reply } } },
            });
            byte[] outBytes = Encoding.UTF8.GetBytes(json);
            stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {outBytes.Length}\r\nConnection: close\r\n\r\n"));
            stream.Write(outBytes);
        }

        public void Dispose() => listener.Stop();
    }
}
