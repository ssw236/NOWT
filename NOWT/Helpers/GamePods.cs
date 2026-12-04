using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NOWT.Helpers;

// Turns a match's GamePodID into the server's location. valorant-api.com no longer serves the
// game's own server names, but the pod ID ends with the location, for example
// "aresriot.aws-chi2-prod.na-gp-chicago-2" or "aresriot.aws-rclusterprod-mes1-1.eu-gp-bahrain-awsedge-1".
public static class GamePods
{
    // Locations that are written as one word in the pod ID.
    private static readonly Dictionary<string, string> Names =
        new(StringComparer.OrdinalIgnoreCase)
        {
            { "saopaulo", "São Paulo" },
            { "hongkong", "Hong Kong" },
            { "mexicocity", "Mexico City" },
            { "norcal", "N. California" },
            { "capetown", "Cape Town" },
            { "telaviv", "Tel Aviv" },
            { "buenosaires", "Buenos Aires" },
            { "losangeles", "Los Angeles" },
            { "newyork", "New York" },
            { "kualalumpur", "Kuala Lumpur" },
        };

    // Hosting details that can follow the location.
    private static readonly HashSet<string> NotPartOfName =
        new(StringComparer.OrdinalIgnoreCase) { "awsedge", "edge", "aws", "gcp", "azure" };

    public static string DisplayName(string podId)
    {
        if (string.IsNullOrWhiteSpace(podId))
            return "";

        var last = podId[(podId.LastIndexOf('.') + 1)..];
        var marker = last.IndexOf("-gp-", StringComparison.OrdinalIgnoreCase);
        var location = marker >= 0 ? last[(marker + 4)..] : last;

        var words = location
            .Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.All(char.IsDigit) && !NotPartOfName.Contains(word))
            .ToList();
        if (words.Count == 0)
            return "";

        if (Names.TryGetValue(string.Concat(words), out var name))
            return name;

        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
            string.Join(" ", words).ToLowerInvariant()
        );
    }
}
