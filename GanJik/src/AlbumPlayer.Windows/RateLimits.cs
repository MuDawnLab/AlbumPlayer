using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace AlbumPlayer.Windows;

/// <summary>
/// What a service says when it is asked too often: how long to wait, and whether waiting helps at all (an empty balance is
/// answered with the same 429 by some services).
/// </summary>
public static partial class RateLimits {
    /// <summary>The longest wait that is still kept to: a service that counts by the hour is waited for, one that counts by the day is not.</summary>
    public const double LongestWaitSec = 70 * 60;
    /// <summary>Without a time from the service, it is asked this many times before giving up (about ten minutes).</summary>
    public const int MostTries = 12;

    static readonly double[] Steps = [5, 10, 20, 40, 60];
    /// <summary>The checks make the waits short.</summary>
    public static double Scale = 1;

    /// <summary>The wait before the next try, null to give up. <paramref name="attempt"/> counts the tries that were refused so far (from 1).</summary>
    public static TimeSpan? WaitBefore(double? retryAfterSec, int attempt) {
        if (attempt > MostTries || retryAfterSec > LongestWaitSec) return null;
        // (A little more than asked for, so that the count has really moved on.)
        double sec = retryAfterSec is > 0 ? retryAfterSec.Value + 1 : Steps[Math.Min(attempt - 1, Steps.Length - 1)];
        return TimeSpan.FromSeconds(sec * Scale);
    }

    public static double? RetryAfter(HttpResponseMessage response, string body) {
        if (response.Headers.RetryAfter is { } header) {
            if (header.Delta is { } delta) return Math.Max(0, delta.TotalSeconds);
            if (header.Date is { } date) return Math.Max(0, (date - DateTimeOffset.UtcNow).TotalSeconds);
        }
        return RetryAfterInBody(body);
    }

    /// <summary>"retryDelay": "23s" (Gemini), "try again in 7m12.5s" (Groq, OpenAI).</summary>
    public static double? RetryAfterInBody(string? body) {
        var found = InWords().Match(body ?? "");
        if (!found.Success) return null;
        double Of(string group) => double.TryParse(found.Groups[group].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
        if (found.Groups["ms"].Success) return Of("ms") / 1000;
        double sec = Of("h") * 3600 + Of("m") * 60 + Of("s");
        return sec > 0 ? sec : null;
    }

    [GeneratedRegex("""(?:try again in|retryDelay"\s*:\s*")\s*(?:(?<ms>\d+(?:\.\d+)?)ms|(?:(?<h>\d+)h)?(?:(?<m>\d+)m)?(?:(?<s>\d+(?:\.\d+)?)s)?)""", RegexOptions.IgnoreCase)]
    private static partial Regex InWords();

    /// <summary>The balance or the plan's credit is used up: only the person can mend that.</summary>
    public static bool OutOfCredit(string? body) {
        string b = (body ?? "").ToLowerInvariant();
        return b.Contains("insufficient_quota") || b.Contains("insufficient balance") || b.Contains("insufficient credit") || b.Contains("insufficient_credit")
            || b.Contains("billing_hard_limit") || b.Contains("credit balance is too low") || b.Contains("out of credits");
    }
}
