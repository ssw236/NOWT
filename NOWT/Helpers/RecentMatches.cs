using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NOWT.Objects;
using RestSharp;
using static NOWT.Helpers.Login;

namespace NOWT.Helpers;

// Each player's last few matches (agent, kills/deaths/assists, combat score, headshot rate and
// result) from Riot's match history. A match's details are the same for everyone in it and
// never change, so each match is fetched once and kept as a small summary.
public static class RecentMatches
{
    public const int Count = 5;

    // Queued together in their latest match only counts if that match was this recent.
    private static readonly TimeSpan PartyMatchWindow = TimeSpan.FromHours(3);

    private static readonly SemaphoreSlim Requests = new(4);
    private static readonly ConcurrentDictionary<string, Lazy<Task<MatchSummary>>> Summaries =
        new();

    private sealed record PlayerLine(
        Guid Agent,
        string TeamId,
        Guid PartyId,
        int Kills,
        int Deaths,
        int Assists,
        int Score,
        int Rounds,
        int Headshots,
        int Bodyshots,
        int Legshots,
        int Level
    );

    private sealed record TeamLine(bool Won, int RoundsWon);

    private sealed record MatchSummary(
        string MatchId,
        string MapId,
        DateTimeOffset Start,
        Dictionary<Guid, PlayerLine> Players,
        Dictionary<string, TeamLine> Teams
    );

    // A player's last 5 matches in the mode being played (ranked, unrated, swiftplay...);
    // custom games use any mode.
    public static async Task<RecentStatsData> GetAsync(Guid puuid, string queueId)
    {
        if (puuid == Guid.Empty)
            return RecentStatsData.Failed;
        try
        {
            var queue = queueId is null or "" or "custom" ? null : queueId;
            var ids = await GetMatchIdsAsync(puuid, queue, Count).ConfigureAwait(false);
            if (ids is null)
                return RecentStatsData.Failed;

            var summaries = await Task.WhenAll(ids.Select(GetSummaryAsync)).ConfigureAwait(false);
            var loaded = summaries
                .Where(s => s is not null && s.Players.ContainsKey(puuid))
                .ToList();
            if (ids.Count > 0 && loaded.Count == 0)
                return RecentStatsData.Failed;
            return Build(puuid, loaded);
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches.GetAsync failed: {e}", e);
            return RecentStatsData.Failed;
        }
    }

    // A player's latest finished match in any mode, for telling who queued together and for
    // their account level when they hide it in game. Null if it couldn't be loaded.
    public static async Task<LatestMatchInfo> GetLatestAsync(Guid puuid)
    {
        if (puuid == Guid.Empty)
            return null;
        try
        {
            var ids = await GetMatchIdsAsync(puuid, null, 1).ConfigureAwait(false);
            if (ids is null)
                return null;
            if (ids.Count == 0)
                return new LatestMatchInfo(null, Guid.Empty, default, 0);

            var latest = await GetSummaryAsync(ids[0]).ConfigureAwait(false);
            if (latest is null)
                return null;
            return latest.Players.TryGetValue(puuid, out var line)
                ? new LatestMatchInfo(latest.MatchId, line.PartyId, latest.Start, line.Level)
                : new LatestMatchInfo(null, Guid.Empty, default, 0);
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches.GetLatestAsync failed: {e}", e);
            return null;
        }
    }

    // Riot limits how often match history can be read. When it says to slow down, no more
    // requests are made for a while; whatever is missing is loaded at a later refresh.
    private static DateTime _pausedUntil;

    private static async Task<RestResponse> RequestAsync(string url, bool cache)
    {
        if (DateTime.UtcNow < _pausedUntil)
            return null;
        RestResponse response;
        await Requests.WaitAsync().ConfigureAwait(false);
        try
        {
            if (DateTime.UtcNow < _pausedUntil)
                return null;
            response = cache
                ? await DoCachedRequestAsync(Method.Get, url, true, maxAge: TimeSpan.FromMinutes(2))
                    .ConfigureAwait(false)
                : await DoCachedRequestAsync(Method.Get, url, true, bypassCache: true, displayError: false)
                    .ConfigureAwait(false);
        }
        finally
        {
            Requests.Release();
        }
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            var header = response.Headers?.FirstOrDefault(
                h => string.Equals(h.Name, "Retry-After", StringComparison.OrdinalIgnoreCase)
            );
            var wait = int.TryParse(header?.Value?.ToString(), out var seconds) && seconds > 0
                ? TimeSpan.FromSeconds(Math.Min(seconds, 300))
                : TimeSpan.FromSeconds(60);
            _pausedUntil = DateTime.UtcNow + wait;
            Constants.Log.Warning(
                "Riot is limiting match history requests; pausing them for {Seconds}s",
                wait.TotalSeconds
            );
        }
        return response;
    }

    private static async Task<List<string>> GetMatchIdsAsync(Guid puuid, string queue, int count)
    {
        var url =
            $"https://pd.{Constants.Region}.a.pvp.net/match-history/v1/history/{puuid}?startIndex=0&endIndex={count}"
            + (queue is null ? "" : $"&queue={queue}");
        var response = await RequestAsync(url, cache: true).ConfigureAwait(false);
        if (response is null || !response.IsSuccessful || string.IsNullOrEmpty(response.Content))
            return null;

        using var doc = JsonDocument.Parse(response.Content);
        if (!doc.RootElement.TryGetProperty("History", out var history))
            return new List<string>();
        return history
            .EnumerateArray()
            .Select(h => h.TryGetProperty("MatchID", out var id) ? id.GetString() : null)
            .Where(id => !string.IsNullOrEmpty(id))
            .ToList();
    }

    private static Task<MatchSummary> GetSummaryAsync(string matchId)
    {
        if (Summaries.Count > 500)
            Summaries.Clear();
        var lazy = Summaries.GetOrAdd(
            matchId,
            id => new Lazy<Task<MatchSummary>>(() => FetchSummaryAsync(id))
        );
        return lazy.Value;
    }

    private static async Task<MatchSummary> FetchSummaryAsync(string matchId)
    {
        // Not kept in the shared response cache: details are large, the summary is enough.
        var response = await RequestAsync(
                $"https://pd.{Constants.Region}.a.pvp.net/match-details/v1/matches/{matchId}",
                cache: false
            )
            .ConfigureAwait(false);
        if (response is null || !response.IsSuccessful || string.IsNullOrEmpty(response.Content))
        {
            Summaries.TryRemove(matchId, out _); // try again next time
            return null;
        }
        return ParseSummary(matchId, response.Content);
    }

    private static int Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.Number
            ? v.GetInt32()
            : 0;

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static Guid GuidOf(JsonElement e, string name) =>
        Guid.TryParse(Str(e, name), out var g) ? g : Guid.Empty;

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    // Keeps only what the "Last 5" view and party grouping need. Names are never read.
    private static MatchSummary ParseSummary(string matchId, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var info = root.TryGetProperty("matchInfo", out var mi) ? mi : default;
        var startMillis =
            info.ValueKind == JsonValueKind.Object
            && info.TryGetProperty("gameStartMillis", out var s)
            && s.ValueKind == JsonValueKind.Number
                ? s.GetInt64()
                : 0;

        var shots = new Dictionary<Guid, (int Head, int Body, int Leg)>();
        foreach (var round in Items(root, "roundResults"))
        foreach (var stats in Items(round, "playerStats"))
        {
            var subject = GuidOf(stats, "subject");
            shots.TryGetValue(subject, out var total);
            foreach (var hit in Items(stats, "damage"))
                total = (
                    total.Head + Int(hit, "headshots"),
                    total.Body + Int(hit, "bodyshots"),
                    total.Leg + Int(hit, "legshots")
                );
            shots[subject] = total;
        }

        var players = new Dictionary<Guid, PlayerLine>();
        foreach (var p in Items(root, "players"))
        {
            var subject = GuidOf(p, "subject");
            if (subject == Guid.Empty)
                continue;
            var stats = p.TryGetProperty("stats", out var st) ? st : default;
            shots.TryGetValue(subject, out var hits);
            players[subject] = new PlayerLine(
                GuidOf(p, "characterId"),
                Str(p, "teamId"),
                GuidOf(p, "partyId"),
                Int(stats, "kills"),
                Int(stats, "deaths"),
                Int(stats, "assists"),
                Int(stats, "score"),
                Int(stats, "roundsPlayed"),
                hits.Head,
                hits.Body,
                hits.Leg,
                Int(p, "accountLevel")
            );
        }

        var teams = new Dictionary<string, TeamLine>();
        foreach (var t in Items(root, "teams"))
        {
            var id = Str(t, "teamId");
            if (id is null)
                continue;
            var won = t.TryGetProperty("won", out var w) && w.ValueKind == JsonValueKind.True;
            teams[id] = new TeamLine(won, Int(t, "roundsWon"));
        }

        return new MatchSummary(
            matchId,
            Str(info, "mapId"),
            DateTimeOffset.FromUnixTimeMilliseconds(startMillis),
            players,
            teams
        );
    }

    private static Dictionary<string, ValMap> _maps;
    private static Dictionary<Guid, string> _agents;

    private static void LoadNames()
    {
        try
        {
            _maps ??= new Dictionary<string, ValMap>(
                JsonSerializer.Deserialize<Dictionary<string, ValMap>>(
                    File.ReadAllText(Constants.LocalAppDataPath + "\\ValAPI\\maps.json")
                ) ?? new(),
                StringComparer.OrdinalIgnoreCase
            );
            _agents ??=
                JsonSerializer.Deserialize<Dictionary<Guid, string>>(
                    File.ReadAllText(Constants.LocalAppDataPath + "\\ValAPI\\agents.json")
                ) ?? new();
        }
        catch (Exception e)
        {
            Constants.Log.Warning("RecentMatches: map or agent names unavailable: {e}", e.Message);
            _maps ??= new Dictionary<string, ValMap>();
            _agents ??= new Dictionary<Guid, string>();
        }
    }

    private static RecentStatsData Build(Guid puuid, IEnumerable<MatchSummary> matches)
    {
        LoadNames();
        var games = matches.OrderByDescending(m => m.Start).Take(Count).ToList();
        if (games.Count == 0)
            return new RecentStatsData { Status = "No matches in this mode", Complete = true };

        var list = new List<RecentMatch>();
        int kills = 0, deaths = 0, score = 0, rounds = 0, head = 0, body = 0, leg = 0;
        int wins = 0, losses = 0;
        foreach (var game in games)
        {
            var me = game.Players[puuid];
            kills += me.Kills;
            deaths += me.Deaths;
            score += me.Score;
            rounds += me.Rounds;
            head += me.Headshots;
            body += me.Bodyshots;
            leg += me.Legshots;

            game.Teams.TryGetValue(me.TeamId ?? "", out var team);
            var otherRounds = game.Teams
                .Where(t => t.Key != me.TeamId)
                .Select(t => t.Value.RoundsWon)
                .DefaultIfEmpty(0)
                .Max();
            var won = team?.Won == true;
            var lost = team is not null && !won && game.Teams.Values.Any(t => t.Won);
            if (won)
                wins++;
            else if (lost)
                losses++;

            var map =
                game.MapId is not null && _maps.TryGetValue(game.MapId, out var m) ? m.Name : "";
            var agent = _agents.TryGetValue(me.Agent, out var a) ? a : "";
            var image = Constants.LocalAppDataPath + $"\\ValAPI\\agentsimg\\{me.Agent}.png";
            var result = won ? "Win" : lost ? "Loss" : "Draw";
            var parts = new List<string>();
            if (map != "")
                parts.Add(map);
            parts.Add(team is null ? result : $"{result} {team.RoundsWon}-{otherRounds}");
            parts.Add($"{agent} {me.Kills}/{me.Deaths}/{me.Assists}".Trim());
            if (me.Rounds > 0)
                parts.Add($"ACS {me.Score / me.Rounds}");
            var shots = me.Headshots + me.Bodyshots + me.Legshots;
            if (shots > 0)
                parts.Add($"HS {100 * me.Headshots / shots}%");

            list.Add(
                new RecentMatch
                {
                    AgentImage = File.Exists(image) ? new Uri(image) : null,
                    Kda = $"{me.Kills}/{me.Deaths}/{me.Assists}",
                    ResultColour = won ? "#32e2b2" : lost ? "#ff4654" : "#7f7f7f",
                    Tooltip = string.Join(" · ", parts)
                }
            );
        }

        var allShots = head + body + leg;
        return new RecentStatsData
        {
            Matches = list,
            Kd = (kills / (double)Math.Max(1, deaths)).ToString("0.00", CultureInfo.InvariantCulture),
            Acs = rounds > 0 ? (score / rounds).ToString(CultureInfo.InvariantCulture) : "-",
            Headshots = allShots > 0 ? $"{100 * head / allShots}%" : "-",
            Record = $"{wins}W {losses}L",
            Complete = true
        };
    }

    // Presences only show the parties of some players (your friends, for example). Players
    // with no party known who were in the same party in their latest match, a recent one, and
    // are on the same team again almost certainly queued together. Returns whether any changed.
    public static bool InferParties(IReadOnlyList<Player> players)
    {
        var changed = false;
        var groups = players
            .Where(
                p =>
                    p?.PlayerUiData is not null
                    && p.LatestMatch?.MatchId is not null
                    && p.LatestMatch.PartyId != Guid.Empty
                    && DateTimeOffset.UtcNow - p.LatestMatch.Start < PartyMatchWindow
            )
            .GroupBy(p => (p.TeamId, p.LatestMatch.MatchId, p.LatestMatch.PartyId))
            .Where(g => g.Count() > 1);

        foreach (var group in groups)
        {
            var known = group
                .Select(p => p.PlayerUiData.PartyUuid)
                .FirstOrDefault(id => id != Guid.Empty);
            var partyId = known != Guid.Empty ? known : group.Key.PartyId;
            foreach (var player in group.Where(p => p.PlayerUiData.PartyUuid == Guid.Empty))
            {
                player.PlayerUiData.PartyUuid = partyId;
                changed = true;
            }
        }
        return changed;
    }
}
