using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

    // Shows each ranked match's RR gain or loss, from the player's RR history (which loads with
    // their rank).
    public static void AddRr(RecentStatsData stats, IReadOnlyDictionary<string, int> rrByMatch)
    {
        if (stats?.Matches is null || rrByMatch is null)
            return;
        foreach (var match in stats.Matches)
            if (match.MatchId is not null && rrByMatch.TryGetValue(match.MatchId, out var change))
                match.Rr = change > 0 ? $"+{change}" : change.ToString(CultureInfo.InvariantCulture);
    }

    // A player's last 5 matches in the mode being played (ranked, unrated, swiftplay...);
    // custom games use any mode.
    public static async Task<RecentStatsData> GetAsync(Guid puuid, string queueId)
    {
        if (puuid == Guid.Empty)
            return Failed;
        try
        {
            var queue = queueId is null or "" or "custom" ? null : queueId;
            var history = await GetHistoryAsync(puuid).ConfigureAwait(false);
            if (history is null)
                return Failed;
            var ids = history
                .Where(h => queue is null || h.QueueId == queue)
                .Select(h => h.MatchId)
                .Take(Count)
                .ToList();
            // Mostly played other modes lately: ask for this mode's matches alone.
            if (ids.Count < Count && queue is not null && history.Count >= HistoryPage)
                ids = await GetModeHistoryAsync(puuid, queue).ConfigureAwait(false);
            if (ids is null)
                return Failed;

            var summaries = await Task.WhenAll(ids.Select(GetSummaryAsync)).ConfigureAwait(false);
            var loaded = summaries
                .Where(s => s is not null && s.Players.ContainsKey(puuid))
                .ToList();
            if (ids.Count > 0 && loaded.Count == 0)
                return Failed;
            return Build(puuid, loaded);
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches.GetAsync failed: {e}", e);
            return Failed;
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
            var history = await GetHistoryAsync(puuid).ConfigureAwait(false);
            if (history is null)
                return null;
            if (history.Count == 0)
                return new LatestMatchInfo(null, Guid.Empty, default, 0);

            var latest = await GetSummaryAsync(history[0].MatchId).ConfigureAwait(false);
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
    // requests are made for a while (see RateLimit); whatever is missing is loaded after.
    // One client for all of these requests, so they reuse its connections to Riot instead of
    // opening a new one each.
    private static readonly RestClient Client = new();

    private static async Task<RestResponse> RequestAsync(string url)
    {
        if (RateLimit.Active)
            return null;
        RestResponse response;
        await Requests.WaitAsync().ConfigureAwait(false);
        try
        {
            if (RateLimit.Active)
                return null;
            var request = new RestRequest(url);
            AddAuthToRequest(request);
            response = await Client.ExecuteGetAsync(request).ConfigureAwait(false);
        }
        finally
        {
            Requests.Release();
        }
        if (!RateLimit.Note(response) && !response.IsSuccessful)
            Constants.Log.Warning(
                "RecentMatches: request failed ({Status}): {Error}",
                (int)response.StatusCode,
                response.ErrorMessage
            );
        return response;
    }

    // Couldn't load: because Riot is limiting requests (it's loaded again once it stops), or not.
    private static RecentStatsData Failed =>
        RateLimit.Active ? RecentStatsData.Limited : RecentStatsData.Failed;

    // A player's latest matches in any mode, newest first. One page serves both their latest
    // match and, usually, their last 5 in the mode being played, so it's fetched once and
    // shared for a couple of minutes. Null if it couldn't be loaded.
    private const int HistoryPage = 20;
    private static readonly TimeSpan HistoryAge = TimeSpan.FromMinutes(2);

    private sealed record HistoryEntry(string MatchId, string QueueId);

    private static readonly ConcurrentDictionary<
        Guid,
        (DateTime At, Lazy<Task<List<HistoryEntry>>> Fetch)
    > Histories = new();

    private static Task<List<HistoryEntry>> GetHistoryAsync(Guid puuid)
    {
        if (Histories.Count > 200)
            foreach (var old in Histories.Where(h => DateTime.UtcNow - h.Value.At > HistoryAge))
                Histories.TryRemove(old.Key, out _);

        var entry = Histories.AddOrUpdate(
            puuid,
            _ => NewFetch(),
            (_, old) => Usable(old) ? old : NewFetch()
        );
        return entry.Fetch.Value;

        (DateTime, Lazy<Task<List<HistoryEntry>>>) NewFetch() =>
            (
                DateTime.UtcNow,
                new Lazy<Task<List<HistoryEntry>>>(
                    () => FetchHistoryAsync(puuid, $"startIndex=0&endIndex={HistoryPage}")
                )
            );

        // Still fresh, and not a failure that should be tried again.
        static bool Usable((DateTime At, Lazy<Task<List<HistoryEntry>>> Fetch) old) =>
            DateTime.UtcNow - old.At < HistoryAge
            && !(
                old.Fetch.IsValueCreated
                && old.Fetch.Value.IsCompleted
                && old.Fetch.Value.Result is null
            );
    }

    private static async Task<List<string>> GetModeHistoryAsync(Guid puuid, string queue) =>
        (await FetchHistoryAsync(puuid, $"startIndex=0&endIndex={Count}&queue={queue}")
            .ConfigureAwait(false))
            ?.Select(h => h.MatchId)
            .ToList();

    private static async Task<List<HistoryEntry>> FetchHistoryAsync(Guid puuid, string query)
    {
        try
        {
            var response = await RequestAsync(
                    $"https://pd.{Constants.Region}.a.pvp.net/match-history/v1/history/{puuid}?{query}"
                )
                .ConfigureAwait(false);
            if (response is null || !response.IsSuccessful || string.IsNullOrEmpty(response.Content))
                return null;

            using var doc = JsonDocument.Parse(response.Content);
            return Items(doc.RootElement, "History")
                .Select(h => new HistoryEntry(Str(h, "MatchID"), Str(h, "QueueID")))
                .Where(h => !string.IsNullOrEmpty(h.MatchId))
                .ToList();
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches: match history unreadable: {e}", e);
            return null;
        }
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
        // Details are large; only the summary is kept.
        try
        {
            var response = await RequestAsync(
                    $"https://pd.{Constants.Region}.a.pvp.net/match-details/v1/matches/{matchId}"
                )
                .ConfigureAwait(false);
            if (response is not null && response.IsSuccessful && !string.IsNullOrEmpty(response.Content))
                return ParseSummary(matchId, response.Content);
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches: match details unreadable: {e}", e);
        }
        Summaries.TryRemove(matchId, out _); // try again next time
        return null;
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

    // Keeps only what the cards and party grouping need. Names are never read.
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

    // Agent icons show small in the cards, 50 at a time: each agent's is decoded once, at about
    // that size, and shared by every card instead of each loading the full image.
    private static readonly ConcurrentDictionary<Guid, ImageSource> AgentIcons = new();

    private static ImageSource AgentIcon(Guid agent)
    {
        if (AgentIcons.TryGetValue(agent, out var icon))
            return icon;
        var path = Constants.LocalAppDataPath + $"\\ValAPI\\agentsimg\\{agent}.png";
        if (!File.Exists(path))
            return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 96;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return AgentIcons.GetOrAdd(agent, image);
        }
        catch (Exception e)
        {
            Constants.Log.Warning("RecentMatches: agent icon unreadable: {e}", e.Message);
            return null;
        }
    }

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
                    MatchId = game.MatchId,
                    AgentImage = AgentIcon(me.Agent),
                    Kda = $"{me.Kills}/{me.Deaths}/{me.Assists}",
                    ResultColour = won ? "#32e2b2" : lost ? "#ff4654" : "#7f7f7f",
                    Tooltip = string.Join(" · ", parts)
                }
            );
        }

        var allShots = head + body + leg;
        var kd = kills / (double)Math.Max(1, deaths);
        return new RecentStatsData
        {
            Matches = list,
            Kd = kd.ToString("0.00", CultureInfo.InvariantCulture),
            Acs = rounds > 0 ? (score / rounds).ToString(CultureInfo.InvariantCulture) : "-",
            Headshots = allShots > 0 ? $"{100 * head / allShots}%" : "-",
            Record = $"{wins}W {losses}L",
            KdValue = kd,
            HeadshotPercent = allShots > 0 ? 100 * head / allShots : null,
            Complete = true
        };
    }

    // Which of the given players were in one of your recent matches, with you or against you.
    // Both your match history and theirs list such a match, so it uses only the histories the
    // cards already loaded, and details of at most a few matches to tell which side they were
    // on. Players missing from the result weren't found (or their history isn't loaded yet).
    // The caller leaves out players who hide their name, so this never tells you that a
    // hidden player is one you met before.
    public static async Task<Dictionary<Guid, PlayedBeforeInfo>> PlayedBeforeAsync(
        Guid me,
        IEnumerable<Guid> others
    )
    {
        var found = new Dictionary<Guid, PlayedBeforeInfo>();
        try
        {
            var mine = await GetHistoryAsync(me).ConfigureAwait(false);
            if (mine is null || mine.Count == 0)
                return found;
            var myIndex = new Dictionary<string, int>();
            for (var i = 0; i < mine.Count; i++)
                myIndex.TryAdd(mine[i].MatchId, i);

            var detailsLeft = MaxPlayedBeforeDetails;
            foreach (var other in others)
            {
                var theirs = CachedHistory(other);
                if (theirs is null)
                    continue;
                var shared = theirs
                    .Where(h => myIndex.ContainsKey(h.MatchId))
                    .Select(h => myIndex[h.MatchId])
                    .Distinct()
                    .OrderBy(i => i)
                    .ToList();
                if (shared.Count == 0)
                {
                    found[other] = null;
                    continue;
                }
                var latest = mine[shared[0]].MatchId;
                var summary = CachedSummary(latest);
                if (summary is null && detailsLeft > 0)
                {
                    detailsLeft--;
                    summary = await GetSummaryAsync(latest).ConfigureAwait(false);
                }
                found[other] = DescribePlayedBefore(me, other, shared[0] + 1, shared.Count, summary);
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches.PlayedBeforeAsync failed: {e}", e);
        }
        return found;
    }

    private const int MaxPlayedBeforeDetails = 6;

    private static List<HistoryEntry> CachedHistory(Guid puuid) =>
        Histories.TryGetValue(puuid, out var entry)
        && entry.Fetch.IsValueCreated
        && entry.Fetch.Value.IsCompletedSuccessfully
            ? entry.Fetch.Value.Result
            : null;

    private static MatchSummary CachedSummary(string matchId) =>
        Summaries.TryGetValue(matchId, out var lazy)
        && lazy.IsValueCreated
        && lazy.Value.IsCompletedSuccessfully
            ? lazy.Value.Result
            : null;

    private static PlayedBeforeInfo DescribePlayedBefore(
        Guid me,
        Guid other,
        int matchesAgo,
        int sharedCount,
        MatchSummary summary
    )
    {
        var when = matchesAgo == 1 ? "in your last match" : $"{matchesAgo} matches ago";
        var more = sharedCount > 1 ? $" · in {sharedCount} of your last {HistoryPage} matches" : "";
        if (
            summary is null
            || !summary.Players.TryGetValue(me, out var you)
            || !summary.Players.TryGetValue(other, out var them)
        )
            return new PlayedBeforeInfo($"In one of your recent matches, {when}{more}", PlayedBeforeSide.Unknown);

        LoadNames();
        var agent = _agents.TryGetValue(them.Agent, out var name) ? name + " " : "";
        var line = $"{agent}{them.Kills}/{them.Deaths}/{them.Assists}";
        summary.Teams.TryGetValue(you.TeamId ?? "", out var yourTeam);
        var outcome =
            yourTeam is null ? ""
            : yourTeam.Won ? " · you won"
            : summary.Teams.Values.Any(t => t.Won) ? " · you lost"
            : " · draw";
        return you.TeamId is not null && you.TeamId == them.TeamId
            ? new PlayedBeforeInfo($"On your team {when} ({line}){outcome}{more}", PlayedBeforeSide.WithYou)
            : new PlayedBeforeInfo($"Played against you {when} ({line}){outcome}{more}", PlayedBeforeSide.AgainstYou);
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
