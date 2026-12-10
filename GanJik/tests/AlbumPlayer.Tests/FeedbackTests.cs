using System.Net.Http;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

public class FeedbackTests {
    [Fact]
    public async Task The_form_is_told_the_words_are_UTF8_and_Korean_comes_through_whole() {
        // Nothing is sent: only what would be sent is read.
        using var body = Feedback.Body("한글이 깨지지 않아요 ✓ ok", "reply@example.com");
        Assert.Equal("application/x-www-form-urlencoded", body.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", body.Headers.ContentType.CharSet, ignoreCase: true);
        string sent = await body.ReadAsStringAsync();
        Assert.All(sent, c => Assert.True(c < 128));
        var values = sent.Split('&').Select(pair => Uri.UnescapeDataString(pair[(pair.IndexOf('=') + 1)..])).ToList();
        Assert.Equal(["한글이 깨지지 않아요 ✓ ok", "reply@example.com"], values);
    }

    [Fact]
    public async Task Without_an_email_only_the_words_are_sent() {
        using var body = Feedback.Body("의견");
        string sent = await body.ReadAsStringAsync();
        Assert.DoesNotContain("&", sent);
        Assert.Equal("의견", Uri.UnescapeDataString(sent[(sent.IndexOf('=') + 1)..]));
    }
}
