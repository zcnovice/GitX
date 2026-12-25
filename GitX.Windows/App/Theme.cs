using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace GitX.Desktop;

internal static class GitXPalette
{
    public static readonly (Color Start, Color End)[] AccentPairs =
    [
        (Color.FromArgb(255, 0xF0, 0x6A, 0x4E), Color.FromArgb(255, 0xD9, 0x4E, 0x3B)),
        (Color.FromArgb(255, 0x4A, 0x8E, 0xF7), Color.FromArgb(255, 0x2F, 0x66, 0xE8)),
        (Color.FromArgb(255, 0xF2, 0x9F, 0x3D), Color.FromArgb(255, 0xDC, 0x6B, 0x28)),
        (Color.FromArgb(255, 0x39, 0xB8, 0x7A), Color.FromArgb(255, 0x1E, 0x8E, 0x62)),
        (Color.FromArgb(255, 0x32, 0xB5, 0xAD), Color.FromArgb(255, 0x1C, 0x8B, 0x94)),
        (Color.FromArgb(255, 0x8A, 0x63, 0xF2), Color.FromArgb(255, 0x62, 0x42, 0xD4)),
        (Color.FromArgb(255, 0xEC, 0x5B, 0x8E), Color.FromArgb(255, 0xC8, 0x3A, 0x6B)),
        (Color.FromArgb(255, 0x5B, 0x6D, 0xF2), Color.FromArgb(255, 0x3C, 0x49, 0xC9))
    ];

    public static readonly Color[] GraphColors =
    [
        Color.FromArgb(255, 0x3B, 0x82, 0xF6),
        Color.FromArgb(255, 0xEC, 0x5B, 0x8E),
        Color.FromArgb(255, 0x10, 0xB9, 0x81),
        Color.FromArgb(255, 0xF5, 0x9E, 0x0B),
        Color.FromArgb(255, 0x8B, 0x5C, 0xF6),
        Color.FromArgb(255, 0x06, 0xB6, 0xD4),
        Color.FromArgb(255, 0xEF, 0x44, 0x44),
        Color.FromArgb(255, 0x63, 0x66, 0xF1)
    ];

    private static readonly Dictionary<uint, SolidColorBrush> BrushCache = [];
    private static readonly Dictionary<(uint ColorKey, bool Dark), RadialGradientBrush> AmbientPrimaryCache = [];
    private static readonly LinearGradientBrush?[] RepoGradientCache = new LinearGradientBrush?[AccentPairs.Length];
    private static readonly SolidColorBrush?[] GraphBrushCache = new SolidColorBrush?[GraphColors.Length];
    private static LinearGradientBrush? heroOverviewGradient, heroStatsGradient;
    private static LinearGradientBrush? sidebarLightGradient, sidebarDarkGradient;
    private static RadialGradientBrush? ambientSecondaryLight, ambientSecondaryDark;

    public static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);
    public static readonly SolidColorBrush WhiteBrush = new(Colors.White);
    public static readonly FontFamily MonoFont = new("Consolas");

    public static SolidColorBrush GetBrush(Color c)
    {
        uint key = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        if (!BrushCache.TryGetValue(key, out var brush))
        {
            brush = new SolidColorBrush(c);
            BrushCache[key] = brush;
        }
        return brush;
    }

    public static SolidColorBrush GraphBrush(int index)
    {
        int idx = Math.Abs(index) % GraphColors.Length;
        return GraphBrushCache[idx] ??= new SolidColorBrush(GraphColors[idx]);
    }

    public static int StableHash(string name)
    {
        unchecked
        {
            int hash = 17;
            foreach (char ch in name) hash = hash * 31 + char.ToLowerInvariant(ch);
            return Math.Abs(hash);
        }
    }

    public static (Color Start, Color End) RepoGradientPair(string name) =>
        AccentPairs[StableHash(name) % AccentPairs.Length];

    public static Color RepoBadgeColor(string name) => RepoGradientPair(name).Start;

    public static LinearGradientBrush RepoGradientBrush(string name)
    {
        int idx = StableHash(name) % AccentPairs.Length;
        if (RepoGradientCache[idx] is { } cached) return cached;
        var (s, e) = AccentPairs[idx];
        return RepoGradientCache[idx] = MakeGradient(s, e);
    }

    public static LinearGradientBrush HeroGradient(bool isStats) => isStats
        ? heroStatsGradient ??= MakeGradient(Color.FromArgb(255, 0x28, 0xB8, 0x7E), Color.FromArgb(255, 0x15, 0x80, 0x58))
        : heroOverviewGradient ??= MakeGradient(Color.FromArgb(255, 0xF2, 0x9F, 0x3D), Color.FromArgb(255, 0xD9, 0x6B, 0x27));

    public static LinearGradientBrush MakeGradient(Color start, Color end) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 1),
        GradientStops =
        {
            new GradientStop { Color = start, Offset = 0 },
            new GradientStop { Color = end, Offset = 1 }
        }
    };

    public static SolidColorBrush HeatmapBrush(int level, bool dark)
    {
        var color = dark
            ? level switch
            {
                <= 0 => Color.FromArgb(20, 255, 255, 255),
                1 => Color.FromArgb(255, 0x1F, 0x5E, 0x48),
                2 => Color.FromArgb(255, 0x26, 0x85, 0x62),
                3 => Color.FromArgb(255, 0x33, 0xB0, 0x7F),
                _ => Color.FromArgb(255, 0x4E, 0xD8, 0xA0)
            }
            : level switch
            {
                <= 0 => Color.FromArgb(14, 0, 0, 0),
                1 => Color.FromArgb(255, 0xBC, 0xEA, 0xD5),
                2 => Color.FromArgb(255, 0x73, 0xD2, 0xA9),
                3 => Color.FromArgb(255, 0x2E, 0xB1, 0x7C),
                _ => Color.FromArgb(255, 0x14, 0x7A, 0x53)
            };
        return GetBrush(color);
    }

    public static Color ChangeColor(char code, bool dark) => code switch
    {
        'M' => dark ? Color.FromArgb(255, 0x60, 0xA5, 0xFA) : Color.FromArgb(255, 0x25, 0x63, 0xEB),
        'A' or '?' => dark ? Color.FromArgb(255, 0x34, 0xD3, 0x99) : Color.FromArgb(255, 0x05, 0x96, 0x69),
        'D' => dark ? Color.FromArgb(255, 0x9C, 0xA3, 0xAF) : Color.FromArgb(255, 0x6B, 0x72, 0x80),
        'R' or 'C' => dark ? Color.FromArgb(255, 0x2D, 0xD4, 0xBF) : Color.FromArgb(255, 0x0D, 0x94, 0x88),
        'U' => Color.FromArgb(255, 0xEF, 0x44, 0x44),
        _ => dark ? Color.FromArgb(255, 0x9C, 0xA3, 0xAF) : Color.FromArgb(255, 0x4B, 0x55, 0x63)
    };

    public static SolidColorBrush ChangeBrush(char code, bool dark) => GetBrush(ChangeColor(code, dark));

    public static SolidColorBrush ChangeSoftBrush(char code, bool dark)
    {
        var c = ChangeColor(code, dark);
        return GetBrush(Color.FromArgb(dark ? (byte)42 : (byte)28, c.R, c.G, c.B));
    }

    public static SolidColorBrush AccentBrush(bool dark) =>
        GetBrush(dark ? Color.FromArgb(255, 0x4A, 0x8E, 0xF7) : Color.FromArgb(255, 0x3B, 0x82, 0xF6));

    public static SolidColorBrush AccentSoftBrush(bool dark) =>
        GetBrush(dark ? Color.FromArgb(46, 0x4A, 0x8E, 0xF7) : Color.FromArgb(28, 0x3B, 0x82, 0xF6));

    public static SolidColorBrush CardBrush(bool dark) =>
        GetBrush(dark ? Color.FromArgb(240, 0x16, 0x1B, 0x26) : Color.FromArgb(247, 0xFF, 0xFF, 0xFF));

    public static SolidColorBrush PillBrush(bool dark) =>
        GetBrush(dark ? Color.FromArgb(255, 0x1C, 0x22, 0x30) : Color.FromArgb(255, 0xEE, 0xF1, 0xF7));

    public static SolidColorBrush CardBorderBrush(bool dark) =>
        GetBrush(dark ? Color.FromArgb(21, 255, 255, 255) : Color.FromArgb(11, 0x0F, 0x17, 0x2A));

    public static SolidColorBrush BorderBrush(bool dark) =>
        GetBrush(dark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(16, 0x0F, 0x17, 0x2A));

    public static LinearGradientBrush SidebarGradientBrush(bool dark)
    {
        if (dark)
            return sidebarDarkGradient ??= MakeVerticalGradient(Color.FromArgb(255, 0x13, 0x16, 0x20), Color.FromArgb(255, 0x0E, 0x10, 0x18));
        return sidebarLightGradient ??= MakeVerticalGradient(Color.FromArgb(255, 0xFC, 0xFD, 0xFF), Color.FromArgb(255, 0xF3, 0xF6, 0xFB));
    }

    private static LinearGradientBrush MakeVerticalGradient(Color start, Color end) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop { Color = start, Offset = 0 },
            new GradientStop { Color = end, Offset = 1 }
        }
    };

    public static RadialGradientBrush MakeAmbientGlow(Color tint, byte peakAlpha, Point center, double radiusX, double radiusY) => new()
    {
        Center = center,
        GradientOrigin = center,
        RadiusX = radiusX,
        RadiusY = radiusY,
        MappingMode = BrushMappingMode.RelativeToBoundingBox,
        GradientStops =
        {
            new GradientStop { Color = Color.FromArgb(peakAlpha, tint.R, tint.G, tint.B), Offset = 0 },
            new GradientStop { Color = Color.FromArgb((byte)(peakAlpha / 3), tint.R, tint.G, tint.B), Offset = 0.6 },
            new GradientStop { Color = Color.FromArgb(0, tint.R, tint.G, tint.B), Offset = 1 }
        }
    };

    public static RadialGradientBrush AmbientPrimaryGlow(Color tint, bool dark)
    {
        uint key = ((uint)tint.R << 16) | ((uint)tint.G << 8) | tint.B;
        if (!AmbientPrimaryCache.TryGetValue((key, dark), out var brush))
        {
            brush = MakeAmbientGlow(tint, dark ? (byte)40 : (byte)32, new Point(0.88, 0.08), 0.72, 0.68);
            AmbientPrimaryCache[(key, dark)] = brush;
        }
        return brush;
    }

    public static RadialGradientBrush AmbientSecondaryGlow(bool dark) => dark
        ? ambientSecondaryDark ??= MakeAmbientGlow(Color.FromArgb(255, 0x4A, 0x8E, 0xF7), 26, new Point(0.10, 0.06), 0.62, 0.56)
        : ambientSecondaryLight ??= MakeAmbientGlow(Color.FromArgb(255, 0x4A, 0x8E, 0xF7), 18, new Point(0.10, 0.06), 0.62, 0.56);

    public static SolidColorBrush TextPrimary(bool dark) =>
        GetBrush(dark ? Color.FromArgb(255, 0xF3, 0xF4, 0xF6) : Color.FromArgb(255, 0x18, 0x1C, 0x26));

    public static SolidColorBrush TextSecondary(bool dark) =>
        GetBrush(dark ? Color.FromArgb(255, 0x9C, 0xA3, 0xAF) : Color.FromArgb(255, 0x6B, 0x72, 0x80));

    public static Border CreateRepoAvatar(string name, double size = 28)
    {
        var initial = string.IsNullOrWhiteSpace(name) ? "G" : name.Trim()[..1].ToUpperInvariant();
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Math.Max(5, size * 0.25)),
            Background = RepoGradientBrush(name),
            Child = new TextBlock
            {
                Text = initial,
                Foreground = WhiteBrush,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                FontSize = Math.Max(11, size * 0.48),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    public static Border CreatePillBadge(string text, Color fg, Color bg, double fontSize = 11) => new()
    {
        Background = GetBrush(bg),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(7, 2, 7, 2),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            Foreground = GetBrush(fg),
            FontSize = fontSize,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        }
    };
}
