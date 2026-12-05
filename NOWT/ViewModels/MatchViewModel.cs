using System;
using System.Collections.Generic;
using System.Linq;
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

                if (newLiveMatch.Status != "PREGAME")
                {
                    _resettime = 120;
                    CountdownTime = 120;
                }

                if (newLiveMatch.QueueId == "deathmatch" || AllPlayers.Count > 10)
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

                if (newLiveMatch.MatchInfo != null)
                    Match = newLiveMatch.MatchInfo;

                UpdateStats();

                Overlay.IsBusy = false;
            }
            else
            {
                CountTimer?.Stop();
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

    private async void UpdateStats()
    {
        // List<Task> tasks = new();
        var AllPlayers = LeftPlayerList.Concat(RightPlayerList).ToList();
        foreach (var player in AllPlayers)
        {
            if (player.PlayerUiData is null)
                continue;
            // var t1 = LiveMatch.GetMatchHistoryAsync(player.PlayerUiData.Puuid);
            // player.MatchHistoryData = t1.Result;
            player.MatchHistoryData = await LiveMatch
                .GetMatchHistoryAsync(player.PlayerUiData.Puuid)
                .ConfigureAwait(false);
        }
    }

    private void UpdatePercentage(int percentage)
    {
        Overlay.Progress = percentage;
    }
}
