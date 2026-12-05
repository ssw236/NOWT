using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NOWT.Checks;

// Stand-ins for the files NOWT downloads from valorant-api.com (rank names, rank and agent
// pictures), so the checks run anywhere: plain shapes in the right sizes and colours.
public static class SampleFiles
{
    public const int Agents = 10;

    // Returns the folder to use as NOWT's app data folder.
    public static string Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "nowt-checks");
        var valApi = Path.Combine(root, "ValAPI");
        Directory.CreateDirectory(Path.Combine(valApi, "ranksimg"));
        Directory.CreateDirectory(Path.Combine(valApi, "agentsimg"));

        var names = new Dictionary<int, string> { [0] = "UNRANKED", [1] = "Unused1", [2] = "Unused2" };
        string[] groups = { "IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "DIAMOND", "ASCENDANT", "IMMORTAL" };
        for (var i = 0; i < groups.Length; i++)
            for (var level = 1; level <= 3; level++)
                names[3 + i * 3 + level - 1] = $"{groups[i]} {level}";
        names[27] = "RADIANT";
        File.WriteAllText(Path.Combine(valApi, "competitivetiers.json"), JsonSerializer.Serialize(names));

        string[] colours = { "#5A5A5A", "#8C6B4F", "#A8B4B8", "#E6C15A", "#3FB2B5", "#C97BE8", "#2FAE6B", "#C94A5E", "#F7E9A0" };
        foreach (var tier in names.Keys)
        {
            var colour = tier < 3 ? "#7F7F7F" : colours[Math.Min((tier - 3) / 3 + 1, colours.Length - 1)];
            Save(Diamond(colour), Path.Combine(valApi, "ranksimg", $"{tier}.png"));
        }

        for (var i = 0; i < Agents; i++)
            Save(Portrait(i), AgentImagePath(root, i));

        Save(RoundedBar(), Path.Combine(root, "gun.png"));
        return root;
    }

    public static string AgentImagePath(string root, int i) =>
        Path.Combine(root, "ValAPI", "agentsimg", $"{AgentId(i)}.png");

    public static Guid AgentId(int i) => new($"00000000-0000-0000-0000-{i + 1:000000000000}");

    private static DrawingVisual Diamond(string colour)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        var brush = (Brush)new BrushConverter().ConvertFromString(colour);
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(64, 8), true, true);
            g.PolyLineTo(new[] { new Point(120, 64), new Point(64, 120), new Point(8, 64) }, true, true);
        }
        dc.DrawGeometry(brush, new Pen(Brushes.White, 6), shape);
        return visual;
    }

    private static DrawingVisual Portrait(int i)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        var hue = (byte)(40 + i * 20);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(hue, 90, (byte)(200 - i * 10))), null, new Rect(0, 0, 128, 128), 14, 14);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), null, new Point(64, 52), 26, 30);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), null, new Rect(24, 88, 80, 40), 20, 20);
        return visual;
    }

    private static DrawingVisual RoundedBar()
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        dc.DrawRoundedRectangle(Brushes.Gray, null, new Rect(0, 0, 256, 72), 8, 8);
        return visual;
    }

    private static void Save(DrawingVisual visual, string path)
    {
        var bounds = visual.ContentBounds;
        var width = (int)Math.Ceiling(Math.Max(bounds.Right, 1));
        var height = (int)Math.Ceiling(Math.Max(bounds.Bottom, 1));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
