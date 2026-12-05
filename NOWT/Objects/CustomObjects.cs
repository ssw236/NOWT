using System;
using System.Collections.Generic;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NOWT.Objects;

[INotifyPropertyChanged]
public partial class IgnData
{
    [ObservableProperty]
    private Visibility _trackerDisabled;

    [ObservableProperty]
    private Visibility _trackerEnabled;

    [ObservableProperty]
    private Uri _trackerUri;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlainName))]
    private string _username;

    // The name without the tracker.gg link marker, for places that can't be clicked.
    public string PlainName => Username?.Replace(" 🔗", "");
}

[INotifyPropertyChanged]
public partial class IdentityData
{
    [ObservableProperty]
    private Uri _image;

    [ObservableProperty]
    private string _name;
}

[INotifyPropertyChanged]
public partial class PlayerUIData
{
    [ObservableProperty]
    private string _backgroundColour;

    [ObservableProperty]
    private string _partyColour;

    [ObservableProperty]
    private Guid _partyUuid;

    [ObservableProperty]
    private Guid _Puuid;
}

[INotifyPropertyChanged]
public partial class SeasonData
{
    [ObservableProperty]
    private Guid _currentSeason;

    [ObservableProperty]
    private Guid _previouspreviouspreviousSeason;

    [ObservableProperty]
    private Guid _previouspreviousSeason;

    [ObservableProperty]
    private Guid _previousSeason;
}

[INotifyPropertyChanged]
public partial class SkinData
{
    [ObservableProperty]
    private Uri _banditImage;

    [ObservableProperty]
    private string _banditName;

    [ObservableProperty]
    private Uri _wardenImage;

    [ObservableProperty]
    private string _wardenName;

    [ObservableProperty]
    private Uri _aresImage;

    [ObservableProperty]
    private string _aresName;

    [ObservableProperty]
    private Uri _buckyImage;

    [ObservableProperty]
    private string _buckyName;

    [ObservableProperty]
    private Uri _bulldogImage;

    [ObservableProperty]
    private string _bulldogName;

    [ObservableProperty]
    private Uri _cardImage;

    [ObservableProperty]
    private string _cardName;

    [ObservableProperty]
    private Uri _classicImage;

    [ObservableProperty]
    private string _classicName;

    [ObservableProperty]
    private Uri _frenzyImage;

    [ObservableProperty]
    private string _frenzyName;

    [ObservableProperty]
    private Uri _ghostImage;

    [ObservableProperty]
    private string _ghostName;

    [ObservableProperty]
    private Uri _guardianImage;

    [ObservableProperty]
    private string _guardianName;

    [ObservableProperty]
    private Uri _judgeImage;

    [ObservableProperty]
    private string _judgeName;

    [ObservableProperty]
    private Uri _largeCardImage;

    [ObservableProperty]
    private Uri _marshalImage;

    [ObservableProperty]
    private string _marshalName;

    [ObservableProperty]
    private Uri _outlawImage;

    [ObservableProperty]
    private string _outlawName;

    [ObservableProperty]
    private Uri _meleeImage;

    [ObservableProperty]
    private string _meleeName;

    [ObservableProperty]
    private Uri _odinImage;

    [ObservableProperty]
    private string _odinName;

    [ObservableProperty]
    private Uri _operatorImage;

    [ObservableProperty]
    private string _operatorName;

    [ObservableProperty]
    private Uri _phantomImage;

    [ObservableProperty]
    private string _phantomName;

    [ObservableProperty]
    private Uri _sheriffImage;

    [ObservableProperty]
    private string _sheriffName;

    [ObservableProperty]
    private Uri _shortyImage;

    [ObservableProperty]
    private string _shortyName;

    [ObservableProperty]
    private Uri _spectreImage;

    [ObservableProperty]
    private string _spectreName;

    [ObservableProperty]
    private Uri _spray1Image;

    [ObservableProperty]
    private string _spray1Name;

    [ObservableProperty]
    private Uri _spray2Image;

    [ObservableProperty]
    private string _spray2Name;

    [ObservableProperty]
    private Uri _spray3Image;

    [ObservableProperty]
    private string _spray3Name;

    [ObservableProperty]
    private Uri _spray4Image;

    [ObservableProperty]
    private string _spray4Name;

    [ObservableProperty]
    private Uri _stingerImage;

    [ObservableProperty]
    private string _stingerName;

    [ObservableProperty]
    private Uri _vandalImage;

    [ObservableProperty]
    private string _vandalName;
}

[INotifyPropertyChanged]
public partial class RankData
{
    [ObservableProperty]
    private int _maxRr = 100;

    [ObservableProperty]
    private Uri[] _rankImages;

    [ObservableProperty]
    private string[] _rankNames;
}

[INotifyPropertyChanged]
public partial class MatchHistoryData
{
    [ObservableProperty]
    private int[] _previousGames;

    [ObservableProperty]
    private string[] _previousGameColours;

    [ObservableProperty]
    private int _rankProgress;

    // RR gained or lost in each recent ranked match, by match ID.
    public Dictionary<string, int> RrByMatch { get; } = new();
}

public class ValMap
{
    public string Name { get; set; }
    public Guid UUID { get; set; }
}

public class ValCard
{
    public string Name { get; set; } = "Undefined";
    public Uri Image { get; set; } =
        new Uri(
            "https://media.valorant-api.com/sprays/472693f9-4d87-416b-9def-3fbe2d310cc0/displayicon.png"
        );
    public Uri FullImage { get; set; } =
        new Uri(
            "https://media.valorant-api.com/sprays/472693f9-4d87-416b-9def-3fbe2d310cc0/displayicon.png"
        );
}

public class ValNameImage
{
    public string Name { get; set; } = "Undefined";
    public Uri Image { get; set; } =
        new Uri(
            "https://media.valorant-api.com/sprays/472693f9-4d87-416b-9def-3fbe2d310cc0/displayicon.png"
        );
}

[INotifyPropertyChanged]
public partial class MatchDetails
{
    [ObservableProperty]
    private string _gameMode;

    [ObservableProperty]
    private Uri _gameModeImage;

    [ObservableProperty]
    private string _map;

    [ObservableProperty]
    private Uri _mapImage;

    // Where the match is hosted with your ping to it, e.g. "Chicago (69ms)", and its GamePodID.
    [ObservableProperty]
    private string _server;

    [ObservableProperty]
    private string _serverPod;

    // "Attacking" or "Defending" during agent select (the side your team starts on), else empty.
    [ObservableProperty]
    private string _side;
}

[INotifyPropertyChanged]
public partial class Player
{
    [ObservableProperty]
    private string _accountLevel;

    [ObservableProperty]
    private Visibility _active = Visibility.Collapsed;

    [ObservableProperty]
    private IdentityData _identityData;

    [ObservableProperty]
    private IgnData _ignData;

    [ObservableProperty]
    private MatchHistoryData _matchHistoryData;

    [ObservableProperty]
    private PlayerUIData _playerUiData;

    [ObservableProperty]
    private RankData _rankData;

    [ObservableProperty]
    private SkinData _skinData;

    [ObservableProperty]
    private string _teamId;

    // The player's last 5 matches in the mode being played, shown in their card. Loaded after the rest.
    [ObservableProperty]
    private RecentStatsData _recentStats;

    // The player's latest finished match: tells who queued together when presences don't, and
    // their level when they hide it in game.
    public LatestMatchInfo LatestMatch { get; set; }
}

// MatchId is null when the player has no matches. Level is their account level in that match.
public sealed record LatestMatchInfo(string MatchId, Guid PartyId, DateTimeOffset Start, int Level);

// One of a player's recent matches, as their card shows it.
public class RecentMatch
{
    public string MatchId { get; init; }
    public System.Windows.Media.ImageSource AgentImage { get; init; } // shared and already decoded

    // RR gained or lost, e.g. "+21" or "-14", for ranked matches; null otherwise. Set before shown.
    public string Rr { get; set; }

    public string Kda { get; init; } // "13/5/3"
    public string ResultColour { get; init; } // green for a win, red for a loss, grey otherwise
    public string Tooltip { get; init; }
}

// A player's last few matches and their totals. Replaced as a whole when it changes.
public class RecentStatsData
{
    public List<RecentMatch> Matches { get; init; } = new();
    public string Kd { get; init; } = "-";
    public string Acs { get; init; } = "-";
    public string Headshots { get; init; } = "-";
    public string Record { get; init; } = "";

    // "Loading…", "No matches in this mode" or "Couldn't load matches"; empty once loaded.
    public string Status { get; init; } = "";

    // Shown above them, e.g. "LAST 5 RANKED". Set before it is shown.
    public string Title { get; set; } = "";

    // Loaded (matches or none), as opposed to loading or failed.
    public bool Complete { get; init; }

    public static RecentStatsData Loading => new() { Status = "Loading…" };
    public static RecentStatsData Failed => new() { Status = "Couldn't load matches" };
}

[INotifyPropertyChanged]
public partial class LoadingOverlay
{
    [ObservableProperty]
    private string _content;

    [ObservableProperty]
    private string _header;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private int _progress;
}
