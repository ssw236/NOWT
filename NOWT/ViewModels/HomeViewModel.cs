using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FontAwesome6;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NOWT.Helpers;
using NOWT.Objects;
using NOWT.Views;
using static NOWT.Helpers.Login;

namespace NOWT.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    public delegate void EventAction();

    [ObservableProperty]
    private int _countdownTime = 20;

    [ObservableProperty]
    private DispatcherTimer _countTimer;
    private int _cycle = 3;

    [ObservableProperty]
    private List<Player> _playerList;

    [ObservableProperty]
    private string _refreshTime = "-";

    public HomeViewModel()
    {
        _countTimer = new DispatcherTimer();
        _countTimer.Tick += UpdateTimersAsync;
        _countTimer.Interval = new TimeSpan(0, 0, 1);
    }

    public event EventAction GoMatchEvent;

    [RelayCommand]
    private async Task LoadNowAsync()
    {
        CountdownTime = 20;
        await UpdateChecksAsync(true).ConfigureAwait(false);
    }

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
            await UpdateChecksAsync(true).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void StopPassiveLoadAsync()
    {
        _countTimer.Stop();
        RefreshTime = "-";
    }

    private async void UpdateTimersAsync(object sender, EventArgs e)
    {
        RefreshTime = CountdownTime + "s";
        if (CountdownTime == 0)
        {
            CountdownTime = 15;
            await UpdateChecksAsync(false).ConfigureAwait(false);
        }

        CountdownTime--;
    }

    [RelayCommand]
    private async Task UpdateChecksAsync(bool forcePartyUpdate)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            Home.ValorantStatus.Icon = EFontAwesomeIcon.Solid_Question;
            Home.ValorantStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 126, 249));
            Home.AccountStatus.Icon = EFontAwesomeIcon.Solid_Question;
            Home.AccountStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 126, 249));
            Home.MatchStatus.Icon = EFontAwesomeIcon.Solid_Question;
            Home.MatchStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 126, 249));
        });

        if (await Checks.CheckLocalAsync().ConfigureAwait(false))
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                Home.ValorantStatus.Icon = EFontAwesomeIcon.Solid_Check;
                Home.ValorantStatus.Foreground = new SolidColorBrush(Color.FromRgb(50, 226, 178));
            });
            if (await Checks.CheckLoginAsync().ConfigureAwait(false))
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    Home.AccountStatus.Icon = EFontAwesomeIcon.Solid_Check;
                    Home.AccountStatus.Foreground = new SolidColorBrush(
                        Color.FromRgb(50, 226, 178)
                    );
                });
                if (await Checks.CheckMatchAsync().ConfigureAwait(false))
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        Home.MatchStatus.Icon = EFontAwesomeIcon.Solid_Check;
                        Home.MatchStatus.Foreground = new SolidColorBrush(
                            Color.FromRgb(50, 226, 178)
                        );
                    });
                    CountTimer?.Stop();
                    GoMatchEvent?.Invoke();
                }
                else
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        Home.MatchStatus.Icon = EFontAwesomeIcon.Solid_Xmark;
                        Home.MatchStatus.Foreground = new SolidColorBrush(
                            Color.FromRgb(255, 70, 84)
                        );
                    });
                    if (forcePartyUpdate)
                    {
                        _cycle++;
                        await GetPartyPlayerInfoAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        if (_cycle == 0)
                        {
                            await GetPartyPlayerInfoAsync().ConfigureAwait(false);
                            _cycle = 3;
                        }

                        _cycle--;
                    }
                }
            }
            else
            {
                await LocalLoginAsync().ConfigureAwait(false);
                await LocalRegionAsync().ConfigureAwait(false);
                if (await Checks.CheckLoginAsync().ConfigureAwait(false))
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        Home.AccountStatus.Icon = EFontAwesomeIcon.Solid_Check;
                        Home.AccountStatus.Foreground = new SolidColorBrush(
                            Color.FromRgb(50, 226, 178)
                        );
                    });
                    if (await Checks.CheckMatchAsync().ConfigureAwait(false))
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            Home.MatchStatus.Icon = EFontAwesomeIcon.Solid_Check;
                            Home.MatchStatus.Foreground = new SolidColorBrush(
                                Color.FromRgb(50, 226, 178)
                            );
                        });
                        CountTimer?.Stop();
                        GoMatchEvent?.Invoke();
                    }
                    else
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            Home.MatchStatus.Icon = EFontAwesomeIcon.Solid_Xmark;
                            Home.MatchStatus.Foreground = new SolidColorBrush(
                                Color.FromRgb(255, 70, 84)
                            );
                        });
                        if (forcePartyUpdate)
                        {
                            _cycle++;
                            await GetPartyPlayerInfoAsync().ConfigureAwait(false);
                        }
                        else
                        {
                            if (_cycle == 0)
                            {
                                await GetPartyPlayerInfoAsync().ConfigureAwait(false);
                                _cycle = 3;
                            }

                            _cycle--;
                        }
                    }
                }
                else
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        Home.AccountStatus.Icon = EFontAwesomeIcon.Solid_Xmark;
                        Home.AccountStatus.Foreground = new SolidColorBrush(
                            Color.FromRgb(255, 70, 84)
                        );
                        Home.MatchStatus.Icon = EFontAwesomeIcon.Solid_Xmark;
                        Home.MatchStatus.Foreground = new SolidColorBrush(
                            Color.FromRgb(255, 70, 84)
                        );
                    });
                }
            }
        }
        else
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                Home.ValorantStatus.Icon = EFontAwesomeIcon.Solid_Xmark;
                Home.ValorantStatus.Foreground = new SolidColorBrush(Color.FromRgb(255, 70, 84));
                Home.AccountStatus.Icon = EFontAwesomeIcon.Solid_Xmark;
                Home.AccountStatus.Foreground = new SolidColorBrush(Color.FromRgb(255, 70, 84));
                Home.MatchStatus.Icon = EFontAwesomeIcon.Solid_Xmark;
                Home.MatchStatus.Foreground = new SolidColorBrush(Color.FromRgb(255, 70, 84));
            });
        }
    }

    [RelayCommand]
    private async Task GetPartyPlayerInfoAsync()
    {
        try
        {
            LiveMatch newLiveMatch = new();
            if (await newLiveMatch.CheckAndSetPartyIdAsync().ConfigureAwait(false))
            {
                var players = await newLiveMatch.PartyOutputAsync().ConfigureAwait(false);
                // Shown at once with what's loaded already, so the cards don't change size.
                foreach (var player in players)
                    ShowRankedStats(player);
                PlayerList = players;
                _ = LoadRankedStatsAsync(players);
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetPartyPlayerInfoAsync failed: {e}", e);
        }

        GC.Collect();
    }

    // Each party member's last 5 ranked matches, shown on their card as in a match. Kept for a
    // while, since the party is looked up again every 45 seconds (a new lobby after each match
    // loads them again).
    private const string RankedTitle = "LAST 5 RANKED";
    private static readonly TimeSpan RankedStatsAge = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<Guid, (DateTime At, RecentStatsData Stats)> _rankedStats = new();
    private readonly SemaphoreSlim _rankedStatsLock = new(1, 1);

    // Shows the player's matches if they're loaded (even if due to load again), or that they're
    // loading. Returns whether they're to be loaded.
    private bool ShowRankedStats(Player player)
    {
        if (_rankedStats.TryGetValue(Puuid(player), out var shown))
        {
            player.RecentStats = shown.Stats;
            return DateTime.UtcNow - shown.At > RankedStatsAge;
        }
        var loading = RecentStatsData.Loading;
        loading.Title = RankedTitle;
        player.RecentStats = loading;
        return true;
    }

    private async Task LoadRankedStatsAsync(List<Player> players)
    {
        // One load at a time: a refresh that comes in meanwhile waits, then shows what it loaded.
        await _rankedStatsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(
                    players
                        .Where(ShowRankedStats)
                        .Select(async player =>
                        {
                            var puuid = Puuid(player);
                            var stats = await RecentMatches
                                .GetAsync(puuid, "competitive")
                                .ConfigureAwait(false);
                            RecentMatches.AddRr(stats, player.MatchHistoryData?.RrByMatch);
                            stats.Title = RankedTitle;
                            if (stats.Complete)
                                _rankedStats[puuid] = (DateTime.UtcNow, stats);
                            // If they couldn't be loaded again, the ones loaded before stay.
                            else if (_rankedStats.ContainsKey(puuid))
                                return;
                            player.RecentStats = stats;
                        })
                )
                .ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Constants.Log.Error("LoadRankedStatsAsync failed: {e}", e);
        }
        finally
        {
            _rankedStatsLock.Release();
        }
    }

    private static Guid Puuid(Player player) => player.PlayerUiData?.Puuid ?? Guid.Empty;
}
