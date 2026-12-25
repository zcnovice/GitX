using GitX.Client;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    public sealed record FileItem(Change Value, string Group, bool Dark = false)
    {
        public string Label => Value.Label;
        public string Code => Value.Code.ToString();
        public string State => ListName(Group) + "   ·   " + Status;
        public Brush BadgeFg => GitXPalette.ChangeBrush(Value.Code, Dark);
        public Brush BadgeBg => GitXPalette.ChangeSoftBrush(Value.Code, Dark);
        private string Status => Value.Conflict ? T("冲突", "Conflict") : Value.Staged ? T("已暂存", "Staged")
            : Value.Code == '?' ? T("未跟踪", "Untracked") : T("未暂存", "Unstaged");
    }

    public sealed record LogItem(Commit Value, double LaneSpacing, double GraphWidth, bool Dark)
    {
        public string Subject => Value.Subject;
        public string ShortHash => Value.ShortHash;
        public string Author => Value.Author;
        public string RelativeTime => FormatRelative(Value.Timestamp);
        public string Detail => $"{Value.ShortHash}   {Value.Author}   {RelativeTime}";

        private static string FormatRelative(long timestamp)
        {
            if (timestamp is < -62135596800 or > 253402300799) return "";
            var dt = DateTimeOffset.FromUnixTimeSeconds(timestamp).ToLocalTime();
            var span = DateTimeOffset.Now - dt;
            if (span.TotalMinutes < 1) return T("刚刚", "now");
            if (span.TotalHours < 1) return T($"{(int)span.TotalMinutes}分钟前", $"{(int)span.TotalMinutes}m ago");
            if (span.TotalDays < 1) return T($"{(int)span.TotalHours}小时前", $"{(int)span.TotalHours}h ago");
            if (span.TotalDays < 30) return T($"{(int)span.TotalDays}天前", $"{(int)span.TotalDays}d ago");
            return dt.ToString("yyyy-MM-dd");
        }
    }

    public sealed record LineItem(DiffLine Value)
    {
        private static readonly Brush Added = GitXPalette.GetBrush(Color.FromArgb(44, 16, 185, 129));
        private static readonly Brush Removed = GitXPalette.GetBrush(Color.FromArgb(44, 239, 68, 68));
        private static readonly Brush Header = GitXPalette.GetBrush(Color.FromArgb(30, 59, 130, 246));
        public Brush? Fill => Value.Kind switch
        {
            "addition" => Added, "deletion" => Removed, "hunk" or "file" => Header, _ => null
        };
        public string Text => Value.Kind switch
        {
            "truncated" => T("仅显示前 6000 行", "Showing the first 6,000 lines"),
            "addition" => $"      {Value.New,5}  + {Value.Text}",
            "deletion" => $"{Value.Old,5}        − {Value.Text}",
            "context" => $"{Value.Old,5} {Value.New,5}    {Value.Text}",
            _ => Value.Text
        };
    }

    private void GraphChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        var canvas = (Canvas)sender;
        canvas.Children.Clear();
        if (args.NewValue is not LogItem item) return;
        var row = item.Value;
        double midY = 18;
        double fullH = 36;
        canvas.Width = item.GraphWidth;
        if (canvas.Clip is not RectangleGeometry rg || rg.Rect.Width != item.GraphWidth || rg.Rect.Height != fullH)
            canvas.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, item.GraphWidth, fullH) };
        double X(int lane) => 12 + lane * item.LaneSpacing;
        var cardBg = GitXPalette.CardBrush(item.Dark);

        void Draw(Edge edge, double y1, double y2)
        {
            var x1 = X(edge.From);
            var x2 = X(edge.To);
            var brush = GitXPalette.GraphBrush(edge.Color);
            if (edge.From == edge.To)
            {
                canvas.Children.Add(new Line
                {
                    X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                    Stroke = brush, StrokeThickness = 2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                });
            }
            else
            {
                var mid = (y1 + y2) / 2.0;
                var figure = new PathFigure { StartPoint = new Windows.Foundation.Point(x1, y1), IsClosed = false };
                figure.Segments.Add(new BezierSegment
                {
                    Point1 = new Windows.Foundation.Point(x1, mid),
                    Point2 = new Windows.Foundation.Point(x2, mid),
                    Point3 = new Windows.Foundation.Point(x2, y2)
                });
                var geom = new PathGeometry();
                geom.Figures.Add(figure);
                canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
                {
                    Data = geom,
                    Stroke = brush,
                    StrokeThickness = 2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                });
            }
        }

        if (item.LaneSpacing > 0)
        {
            foreach (var e in row.Through) Draw(e, 0, fullH);
            foreach (var e in row.Incoming) Draw(e, 0, midY);
            foreach (var e in row.Outgoing) Draw(e, midY, fullH);
        }

        double cx = X(row.Lane);
        if (row.Outgoing.Length > 1)
        {
            var halo = new Ellipse { Width = 13, Height = 13, Fill = cardBg };
            Canvas.SetLeft(halo, cx - 6.5);
            Canvas.SetTop(halo, midY - 6.5);
            canvas.Children.Add(halo);

            var ring = new Ellipse
            {
                Width = 11, Height = 11,
                Fill = cardBg,
                Stroke = GitXPalette.GraphBrush(row.Color),
                StrokeThickness = 2.5
            };
            Canvas.SetLeft(ring, cx - 5.5);
            Canvas.SetTop(ring, midY - 5.5);
            canvas.Children.Add(ring);
        }
        else
        {
            var dot = new Ellipse
            {
                Width = 10, Height = 10,
                Fill = GitXPalette.GraphBrush(row.Color),
                Stroke = cardBg,
                StrokeThickness = 2
            };
            Canvas.SetLeft(dot, cx - 5);
            Canvas.SetTop(dot, midY - 5);
            canvas.Children.Add(dot);
        }
    }

    private void RefsChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        var panel = (StackPanel)sender;
        panel.Children.Clear();
        if (args.NewValue is not LogItem item || item.Value.Refs is not { Length: > 0 } rawRefs) return;

        var dark = item.Dark;
        static int Priority(string r) =>
            r.StartsWith("HEAD ->", StringComparison.Ordinal) || r == "HEAD" ? 0
            : r.StartsWith("tag: ", StringComparison.Ordinal) ? 1
            : !r.Contains('/') ? 2
            : 3;

        var ordered = rawRefs
            .Select(r => r.Trim())
            .Where(r => r.Length > 0 && !r.EndsWith("/HEAD", StringComparison.Ordinal))
            .OrderBy(Priority)
            .ThenBy(r => r, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (ordered.Length == 0) return;

        const int maxBadges = 3;
        foreach (var r in ordered.Take(maxBadges))
        {
            Color fg, bg;
            string label = r;
            if (r.StartsWith("HEAD -> ", StringComparison.Ordinal))
            {
                label = r["HEAD -> ".Length..];
                fg = GitXPalette.ChangeColor('A', dark);
                bg = GitXPalette.ChangeSoftBrush('A', dark).Color;
            }
            else if (r == "HEAD")
            {
                fg = GitXPalette.ChangeColor('A', dark);
                bg = GitXPalette.ChangeSoftBrush('A', dark).Color;
            }
            else if (r.StartsWith("tag: ", StringComparison.Ordinal))
            {
                label = r["tag: ".Length..];
                fg = dark ? Color.FromArgb(255, 0xFB, 0xBF, 0x24) : Color.FromArgb(255, 0xB4, 0x53, 0x09);
                bg = Color.FromArgb(dark ? (byte)46 : (byte)28, 0xF5, 0x9E, 0x0B);
            }
            else if (!r.Contains('/'))
            {
                fg = GitXPalette.AccentBrush(dark).Color;
                bg = GitXPalette.AccentSoftBrush(dark).Color;
            }
            else
            {
                fg = GitXPalette.TextSecondary(dark).Color;
                bg = GitXPalette.PillBrush(dark).Color;
            }
            var badge = GitXPalette.CreatePillBadge(label, fg, bg, 10);
            badge.Padding = new Thickness(6, 1, 6, 1);
            badge.CornerRadius = new CornerRadius(6);
            panel.Children.Add(badge);
        }
        if (ordered.Length > maxBadges)
        {
            var extra = GitXPalette.CreatePillBadge($"+{ordered.Length - maxBadges}",
                GitXPalette.TextSecondary(dark).Color, GitXPalette.PillBrush(dark).Color, 9.5);
            extra.Padding = new Thickness(5, 1, 5, 1);
            extra.CornerRadius = new CornerRadius(6);
            panel.Children.Add(extra);
        }
    }
}
