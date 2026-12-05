using System;
using System.Linq;
using System.Net;
using System.Threading;
using RestSharp;

namespace NOWT.Helpers;

// Whether Riot has said NOWT is making too many requests (HTTP 429), and until when. Match
// history requests stop until then, the match view says so, and what's missing loads after.
public static class RateLimit
{
    private static long _untilTicks;

    public static DateTime Until => new(Interlocked.Read(ref _untilTicks), DateTimeKind.Utc);

    public static bool Active => DateTime.UtcNow < Until;

    public static int SecondsLeft =>
        Active ? (int)Math.Ceiling((Until - DateTime.UtcNow).TotalSeconds) : 0;

    // Takes note of a response: if Riot is limiting requests, waits as long as it asks
    // (Retry-After, at most 5 minutes) or a minute. Returns whether it was limiting them.
    public static bool Note(RestResponse response)
    {
        if (response?.StatusCode != HttpStatusCode.TooManyRequests)
            return false;
        var header = response.Headers?.FirstOrDefault(
            h => string.Equals(h.Name, "Retry-After", StringComparison.OrdinalIgnoreCase)
        );
        var wait =
            int.TryParse(header?.Value?.ToString(), out var seconds) && seconds > 0
                ? TimeSpan.FromSeconds(Math.Min(seconds, 300))
                : TimeSpan.FromSeconds(60);
        var until = DateTime.UtcNow + wait;
        if (until > Until)
            Interlocked.Exchange(ref _untilTicks, until.Ticks);
        Constants.Log?.Warning("Riot is limiting requests; waiting {Seconds}s", wait.TotalSeconds);
        return true;
    }
}
