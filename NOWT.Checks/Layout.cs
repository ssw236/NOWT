using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NOWT.Controls;
using NOWT.Helpers;
using NOWT.Objects;
using NOWT.ViewModels;

namespace NOWT.Checks;

// Renders the match view with sample players and checks its layout. In each card: the name,
// last 5 matches, rank and previous ranks sit side by side without running into each other,
// stay readable and fit in the card, and the badges and the last 5's title fit. Each team's
// average rank shows above its own cards. In the top bar: the side shows, and the rate limit
// notice stays clear of the mode and server.
public static class Layout
{
    private enum Variant
    {
        InMatch,
        AgentSelect,
        LongModeName
    }

    private const double Slack = 0.5;

    public static void Run(string output)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadAppResources(app);
        foreach (var (width, height) in new[] { (1200, 650), (1536, 754), (1920, 1030) })
            Render(output, $"match-{width}x{height}", width, height, Variant.InMatch);
        Render(output, "agent-select-1200x650", 1200, 650, Variant.AgentSelect);
        Render(output, "long-mode-name-1200x650", 1200, 650, Variant.LongModeName);
    }

    // The styles and fonts the views use, from NOWT's App.xaml in the repository.
    private static void LoadAppResources(Application app)
    {
        var path =
            FindAppXaml()
            ?? throw new FileNotFoundException("NOWT/App.xaml not found above " + AppContext.BaseDirectory);
        var xaml = File.ReadAllText(path);
        const string open = "<Application.Resources>";
        var start = xaml.IndexOf(open, StringComparison.Ordinal) + open.Length;
        var end = xaml.IndexOf("</Application.Resources>", StringComparison.Ordinal);
        var context = new ParserContext { BaseUri = new Uri("pack://application:,,,/NOWT;component/") };
        app.Resources = (ResourceDictionary)XamlReader.Parse(
            "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                + "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">"
                + xaml[start..end]
                + "</ResourceDictionary>",
            context
        );
    }

    private static string FindAppXaml()
    {
        foreach (var from in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var dir = new DirectoryInfo(from); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "NOWT", "App.xaml");
                if (File.Exists(candidate))
                    return candidate;
            }
        return null;
    }

    private static void Render(string output, string name, int width, int height, Variant variant)
    {
        var view = new Views.Match { DataContext = SampleMatch(variant) };
        var host = new Grid { Background = Brush("#2E3349"), Width = width, Height = height };
        host.Children.Add(view);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        view.Opacity = 1; // the view fades in when shown, which doesn't happen off screen
        host.UpdateLayout();

        CheckCards(name, view, variant == Variant.AgentSelect ? 5 : 10);
        CheckTopBar(name, view, variant);

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, name + ".png"));
        encoder.Save(file);
    }

    private static void CheckCards(string name, FrameworkElement view, int expected)
    {
        var cards = Descendants(view).OfType<PlayerControl>().ToList();
        Program.Check(
            $"{name}: all {expected} cards show",
            cards.Count == expected && cards.All(c => c.ActualHeight > 0),
            $"{cards.Count} found"
        );

        var problems = new List<string>();
        foreach (var card in cards)
        {
            var who = card.PlayerCell?.IgnData?.Username ?? "?";
            var grid = Descendants(card).OfType<Grid>().FirstOrDefault(g => g.Margin == new Thickness(15));
            if (grid is null)
            {
                problems.Add($"{who}: card layout not found");
                continue;
            }
            T Part<T>(int column, int row = -1, int rowSpan = -1)
                where T : FrameworkElement =>
                grid.Children
                    .OfType<T>()
                    .FirstOrDefault(
                        c =>
                            Grid.GetColumn(c) == column
                            && (row < 0 || Grid.GetRow(c) == row)
                            && (rowSpan < 0 || Grid.GetRowSpan(c) == rowSpan)
                    );
            var nameBox = Part<Viewbox>(1, 0);
            var last5 = Part<Viewbox>(2);
            var rank = Part<Border>(3, rowSpan: 3);
            var strip = Part<UniformGrid>(4);
            var badges = Part<StackPanel>(0, 0);
            if (nameBox is null || last5 is null || rank is null || strip is null || badges is null)
            {
                problems.Add($"{who}: a part of the card is missing");
                continue;
            }

            Rect Bounds(FrameworkElement e) =>
                e.TransformToAncestor(card).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            var n = Bounds(nameBox);
            var l = Bounds(last5);
            var r = Bounds(rank);
            var s = Bounds(strip);
            var b = Bounds(badges);

            if (n.Height < 18)
                problems.Add($"{who}: name only {n.Height:0}px tall");
            if (l.Height < 45)
                problems.Add($"{who}: last 5 matches only {l.Height:0}px tall");
            if (n.Right > l.Left + Slack)
                problems.Add($"{who}: name runs into the last 5 matches");
            if (l.Right > r.Left + Slack)
                problems.Add($"{who}: last 5 matches run into the rank");
            if (r.Width < 30)
                problems.Add($"{who}: rank only {r.Width:0}px wide");
            if (r.Right > s.Left + Slack)
                problems.Add($"{who}: rank runs into the previous ranks");
            if (s.Width < 1)
                problems.Add($"{who}: previous ranks missing");
            if (s.Right > card.ActualWidth + Slack)
                problems.Add($"{who}: previous ranks run off the card");
            if (b.Width > 0 && (b.Right > n.Left + Slack || b.Top < 0))
                problems.Add($"{who}: badges run into the name or off the card");

            var titleRow = Descendants(last5).OfType<DockPanel>().FirstOrDefault();
            var title = titleRow?.Children.OfType<TextBlock>().LastOrDefault();
            var peakAndWinRate = titleRow?.Children.OfType<StackPanel>().FirstOrDefault();
            if (title is null || peakAndWinRate is null)
                problems.Add($"{who}: title row missing");
            else
            {
                if (NaturalWidth(title) > title.ActualWidth + Slack)
                    problems.Add($"{who}: title \"{title.Text}\" is cut off");
                if (card.PlayerCell.RankData?.PeakImage is not null && peakAndWinRate.ActualWidth < 1)
                    problems.Add($"{who}: peak rank and win rate missing");
            }
        }
        Program.Check(
            $"{name}: every card's parts fit side by side and stay readable",
            problems.Count == 0,
            string.Join("; ", problems.Take(4)) + (problems.Count > 4 ? $"; and {problems.Count - 4} more" : "")
        );
    }

    private static void CheckTopBar(string name, FrameworkElement view, Variant variant)
    {
        Rect Bounds(FrameworkElement e) =>
            e.TransformToAncestor(view).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        var cards = Descendants(view).OfType<PlayerControl>().Where(c => c.ActualHeight > 0).ToList();

        // Each team's average rank sits above its own cards.
        void Header(string side, string element, bool expected)
        {
            var header = (FrameworkElement)view.FindName(element);
            var h = header is null ? Rect.Empty : Bounds(header);
            if (!expected)
            {
                Program.Check($"{name}: no {side} team average without a {side} team", header is not null && h.Width < 1);
                return;
            }
            var below = cards.Select(Bounds).Where(c => c.Left < h.Right && c.Right > h.Left).ToList();
            Program.Check(
                $"{name}: {side} team average shows above its cards, readable",
                header is not null && h.Width > 0 && h.Height >= 18 && below.Count > 0 && below.All(c => c.Top >= h.Bottom - Slack),
                header is null ? "not found" : $"{h.Width:0}x{h.Height:0}px, {below.Count} cards below"
            );
        }
        Header("left", "LeftAverageHeader", true);
        Header("right", "RightAverageHeader", variant != Variant.AgentSelect);

        // The banner explaining the badges sits between the averages, above the cards, and lists
        // only the badges in this match.
        var banner = (FrameworkElement)view.FindName("BadgeBanner");
        var content = banner is null ? null : Descendants(banner).OfType<Viewbox>().FirstOrDefault()?.Child as FrameworkElement;
        if (content is null)
            Program.Check($"{name}: the badge banner shows", false, "not found");
        else
        {
            var b = Bounds(content);
            var scale = content.ActualHeight > 0 ? b.Height / content.ActualHeight : 0;
            var clear =
                new[] { "LeftAverageHeader", "RightAverageHeader" }
                    .Select(n => (FrameworkElement)view.FindName(n))
                    .Where(h => h is { ActualWidth: > 0 })
                    .All(h => !Bounds(h).IntersectsWith(b))
                && cards.All(c => Bounds(c).Top >= b.Bottom - Slack);
            Program.Check(
                $"{name}: the badge banner shows between the averages, readable",
                b.Width > 0 && scale >= 0.75 && clear,
                $"shown at {scale:P0}{(clear ? "" : ", runs into an average or the cards")}"
            );
            var labels = Descendants(content).OfType<TextBlock>().Where(t => t.ActualWidth > 0).Select(t => t.Text).ToList();
            var expected = new[] { "On your team before", "Against you before", "Possible smurf (a guess)", "Hover a badge for details" }
                .Where(l => variant != Variant.AgentSelect || l != "Against you before");
            Program.Check(
                $"{name}: the badge banner lists only this match's badges",
                labels.SequenceEqual(expected),
                string.Join(", ", labels)
            );
        }

        // The side, mode and server shrink to fit rather than being cut off.
        var modeAndServer = (Viewbox)view.FindName("ModeAndServer");
        var group = (FrameworkElement)modeAndServer?.Child;
        if (group is null)
            Program.Check($"{name}: the side, mode and server fit in the top bar", false, "not found");
        else
        {
            var g = Bounds(group);
            var box = Bounds((FrameworkElement)modeAndServer.Parent);
            var scale = group.ActualHeight > 0 ? g.Height / group.ActualHeight : 0;
            Program.Check(
                $"{name}: the side, mode and server fit in the top bar, readable",
                g.Width > 0 && g.Left >= box.Left - Slack && g.Right <= box.Right + Slack && scale >= 0.6,
                $"shown at {scale:P0}"
            );
        }

        var texts = Descendants(view).OfType<TextBlock>().ToList();
        if (variant == Variant.AgentSelect)
        {
            var side = texts.FirstOrDefault(t => t.Text == "Defending");
            Program.Check($"{name}: your starting side shows", side is not null && side.ActualWidth > 0);
        }
        if (variant == Variant.InMatch)
        {
            var notice = texts.FirstOrDefault(t => t.Text?.StartsWith("Riot rate limit", StringComparison.Ordinal) == true);
            var modeText = texts.FirstOrDefault(t => t.Text == "Competitive");
            var mode = modeText is null ? null : Ancestors(modeText).OfType<Border>().FirstOrDefault();
            Program.Check(
                $"{name}: the rate limit notice shows, clear of the mode and server",
                notice is not null && notice.ActualWidth > 0 && mode is not null && Bounds(notice).Right <= Bounds(mode).Left + Slack
            );
            var refreshing = texts.FirstOrDefault(t => t.Text == "Refreshing In:");
            Program.Check(
                $"{name}: the refresh countdown makes way for the notice",
                refreshing is null || refreshing.ActualWidth < 1
            );
        }
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject e)
    {
        for (var parent = VisualTreeHelper.GetParent(e); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            yield return parent;
    }

    private static MatchViewModel SampleMatch(Variant variant)
    {
        var root = Constants.LocalAppDataPath;
        var gun = new Uri(Path.Combine(root, "gun.png"));
        var title = variant switch
        {
            Variant.AgentSelect => "LAST 5 SWIFTPLAY",
            Variant.LongModeName => "LAST 5 TEAM DEATHMATCH",
            _ => "LAST 5 RANKED"
        };
        int[] tiers = { 14, 19, 0, 16, 22, 12, 21, 17, 9, 27 };
        int[] levels = { 120, 25, 301, 87, 456, 33, 210, 18, 64, 512 };
        string[] parties =
        {
            "Red", "Red", "Transparent", "Transparent", "Transparent",
            "DarkOrange", "DarkOrange", "Transparent", "Transparent", "Transparent"
        };

        var players = new List<Player>();
        for (var i = 0; i < 10; i++)
        {
            var tier = tiers[i];
            var previous = new[] { tier, Math.Max(0, tier - 1), Math.Max(0, tier - 3), 0 };
            var peak = tier == 0 ? 0 : Math.Min(27, tier + i % 3);
            var rank = new RankData
            {
                RankImages = previous.Select(LiveMatch.RankImage).ToArray(),
                RankNames = previous.Select(LiveMatch.RankName).ToArray(),
                Tiers = previous,
                PeakTier = peak,
                PeakImage = peak > 0 ? LiveMatch.RankImage(peak) : null,
                PeakName = peak > 0 ? LiveMatch.RankName(peak) : null,
                ActWins = tier == 0 ? 0 : 10 + i,
                ActGames = tier == 0 ? 0 : 22 + i
            };

            var matches = Enumerable
                .Range(0, 5)
                .Select(m =>
                {
                    var won = (i + m) % 3 != 0;
                    return new RecentMatch
                    {
                        MatchId = $"sample-{i}-{m}",
                        AgentImage = AgentIcon(root, (i + m * 3) % SampleFiles.Agents),
                        Kda = $"{8 + (i * 7 + m * 5) % 19}/{6 + (i + m * 3) % 13}/{(i * 3 + m) % 11}",
                        ResultColour = won ? "#32e2b2" : "#ff4654",
                        Tooltip = "Haven · Win 13-9",
                        Rr = variant == Variant.InMatch ? (won ? "+18" : "-15") : null
                    };
                })
                .ToList();
            var stats =
                i == 9
                    ? RecentStatsData.Loading
                    : new RecentStatsData
                    {
                        Matches = matches,
                        Kd = "1.24",
                        Acs = "231",
                        Headshots = "24%",
                        Record = "3W 2L",
                        Complete = true
                    };
            stats.Title = title;

            players.Add(
                new Player
                {
                    Active = Visibility.Visible,
                    IdentityData = new IdentityData
                    {
                        Image = new Uri(SampleFiles.AgentImagePath(root, i)),
                        Name = $"Agent {i + 1}"
                    },
                    IgnData = new IgnData
                    {
                        Username = i switch
                        {
                            2 => "AVeryLongPlayerName#0001",
                            4 => "----",
                            _ => $"Player {i + 1}#TAG"
                        },
                        TrackerDisabled = Visibility.Visible,
                        TrackerEnabled = Visibility.Collapsed
                    },
                    AccountLevel = levels[i].ToString(CultureInfo.InvariantCulture),
                    PlayerUiData = new PlayerUIData
                    {
                        BackgroundColour = i == 0 ? "#181E34" : "#252A40",
                        PartyColour = parties[i],
                        Puuid = Guid.NewGuid()
                    },
                    RankData = rank,
                    MatchHistoryData = new MatchHistoryData { RankProgress = 20 + 7 * i },
                    SkinData = new SkinData { VandalImage = gun, PhantomImage = gun },
                    TeamId = i < 5 ? "Blue" : "Red",
                    RecentStats = stats,
                    PlayedBefore = i switch
                    {
                        3 => new PlayedBeforeInfo("On your team in your last match (Agent 4 9/12/4) · you lost", PlayedBeforeSide.WithYou),
                        6 => new PlayedBeforeInfo("Played against you 2 matches ago (Agent 7 14/3/1) · you won", PlayedBeforeSide.AgainstYou),
                        _ => null
                    },
                    SmurfHint = i is 1 or 6
                        ? "Possible smurf (a guess): level 25, Diamond 2, K/D 1.80 in their last 5"
                        : null
                }
            );
        }

        var left = players.Take(5).ToList();
        var right = variant == Variant.AgentSelect ? new List<Player>() : players.Skip(5).ToList();
        return new MatchViewModel
        {
            LeftPlayerList = left,
            RightPlayerList = right,
            LeftAverage = PlayerHints.AverageRank(left.Select(p => p.RankData.Tiers[0])),
            RightAverage = PlayerHints.AverageRank(right.Select(p => p.RankData.Tiers[0])),
            BadgeLegend = PlayerHints.Legend(left.Concat(right)),
            Match = new MatchDetails
            {
                GameMode = variant switch
                {
                    Variant.AgentSelect => "Swiftplay",
                    Variant.LongModeName => "Team Deathmatch",
                    _ => "Competitive"
                },
                Map = "Haven",
                Server = "Frankfurt (120ms)",
                ServerPod = "sample",
                Side = variant == Variant.AgentSelect ? "Defending" : ""
            },
            RefreshTime = "90s",
            RateLimitNotice = variant == Variant.InMatch ? "Riot rate limit: retrying in 42s" : null
        };
    }

    private static ImageSource AgentIcon(string root, int i)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(SampleFiles.AgentImagePath(root, i));
        image.DecodePixelWidth = 96;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static double NaturalWidth(TextBlock text) =>
        new FormattedText(
            text.Text ?? "",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(text).PixelsPerDip
        ).WidthIncludingTrailingWhitespace;

    private static Brush Brush(string colour) => (Brush)new BrushConverter().ConvertFromString(colour);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
