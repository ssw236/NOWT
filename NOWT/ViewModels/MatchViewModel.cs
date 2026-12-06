using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NOWT.Helpers;
using NOWT.Objects;

namespace NOWT.ViewModels;

public partial class MatchViewModel : ObservableObject
{
    public delegate void EventAction();

    [ObservableProperty]
    private int _countdownTime = 80;

    [ObservableProperty]
    private DispatcherTimer _countTimer;

    [ObservableProperty]
    private List<Player> _leftPlayerList;

    [ObservableProperty]
    private MatchDetails _match;

    [ObservableProperty]
    private LoadingOverlay _overlay;

    [ObservableProperty]
    private string _refreshTime = "-";
    private int _resettime = 80;

    [ObservableProperty]
    private List<Player> _rightPlayerList;

    // Each team's average current rank, shown above its cards; null when not known.
    [ObservableProperty]
    private TeamAverage _leftAverage;

    [ObservableProperty]
    private TeamAverage _rightAverage;

    // Which badges players have in this match, for the banner that explains them; null when none.
    [ObservableProperty]
    private BadgeLegend _badgeLegend;

    // While Riot is limiting requests, says so and when NOWT tries again; null otherwise.
    [ObservableProperty]
    private string _rateLimitNotice;

    // Above each player's last 5 matches in their card, e.g. "LAST 5 RANKED".
    private string _recentTitle = "LAST 5 MATCHES";

    public MatchViewModel()
    {
        _countTimer = new DispatcherTimer();
        _countTimer.Tick += UpdateTimersAsync;
        _countTimer.Interval = new TimeSpan(0, 0, 1);

        Match = new MatchDetails();
        Overlay = new LoadingOverlay
        {
            Header = "Loading",
            Content = "Getting Match Details",
            IsBusy = false
        };

        LeftPlayerList = new List<Player>();
        RightPlayerList = new List<Player>();
    }

    public event EventAction GoHomeEvent;

    [RelayCommand]
    private void PassiveLoadAsync()
    {
        if (!_countTimer.IsEnabled)
            _countTimer.Start();
    }

    [RelayCommand]
    private async Task PassiveLoadCheckAsync()
    {
        if (!_countTimer.IsEnabled)
        {
            _countTimer.Start();
            await GetMatchInfoAsync().ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void StopPassiveLoadAsync()
    {
        CountTimer?.Stop();
        RefreshTime = "-";
    }

    private async void UpdateTimersAsync(object sender, EventArgs e)
    {
        RefreshTime = CountdownTime + "s";
        var notice = RateLimit.Active
            ? $"Riot rate limit: retrying in {RateLimit.SecondsLeft}s"
            : null;
        if (notice != RateLimitNotice)
            RateLimitNotice = notice;
        if (CountdownTime <= 0)
        {
            CountdownTime = _resettime;
            await GetMatchInfoAsync().ConfigureAwait(false);
        }
        else if (LiveMatch.InAgentSelect && CountdownTime % 3 == 0)
        {
            await CheckAgentSelectAsync();
        }

        CountdownTime--;
    }

    private bool _checkingAgentSelect;
    private bool _loading;
    private bool _waitingAfterDodge;
    private int _endedChecks;
    private string _queueId;

    // After a dodge, how long to wait here for the next agent select before going home.
    private const int WaitAfterDodgeSeconds = 300;

    // Agent select only shows your own team, and can be dodged. Every few seconds, check
    // whether it has ended: when the match starts, load it so the enemy team shows from the
    // loading screen on; when it was dodged, wait for the next agent select and load it as
    // soon as it starts.
    private async Task CheckAgentSelectAsync()
    {
        if (_checkingAgentSelect || _loading)
            return;

        _checkingAgentSelect = true;
        try
        {
            var change = await LiveMatch.CheckAgentSelectAsync();
            // Between agent select and the match there can be a moment with neither, so a
            // dodge only counts once agent select has been gone for two checks in a row.
            _endedChecks = change == LiveMatch.AgentSelectChange.Ended ? _endedChecks + 1 : 0;
            switch (change)
            {
                case LiveMatch.AgentSelectChange.Started:
                    Constants.Log.Information("Agent select ended; loading the match");
                    CountdownTime = _resettime;
                    await GetMatchInfoAsync();
                    break;
                case LiveMatch.AgentSelectChange.NewAgentSelect:
                    Constants.Log.Information("A new agent select started; loading it");
                    CountdownTime = _resettime;
                    await GetMatchInfoAsync();
                    break;
                case LiveMatch.AgentSelectChange.Ended when _endedChecks >= 2 && !_waitingAfterDodge:
                    Constants.Log.Information("Agent select ended without a match (dodged)");
                    _waitingAfterDodge = true;
                    LeftPlayerList = new List<Player>();
                    RightPlayerList = new List<Player>();
                    LeftAverage = null;
                    RightAverage = null;
                    BadgeLegend = null;
                    Match = new MatchDetails();
                    Overlay = new LoadingOverlay
                    {
                        IsBusy = true,
                        Header = "Match dodged",
                        Content = "Waiting for the next agent select",
                        Progress = 0
                    };
                    CountdownTime = WaitAfterDodgeSeconds;
                    break;
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("CheckAgentSelectAsync failed: {e}", e);
        }
        finally
        {
            _checkingAgentSelect = false;
        }
    }

    [RelayCommand]
    private async Task GetMatchInfoAsync()
    {
        if (_loading)
            return;
        _loading = true;
        _waitingAfterDodge = false;
        Overlay = new LoadingOverlay
        {
            IsBusy = true,
            Header = "Loading",
            Progress = 0
        };

        try
        {
            LiveMatch newLiveMatch = new();
            if (await LiveMatch.LiveMatchChecksAsync().ConfigureAwait(false))
            {
                var AllPlayers = new List<Player>();
                Overlay.Content = "Getting Player Details";
                AllPlayers = await newLiveMatch
                    .LiveMatchOutputAsync(UpdatePercentage)
                    .ConfigureAwait(false);
                _queueId = newLiveMatch.QueueId;

                if (newLiveMatch.Status != "PREGAME")
                {
                    _resettime = 120;
                    CountdownTime = 120;
                }

                var sideBySide = newLiveMatch.QueueId == "deathmatch" || AllPlayers.Count > 10;
                if (sideBySide)
                {
                    var mid = AllPlayers.Count / 2;
                    LeftPlayerList = AllPlayers.Take(mid).ToList();
                    RightPlayerList = AllPlayers.Skip(mid).ToList();
                }
                else
                {
                    LeftPlayerList.Clear();
                    RightPlayerList.Clear();
                    foreach (var player in AllPlayers)
                        switch (player.TeamId)
                        {
                            case "Blue":
                                LeftPlayerList.Add(player);
                                break;
                            case "Red":
                                RightPlayerList.Add(player);
                                break;
                        }

                    LeftPlayerList = LeftPlayerList.ToList();
                    RightPlayerList = RightPlayerList.ToList();
                }

                AllPlayers.Clear();

                // Modes without teams show the whole lobby's average.
                LeftAverage = PlayerHints.AverageRank(
                    (sideBySide ? LeftPlayerList.Concat(RightPlayerList) : LeftPlayerList).Select(CurrentTier)
                );
                RightAverage = sideBySide ? null : PlayerHints.AverageRank(RightPlayerList.Select(CurrentTier));

                if (newLiveMatch.MatchInfo != null)
                    Match = newLiveMatch.MatchInfo;

                if (LiveMatch.InAgentSelect)
                    Tray.NotifyAgentSelect(LiveMatch.Matchid, Match?.Map, Match?.GameMode);

                _recentTitle = "LAST 5 " + ModeLabel(_queueId, Match?.GameMode);
                UpdateStats();

                Overlay.IsBusy = false;
            }
            else
            {
                CountTimer?.Stop();
                // The match is over: ranks and RR have changed since they were loaded.
                Login.ForgetPlayerData();
                GoHomeEvent?.Invoke();
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetMatchInfoAsync failed: {e}", e);
        }
        finally
        {
            Overlay.IsBusy = false;
            _loading = false;
        }

        GC.Collect();
    }

    // What the stats cover: matches in the mode being played; custom games use any mode.
    public static string ModeLabel(string queueId, string gameMode) =>
        queueId switch
        {
            "competitive" => "RANKED",
            null or "" or "custom" => "MATCHES",
            _ => string.IsNullOrEmpty(gameMode) ? queueId.ToUpperInvariant() : gameMode.ToUpperInvariant()
        };

    // Riot limits how often match history can be read, so as little of it as possible is: players'
    // latest matches and last 5 can't change while a match is played, so each is loaded once per
    // match (and again only if it failed). Refreshes during the match request none of it again.
    private Guid _statsMatchId;
    private readonly ConcurrentDictionary<Guid, LatestMatchInfo> _latestMatches = new();
    private readonly ConcurrentDictionary<Guid, RecentStatsData> _shownStats = new();
    private readonly SemaphoreSlim _recentStatsLock = new(1);

    // Who was in one of your recent matches; null for players checked and not found.
    private readonly ConcurrentDictionary<Guid, PlayedBeforeInfo> _playedBefore = new();

    private List<Player> CurrentPlayers() =>
        LeftPlayerList.Concat(RightPlayerList).Where(p => p.PlayerUiData is not null).ToList();

    private static int CurrentTier(Player player) => player.RankData?.Tiers?.FirstOrDefault() ?? 0;

    // Your party's ID in this match, or Guid.Empty if you queued alone.
    private static Guid YourParty(IEnumerable<Player> players) =>
        players.FirstOrDefault(p => p.PlayerUiData.Puuid == Constants.Ppuuid)?.PlayerUiData.PartyUuid
        ?? Guid.Empty;

    // You and the players you queued with get no badges: you know who they are.
    private static bool IsYouOrYourParty(Player player, Guid yourParty) =>
        player.PlayerUiData.Puuid == Constants.Ppuuid
        || (yourParty != Guid.Empty && player.PlayerUiData.PartyUuid == yourParty);

    private static string SmurfHintFor(Player player, RecentStatsData stats, Guid yourParty)
    {
        if (IsYouOrYourParty(player, yourParty))
            return null;
        int.TryParse(player.AccountLevel, NumberStyles.None, CultureInfo.InvariantCulture, out var level);
        var rank = player.RankData;
        return PlayerHints.SmurfHint(
            level,
            CurrentTier(player),
            rank?.PeakTier ?? 0,
            stats?.KdValue,
            stats?.HeadshotPercent,
            rank?.ActWins ?? 0,
            rank?.ActGames ?? 0
        );
    }

    // Marks the players who were in one of your recent matches. Players who hide their name
    // ("----") are left out, so a hidden player is never shown as one you met before.
    private async Task UpdatePlayedBeforeAsync(List<Player> players)
    {
        try
        {
            var yourParty = YourParty(players);
            var candidates = players
                .Where(
                    p =>
                        !IsYouOrYourParty(p, yourParty)
                        && p.IgnData?.Username is { Length: > 0 } name
                        && name != "----"
                )
                .ToList();
            foreach (var player in candidates)
                if (_playedBefore.TryGetValue(player.PlayerUiData.Puuid, out var known))
                    player.PlayedBefore = known;

            var toCheck = candidates.Where(p => !_playedBefore.ContainsKey(p.PlayerUiData.Puuid)).ToList();
            if (toCheck.Count == 0)
                return;
            var matchId = _statsMatchId;
            var found = await RecentMatches
                .PlayedBeforeAsync(Constants.Ppuuid, toCheck.Select(p => p.PlayerUiData.Puuid))
                .ConfigureAwait(false);
            if (matchId != _statsMatchId)
                return;
            foreach (var player in toCheck)
                if (found.TryGetValue(player.PlayerUiData.Puuid, out var info))
                {
                    _playedBefore[player.PlayerUiData.Puuid] = info;
                    player.PlayedBefore = info;
                }
        }
        catch (Exception e)
        {
            Constants.Log.Error("UpdatePlayedBeforeAsync failed: {e}", e);
        }
    }

    // When Riot limited requests while loading, loads what's missing once it stops.
    private bool _retryScheduled;

    private async void RetryWhenLimitEnds()
    {
        if (_retryScheduled)
            return;
        _retryScheduled = true;
        var matchId = _statsMatchId;
        try
        {
            var wait = RateLimit.Until - DateTime.UtcNow + TimeSpan.FromSeconds(2);
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait).ConfigureAwait(false);
        }
        finally
        {
            _retryScheduled = false;
        }
        if (matchId != _statsMatchId || _loading)
            return;
        // A refused rank comes with the players, so they're all loaded again (what was loaded
        // comes from memory); anything else loads with the stats.
        if (CurrentPlayers().Any(p => p.RankData?.Refused == true))
            await GetMatchInfoAsync().ConfigureAwait(false);
        else
            UpdateStats();
    }

    // Loads what isn't needed for the first view: each player's latest RR changes, then who
    // queued together when presences don't say (from players' latest matches), then each
    // player's last 5 matches. One match history request per player serves the last two.
    private async void UpdateStats()
    {
        var players = CurrentPlayers();
        if (LiveMatch.Matchid != _statsMatchId)
        {
            _statsMatchId = LiveMatch.Matchid;
            _latestMatches.Clear();
            _shownStats.Clear();
            _playedBefore.Clear();
            BadgeLegend = null;
        }
        foreach (var player in players)
        {
            var puuid = player.PlayerUiData.Puuid;
            SetLatestMatch(player, _latestMatches.GetValueOrDefault(puuid));
            player.RecentStats = _shownStats.GetValueOrDefault(puuid) ?? Titled(RecentStatsData.Loading);
        }

        try
        {
            foreach (var player in players)
                player.MatchHistoryData = await LiveMatch
                    .GetMatchHistoryAsync(player.PlayerUiData.Puuid)
                    .ConfigureAwait(false);

            var matchId = _statsMatchId;
            await Task.WhenAll(
                    players
                        .Where(p => p.LatestMatch is null)
                        .Select(async player =>
                        {
                            var latest = await RecentMatches
                                .GetLatestAsync(player.PlayerUiData.Puuid)
                                .ConfigureAwait(false);
                            if (latest is null || matchId != _statsMatchId)
                                return;
                            _latestMatches[player.PlayerUiData.Puuid] = latest;
                            SetLatestMatch(player, latest);
                        })
                )
                .ConfigureAwait(false);
            if (RecentMatches.InferParties(players))
                LiveMatch.AddPlayerParties(players);
        }
        catch (Exception e)
        {
            Constants.Log.Error("UpdateStats failed: {e}", e);
        }

        await LoadRecentStatsAsync(players).ConfigureAwait(false);
        await UpdatePlayedBeforeAsync(players).ConfigureAwait(false);
        if (LiveMatch.Matchid == _statsMatchId)
            BadgeLegend = PlayerHints.Legend(players);
        if (
            RateLimit.Active
            && players.Any(
                p =>
                    p.RecentStats is not { Complete: true }
                    || p.RankData?.Refused == true
                    || p.MatchHistoryData?.Refused == true
            )
        )
            RetryWhenLimitEnds();
    }

    // In a match Riot sends no level for players who hide theirs; their latest match has it.
    private static void SetLatestMatch(Player player, LatestMatchInfo latest)
    {
        player.LatestMatch = latest;
        if (latest?.Level > 0 && player.AccountLevel == LiveMatch.LevelText(0))
            player.AccountLevel = LiveMatch.LevelText(latest.Level);
    }

    private RecentStatsData Titled(RecentStatsData stats)
    {
        stats.Title = _recentTitle;
        return stats;
    }

    // The last 5 matches of the players that don't have them yet.
    private async Task LoadRecentStatsAsync(List<Player> players)
    {
        if (players.Count == 0)
            return;
        await _recentStatsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var queue = _queueId;
            var matchId = _statsMatchId;
            var yourParty = YourParty(players);
            // Players can be in the list twice over: a refresh may have come in while an
            // earlier load was running, which loaded some of them meanwhile.
            var missing = new List<Player>();
            foreach (var player in players)
            {
                if (_shownStats.TryGetValue(player.PlayerUiData.Puuid, out var shown))
                {
                    player.RecentStats = shown;
                    player.SmurfHint = SmurfHintFor(player, shown, yourParty);
                }
                else
                {
                    player.RecentStats = Titled(RecentStatsData.Loading);
                    missing.Add(player);
                }
            }

            await Task.WhenAll(
                    missing.Select(async player =>
                    {
                        var stats = await RecentMatches
                            .GetAsync(player.PlayerUiData.Puuid, queue)
                            .ConfigureAwait(false);
                        if (matchId != _statsMatchId)
                            return;
                        // The RR changes loaded first; ranked matches show theirs.
                        RecentMatches.AddRr(stats, player.MatchHistoryData?.RrByMatch);
                        player.RecentStats = Titled(stats);
                        player.SmurfHint = SmurfHintFor(player, stats, yourParty);
                        if (stats.Complete)
                            _shownStats[player.PlayerUiData.Puuid] = stats;
                    })
                )
                .ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Constants.Log.Error("LoadRecentStatsAsync failed: {e}", e);
        }
        finally
        {
            _recentStatsLock.Release();
        }
    }

    private void UpdatePercentage(int percentage)
    {
        Overlay.Progress = percentage;
    }
}
