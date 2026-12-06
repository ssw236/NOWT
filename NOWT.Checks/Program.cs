using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NOWT.Helpers;
using NOWT.Objects;
using NOWT.ViewModels;

namespace NOWT.Checks;

// Checks NOWT before each release, with no Riot connection: which side your team starts on,
// the peak rank, win rate, smurf hint and team averages, whose names and tracker links show,
// the match view's and lobby's layout at three window sizes, and that ranks and RR are asked
// for once a match and wait out a Riot rate limit. Exits with 1 if any check fails,
// which stops the release. The renders go to the folder given as the first argument
// (checks-output if none), for a look by eye.
public static class Program
{
    private static int _failures;

    [STAThread]
    public static int Main(string[] args)
    {
        var output = Path.GetFullPath(args.Length > 0 ? args[0] : "checks-output");
        Directory.CreateDirectory(output);
        Constants.Log = new Serilog.LoggerConfiguration().CreateLogger();
        Constants.LocalAppDataPath = SampleFiles.Create();

        Section("Starting side");
        StartingSide();
        Section("Ranks and hints");
        RanksAndHints();
        Section("Names and trackers");
        NamesAndTrackers();
        Section("Match view layout");
        try
        {
            Layout.Run(output);
        }
        catch (Exception e)
        {
            Check("the match view renders", false, e.ToString());
        }
        Section("Riot rate limit");
        OncePerMatch();
        RateLimitPause();

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "ALL PASSED" : $"{_failures} FAILED");
        return _failures == 0 ? 0 : 1;
    }

    public static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail == "" ? "" : "  (" + detail + ")")}");
        if (!ok)
            _failures++;
    }

    private static void Section(string name)
    {
        Console.WriteLine();
        Console.WriteLine($"== {name}");
    }

    // Game mode paths as Riot sends them (named as valorant-api.com lists them).
    private static string ModePath(string folder, string name) => $"/Game/GameModes/{folder}/{name}.{name}_C";

    private static void StartingSide()
    {
        var swiftplay = ModePath("_Development/Swiftplay_EndOfRoundCredits", "SwiftPlay_GameMode");
        var standard = ModePath("Bomb", "BombGameMode");
        var cases = new (string Team, string Mode, string Queue, string Expected)[]
        {
            ("Red", standard, "competitive", "Attacking"),
            ("Blue", standard, "unrated", "Defending"),
            ("Red", standard, "premier", "Attacking"),
            ("Blue", swiftplay, "swiftplay", "Defending"),
            ("Red", swiftplay, "swiftplay", "Attacking"),
            ("Red", ModePath("SomeNewSwiftplayPath", "Mode"), "swiftplay", "Attacking"),
            ("Red", ModePath("QuickBomb", "QuickBombGameMode"), "spikerush", "Attacking"),
            ("Red", ModePath("OneForAll", "OneForAll_GameMode"), "onefa", "Attacking"),
            ("Blue", ModePath("AROS", "AROS_GameMode"), "", "Defending"),
            ("Red", "", "", "Attacking"),
            ("Red", ModePath("Deathmatch", "DeathmatchGameMode"), "deathmatch", ""),
            ("Blue", ModePath("HURM", "HURM"), "hurm", ""),
            ("Red", ModePath("GunGame", "GunGameTeamsGameMode"), "ggteam", ""),
            ("Red", ModePath("SnowballFight", "SnowballFightGameMode"), "snowball", ""),
            ("Red", ModePath("Skirmish", "SkirmishGameMode"), "", ""),
            ("Red", ModePath("Dodgeball", "Dodgeball_GameMode"), "", ""),
            (null, swiftplay, "swiftplay", ""),
        };
        foreach (var (team, mode, queue, expected) in cases)
        {
            var side = LiveMatch.StartingSide(team, mode, queue);
            var label = mode.Split('/').Last().Split('.')[0];
            Check(
                $"{team ?? "no team"} in {(queue == "" ? "a custom game" : queue)} ({(label == "" ? "no mode" : label)}) is {(expected == "" ? "no side" : expected)}",
                side == expected,
                side == expected ? "" : $"got \"{side}\""
            );
        }
    }

    private static void RanksAndHints()
    {
        var beforeAscendant = Constants.BeforeAscendantSeasons[0];
        Check("unused tiers count as unranked", LiveMatch.ActTier(1, Guid.Empty) == 0);
        Check("Immortal 1 before Ascendant is Immortal 1 today", LiveMatch.ActTier(21, beforeAscendant) == 24);
        Check("Radiant before Ascendant is Radiant today", LiveMatch.ActTier(24, beforeAscendant) == 27);
        Check("ranks since Ascendant stay as they are", LiveMatch.ActTier(21, Guid.NewGuid()) == 21);

        var record = new RankData { ActWins = 33, ActGames = 61 };
        Check("win rate is wins over games", record.WinRate == "54%", record.WinRate);
        Check("win rate tooltip says the record", record.WinRateTooltip == "Ranked this act: 33 wins in 61 games", record.WinRateTooltip);
        Check("no ranked games, no win rate", new RankData().WinRate is null);

        var gold = PlayerHints.AverageRank(new[] { 12, 13, 14, 0 });
        Check("team average leaves out the unranked", gold?.Tier == 13 && gold.Name == "Gold 2", $"{gold?.Tier} {gold?.Name}");
        Check("team average says who was left out", gold?.Tooltip.Contains("1 unranked left out") == true, gold?.Tooltip);
        Check("no ranked players, no average", PlayerHints.AverageRank(new[] { 0, 0 }) is null);
        var high = PlayerHints.AverageRank(new[] { 24, 27 });
        Check("team average rounds to the nearest rank", high?.Tier == 26 && high.Name == "Immortal 3", $"{high?.Tier} {high?.Name}");

        string Hint(int level, int tier, int peak, double? kd, int? hs, int wins = 0, int games = 0) =>
            PlayerHints.SmurfHint(level, tier, peak, kd, hs, wins, games);
        var diamond = Hint(25, 19, 19, 1.8, 20);
        Check(
            "new account at Diamond with a high K/D is a possible smurf",
            diamond is not null && diamond.Contains("level 25") && diamond.Contains("Diamond 2") && diamond.Contains("K/D 1.80"),
            diamond ?? "no hint"
        );
        var peak = Hint(40, 14, 18, 1.2, 20, 14, 20);
        Check(
            "a high peak and most games won count",
            peak is not null && peak.Contains("peak Diamond 1") && peak.Contains("70% of ranked games won"),
            peak ?? "no hint"
        );
        Check("strong aim alone on a new account counts", Hint(40, 10, 10, 1.6, 32) is not null);
        Check("one sign is not enough", Hint(40, 16, 16, 1.0, 20) is null);
        Check("a new account with nothing unusual gets no hint", Hint(25, 12, 12, 1.0, 20) is null);
        Check("an established account gets no hint", Hint(200, 19, 19, 1.8, 35) is null);
        Check("a hidden level gets no hint", Hint(0, 19, 19, 1.8, 35) is null);

        Check("no badges, no badge banner", PlayerHints.Legend(new[] { new Player(), new Player() }) is null);
        var legend = PlayerHints.Legend(
            new[]
            {
                new Player { PlayedBefore = new PlayedBeforeInfo("Played against you", PlayedBeforeSide.AgainstYou) },
                new Player { SmurfHint = "Possible smurf (a guess)" },
                new Player()
            }
        );
        Check(
            "the badge banner lists only the badges in the match",
            legend == new BadgeLegend(WithYou: false, AgainstYou: true, SideUnknown: false, Smurf: true),
            legend?.ToString() ?? "no banner"
        );

        Check("ranked matches are titled RANKED", MatchViewModel.ModeLabel("competitive", "Competitive") == "RANKED");
        Check("other modes use their name", MatchViewModel.ModeLabel("swiftplay", "Swiftplay") == "SWIFTPLAY");
    }

    private static void NamesAndTrackers()
    {
        var link = LiveMatch.TrackerProfile("Player One#NA1")?.AbsoluteUri;
        Check(
            "every named player links to their tracker",
            link == "https://tracker.gg/valorant/profile/riot/Player%20One%23NA1",
            link ?? "no link"
        );
        Check(
            "a name that didn't load gets no link",
            LiveMatch.TrackerProfile(null) is null
                && LiveMatch.TrackerProfile("") is null
                && LiveMatch.TrackerProfile("#") is null
        );

        var you = Guid.NewGuid();
        var yourParty = Guid.NewGuid();
        Constants.Ppuuid = you;
        Player Sample(Guid puuid, Guid party) =>
            new() { PlayerUiData = new PlayerUIData { Puuid = puuid, PartyUuid = party } };
        Check("your own name shows even if you hide it", LiveMatch.ShowsHiddenName(Sample(you, yourParty), yourParty));
        Check(
            "your party's names show even if they hide them",
            LiveMatch.ShowsHiddenName(Sample(Guid.NewGuid(), yourParty), yourParty)
        );
        Check(
            "anyone else who hides their name stays hidden",
            !LiveMatch.ShowsHiddenName(Sample(Guid.NewGuid(), Guid.NewGuid()), yourParty)
                && !LiveMatch.ShowsHiddenName(Sample(Guid.NewGuid(), Guid.Empty), Guid.Empty)
        );
    }

    // Ranks and RR can't change during a match, so they're asked for once a match.
    private static void OncePerMatch()
    {
        var rank = "https://pd.na.a.pvp.net/mmr/v1/players/" + Guid.NewGuid();
        var other = "https://shared.na.a.pvp.net/content-service/v3/content";
        var earlier = new RestSharp.RestResponse(new RestSharp.RestRequest());
        Constants.UrlToBody[rank] = (DateTime.UtcNow - TimeSpan.FromMinutes(5), earlier);
        Constants.UrlToBody[other] = (DateTime.UtcNow, earlier);
        var again = Login
            .DoCachedRequestAsync(RestSharp.Method.Get, rank, false, maxAge: Login.PlayerDataAge)
            .GetAwaiter()
            .GetResult();
        Check("a rank loaded 5 minutes ago isn't asked for again in the same match", ReferenceEquals(again, earlier));
        Login.ForgetPlayerData();
        Check(
            "ranks and RR are asked for again once the match ends",
            !Constants.UrlToBody.ContainsKey(rank) && Constants.UrlToBody.ContainsKey(other)
        );
        Constants.UrlToBody.TryRemove(other, out _);
    }

    private static void RateLimitPause()
    {
        var mmr = "https://pd.na.a.pvp.net/mmr/v1/players/00000000-0000-0000-0000-000000000000";
        Check("nothing is held before Riot limits requests", !RateLimit.Holds(mmr));
        var limited = new RestSharp.RestResponse(new RestSharp.RestRequest())
        {
            StatusCode = System.Net.HttpStatusCode.TooManyRequests
        };
        Check("Riot's refusal is noted", RateLimit.Note(limited));
        Check("rank and RR requests wait out the pause", RateLimit.Holds(mmr));
        Check(
            "match history requests wait out the pause",
            RateLimit.Holds("https://pd.na.a.pvp.net/match-history/v1/history/x")
        );
        Check(
            "match and agent select lookups keep going",
            !RateLimit.Holds("https://glz-na-1.na.a.pvp.net/core-game/v1/players/x")
                && !RateLimit.Holds("https://127.0.0.1:1234/chat/v4/presences")
        );
        Constants.Region = "na";
        Constants.AccessToken = Constants.EntitlementToken = Constants.Version = "sample";
        var history = LiveMatch.GetMatchHistoryAsync(Guid.NewGuid()).GetAwaiter().GetResult();
        Check("RR history Riot refuses loads again once the pause ends", history.Refused);
        var held = RateLimit.Held(new RestSharp.RestRequest());
        Check(
            "a held request reads as Riot's refusal",
            !held.IsSuccessful && held.StatusCode == System.Net.HttpStatusCode.TooManyRequests
        );
        Check("the pause lasts a minute when Riot doesn't say", RateLimit.SecondsLeft is > 55 and <= 60, $"{RateLimit.SecondsLeft}s");
    }
}
