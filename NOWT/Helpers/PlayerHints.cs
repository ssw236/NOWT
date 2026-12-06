using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NOWT.Objects;

namespace NOWT.Helpers;

// Hints worked out from what the cards already show, with no requests of their own: a possible
// smurf, a team's average rank, and which badges to explain. Kept apart from the views so the
// checks can test them.
public static class PlayerHints
{
    // Accounts up to this level count as new.
    public const int NewAccountLevel = 60;

    private const int PlatinumOne = 15;
    private const int IronOne = 3;

    // A possible smurf: a new account (by the level it shows) with at least two strong signs:
    // a high rank or peak, a high K/D or headshot rate in their last 5, or winning most of their
    // ranked games this act. Returns the reasons, or null. Only a guess: some new players are
    // simply good, so the card says so.
    public static string SmurfHint(
        int level,
        int currentTier,
        int peakTier,
        double? kd,
        int? headshotPercent,
        int actWins,
        int actGames
    )
    {
        if (level <= 0 || level > NewAccountLevel)
            return null;

        var signs = new List<string>();
        var best = Math.Max(currentTier, peakTier);
        if (best >= PlatinumOne)
        {
            var name = TitleCase(LiveMatch.RankName(best));
            if (name == "")
                name = "a high rank";
            signs.Add(best > currentTier ? $"peak {name}" : name);
        }
        if (kd >= 1.5)
            signs.Add($"K/D {kd.Value.ToString("0.00", CultureInfo.InvariantCulture)} in their last 5");
        if (headshotPercent >= 30)
            signs.Add($"{headshotPercent}% headshots in their last 5");
        if (actGames >= 10 && actWins * 100 >= 65 * actGames)
            signs.Add($"{(int)Math.Round(100.0 * actWins / actGames)}% of ranked games won this act");

        return signs.Count >= 2
            ? $"Possible smurf (a guess): level {level}, {string.Join(", ", signs)}"
            : null;
    }

    // The average current rank of a team, leaving out unranked players; null if none is ranked.
    public static TeamAverage AverageRank(IEnumerable<int> tiers)
    {
        var all = tiers.ToList();
        var ranked = all.Where(t => t >= IronOne).ToList();
        if (ranked.Count == 0)
            return null;
        var tier = (int)Math.Round(ranked.Average(), MidpointRounding.AwayFromZero);
        var unranked = all.Count - ranked.Count;
        var tooltip =
            $"Average current rank of {ranked.Count} ranked {(ranked.Count == 1 ? "player" : "players")}"
            + (unranked > 0 ? $" ({unranked} unranked left out)" : "");
        return new TeamAverage(tier, TitleCase(LiveMatch.RankName(tier)), LiveMatch.RankImage(tier), tooltip);
    }

    // Which badges show in this match, for the banner above the cards that explains them;
    // null when no player has one.
    public static BadgeLegend Legend(IEnumerable<Player> players)
    {
        var all = players.Where(p => p is not null).ToList();
        bool Met(PlayedBeforeSide side) => all.Any(p => p.PlayedBefore?.Side == side);
        var legend = new BadgeLegend(
            Met(PlayedBeforeSide.WithYou),
            Met(PlayedBeforeSide.AgainstYou),
            Met(PlayedBeforeSide.Unknown),
            all.Any(p => p.SmurfHint is not null)
        );
        return legend.Any ? legend : null;
    }

    // "DIAMOND 2" → "Diamond 2".
    public static string TitleCase(string rank) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase((rank ?? "").ToLowerInvariant());
}

public sealed record TeamAverage(int Tier, string Name, Uri Image, string Tooltip);

// Which of the badges on players' portraits show in this match.
public sealed record BadgeLegend(bool WithYou, bool AgainstYou, bool SideUnknown, bool Smurf)
{
    public bool Any => WithYou || AgainstYou || SideUnknown || Smurf;
}
