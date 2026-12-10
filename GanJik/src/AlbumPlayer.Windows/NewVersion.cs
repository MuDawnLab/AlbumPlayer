using System.Net.Http;
using System.Text.RegularExpressions;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// The copy from GitHub asks, once at a start, whether a newer version is out (the old app's
/// AppInfo.NewerVersionAsync, Updates.cs 55-70). One plain request to GitHub's page about the latest release, with
/// nothing in it but the program's name as the User-Agent; only "tag_name" ("v1.0.1") is read from the answer.
/// Offline, no answer within eight seconds, 404 (the page is not there yet) or an answer that can't be read: nothing,
/// and nothing is written down.
/// </summary>
public static partial class NewVersion {
    /// <summary>Where a newer version is downloaded (the [Download page] of the notice).</summary>
    public const string ReleasesPage = "https://github.com/MuDawnLab/AlbumPlayer/releases/latest";
    const string LatestRelease = "https://api.github.com/repos/MuDawnLab/AlbumPlayer/releases/latest";

    /// <summary>The checks put a stand-in here, so nothing goes to GitHub.</summary>
    public static Func<Task<string?>>? AskerForChecks { get; set; }

    [GeneratedRegex("\"tag_name\"\\s*:\\s*\"v?([0-9]+(?:\\.[0-9]+){1,3})\"")]
    private static partial Regex Tag();

    /// <summary>The newer version ("1.0.1"), or null: none, or no answer. Behind; never throws.</summary>
    public static async Task<string?> NewerAsync() {
        try {
            string? latest = AskerForChecks != null ? await AskerForChecks().ConfigureAwait(false) : await Latest().ConfigureAwait(false);
            return latest != null && AppInfo.IsNewer(latest, AppInfo.Version) ? latest : null;
        } catch (Exception) { return null; }
    }

    static async Task<string?> Latest() {
        try {
            using var handler = new HttpClientHandler { UseCookies = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 1 << 20 };
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease);
            request.Headers.TryAddWithoutValidation("User-Agent", "AlbumPlayer");
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var answer = await client.SendAsync(request).ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode) return null;
            var match = Tag().Match(await answer.Content.ReadAsStringAsync().ConfigureAwait(false));
            return match.Success ? match.Groups[1].Value : null;
        } catch (Exception problem) when (problem is HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidOperationException or IOException) {
            return null;
        }
    }
}
