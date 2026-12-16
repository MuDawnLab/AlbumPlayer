using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>Sends what the person wrote (and an optional reply email) to the maker's form, only when [보내기] is pressed.</summary>
public static class Feedback {
    const string Form = "https://docs.google.com/forms/d/e/1FAIpQLSeY6befYqIbzX7e7YNiHT8l1o4ur2-zgGq_VW801E_2-ON0Hg",
        Field = "entry.1070473345", EmailField = "entry.1520953913";

    /// <summary>The checks put a stand-in here, so nothing reaches the real form.</summary>
    public static Func<string, Task<bool>>? Sender { get; set; }
    public static Func<string, string?, Task<bool>>? SenderWithReply { get; set; }

    public static async Task<bool> Send(string text, string? email = null) {
        if (SenderWithReply != null) return await SenderWithReply(text, email).ConfigureAwait(false);
        if (Sender != null) return await Sender(text).ConfigureAwait(false);
        try {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            using var body = Body(text, email);
            using var answer = await client.PostAsync(Form + "/formResponse", body).ConfigureAwait(false);
            return (int)answer.StatusCode == 200 && Taken(await answer.Content.ReadAsStringAsync().ConfigureAwait(false));
        } catch (Exception problem) when (problem is HttpRequestException or TaskCanceledException or InvalidOperationException) { ErrorLog.Quiet(problem); return false; }
    }

    /// <summary>What [보내기] sends: the words as escaped UTF-8 bytes, with a header that says they are UTF-8. A body said
    /// to be us-ascii had the form read each byte of a Korean letter on its own, so every letter came in as three U+FFFD.</summary>
    public static HttpContent Body(string text, string? email = null) {
        string reply = Whole((email ?? "").Trim());
        string payload = Field + "=" + Uri.EscapeDataString(Whole(text))
            + (reply.Length > 0 ? "&" + EmailField + "=" + Uri.EscapeDataString(reply) : "");
        return new StringContent(payload, Encoding.UTF8, "application/x-www-form-urlencoded");
    }

    /// <summary>Opens an address in the browser, or a folder in File Explorer, on a worker.</summary>
    public static Task Open(string what, bool folder = false) => Task.Run(() => {
        try { System.Diagnostics.Process.Start(folder ? new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + what + "\"") { UseShellExecute = true } : new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); }
        catch (Exception problem) when (problem is System.ComponentModel.Win32Exception or InvalidOperationException) { ErrorLog.Quiet(problem); }
    });

    /// <summary>Opens File Explorer on the folder of a file, with the file chosen, on a worker.</summary>
    public static Task ShowFile(string path) => Task.Run(() => {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true })?.Dispose(); }
        catch (Exception problem) when (problem is System.ComponentModel.Win32Exception or InvalidOperationException) { ErrorLog.Quiet(problem); }
    });

    /// <summary>The same form in the browser with the text (and optional reply email) filled in.</summary>
    public static string Address(string text, string? email = null) {
        string whole = Whole(text), reply = Whole((email ?? "").Trim());
        string prefix = Form + "/viewform?usp=pp_url&" + Field + "=";
        string suffix = reply.Length > 0 ? "&" + EmailField + "=" + Uri.EscapeDataString(reply) : "";
        while (whole.Length > 0 && prefix.Length + Uri.EscapeDataString(whole).Length + suffix.Length > 7000) whole = Whole(whole[..(whole.Length * 9 / 10)]);
        return prefix + Uri.EscapeDataString(whole) + suffix;
    }

    // Half a character (a lone half of an emoji) can't be sent.
    static string Whole(string text) => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text)).Replace("\uFFFD", "");

    // A refused answer is 400; the thank-you page does not show the form again.
    static bool Taken(string html) {
        html = Regex.Replace(html, @"<!--.*?-->|<script\b[^>]*>.*?</script\s*>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return html.Trim().Length > 0 && html.Contains("/forms/", StringComparison.Ordinal) && !html.Contains("closedform", StringComparison.OrdinalIgnoreCase)
            && !Regex.IsMatch(html, @"<form\b[^>]*\saction\s*=\s*[""'][^""']*/formResponse", RegexOptions.IgnoreCase);
    }
}
