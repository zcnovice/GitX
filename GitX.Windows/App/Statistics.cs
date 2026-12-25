using GitX.Client;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private void StatisticsMenu() { }

    private async Task Dashboard(bool all)
    {
        if (all) SetTopMode("stats");
        else if (repo != null) { SetTopMode("workspace", refresh: false); SetWorkspaceTab("stats"); }
        await Task.CompletedTask;
    }

    private async Task LoadStatsInto(StackPanel host, bool all)
    {
        host.Children.Clear();
        var dark = IsDark;
        var roots = all ? State.Projects.Select(p => p.Root).ToArray() : (repo != null ? [repo.Root] : []);
        var stats = await Repository.Statistics(roots, lifetime.Token);
        var streak = stats.Streaks();
        var total = stats.Days.Values.Sum();
        var activeDays = stats.Days.Count(p => p.Value > 0);
        var last7 = Enumerable.Range(0, 7).Sum(i => stats.Days.GetValueOrDefault(stats.Today.AddDays(-i)));
        var todayCount = stats.Days.GetValueOrDefault(stats.Today);

        var hero = new Border
        {
            Background = GitXPalette.HeroGradient(true),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(22, 18, 22, 18)
        };
        AttachCardShadow(hero, 18f);
        var heroStack = new StackPanel { Spacing = 14 };
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleSt = new StackPanel { Spacing = 4 };
        titleSt.Children.Add(new TextBlock
        {
            Text = all ? T("全局提交统计", "Global Activity") : T($"{ActiveProject.Name} · 仓库统计", $"{ActiveProject.Name} · Activity"),
            FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = GitXPalette.WhiteBrush
        });
        titleSt.Children.Add(new TextBlock
        {
            Text = T($"汇总近 53 周 · {stats.Projects} 个仓库的提交活动与贡献分布", $"53-week commit activity across {stats.Projects} repositories"),
            FontSize = 12.5, Foreground = GitXPalette.GetBrush(Color.FromArgb(220, 255, 255, 255))
        });
        head.Children.Add(titleSt);
        var refreshBtn = new Button
        {
            Content = T("↻ 刷新数据", "↻ Refresh"), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 6, 12, 6), FontSize = 12,
            Foreground = GitXPalette.WhiteBrush,
            Background = GitXPalette.GetBrush(Color.FromArgb(48, 255, 255, 255)),
            BorderBrush = GitXPalette.GetBrush(Color.FromArgb(80, 255, 255, 255)),
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center
        };
        refreshBtn.Click += async (_, _) => await Execute(() => LoadStatsInto(host, all));
        Grid.SetColumn(refreshBtn, 1);
        head.Children.Add(refreshBtn);
        heroStack.Children.Add(head);

        var kpis = new Grid { ColumnSpacing = 12 };
        for (int i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Border StatBox(int col, string label, string value, string hint)
        {
            var box = new Border
            {
                Background = GitXPalette.GetBrush(Color.FromArgb(42, 255, 255, 255)),
                BorderBrush = GitXPalette.GetBrush(Color.FromArgb(55, 255, 255, 255)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 10)
            };
            var st = new StackPanel { Spacing = 2 };
            st.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = GitXPalette.GetBrush(Color.FromArgb(225, 255, 255, 255)) });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = GitXPalette.WhiteBrush });
            row.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = GitXPalette.GetBrush(Color.FromArgb(215, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) });
            st.Children.Add(row);
            box.Child = st;
            Grid.SetColumn(box, col);
            return box;
        }
        kpis.Children.Add(StatBox(0, T("近一年总提交", "Total commits"), total.ToString(), T($"活跃 {activeDays} 天", $"{activeDays} active days")));
        kpis.Children.Add(StatBox(1, T("当前连续提交", "Current streak"), streak.Current.ToString(), T("天", "days")));
        kpis.Children.Add(StatBox(2, T("最长连续提交", "Best streak"), streak.Longest.ToString(), T("天", "days")));
        kpis.Children.Add(StatBox(3, T("近 7 天 / 今日", "Last 7d / Today"), last7.ToString(), T($"今日 +{todayCount}", $"Today +{todayCount}")));
        heroStack.Children.Add(kpis);
        hero.Child = heroStack;
        host.Children.Add(hero);

        var heatCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 16, 18, 16)
        };
        AttachCardShadow(heatCard, 14f);
        var heatStack = new StackPanel { Spacing = 12 };
        heatStack.Children.Add(new TextBlock
        {
            Text = T("年度提交热力图 (53 周)", "Yearly Commit Heatmap (53 Weeks)"),
            FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = GitXPalette.TextPrimary(dark)
        });
        var grid = new Canvas { Width = 53 * 13, Height = 7 * 13 };
        int peak = Math.Max(1, stats.Days.Values.DefaultIfEmpty(0).Max());
        for (int i = 0; i < 371; i++)
        {
            var date = stats.Start.AddDays(i);
            if (date > stats.Today) break;
            int count = stats.Days.GetValueOrDefault(date);
            int level = count == 0 ? 0 : Math.Clamp((int)Math.Ceiling(4.0 * Math.Sqrt((double)count / peak)), 1, 4);
            var sq = new Border
            {
                Width = 10, Height = 10, CornerRadius = new CornerRadius(2.5),
                Background = GitXPalette.HeatmapBrush(level, dark)
            };
            ToolTipService.SetToolTip(sq, $"{date:yyyy-MM-dd}  ·  {count} " + T("次提交", "commits"));
            Canvas.SetLeft(sq, i / 7 * 13);
            Canvas.SetTop(sq, i % 7 * 13);
            grid.Children.Add(sq);
        }
        heatStack.Children.Add(new Viewbox { Child = grid, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
        heatCard.Child = heatStack;
        host.Children.Add(heatCard);

        var bottom = new Grid { ColumnSpacing = 12 };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var trendCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 16, 18, 16)
        };
        AttachCardShadow(trendCard, 14f);
        var trendStack = new StackPanel { Spacing = 12 };
        trendStack.Children.Add(new TextBlock
        {
            Text = T("近 12 周提交趋势", "Last 12 Weeks"),
            FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = GitXPalette.TextPrimary(dark)
        });
        int[] weeks = stats.Weeks[^12..];
        int maxW = Math.Max(1, weeks.Max());
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Height = 120, VerticalAlignment = VerticalAlignment.Bottom };
        for (int i = 0; i < weeks.Length; i++)
        {
            var bar = new Border
            {
                Width = 22, Height = Math.Max(4, 108.0 * weeks[i] / maxW),
                VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(4),
                Background = GitXPalette.HeatmapBrush(weeks[i] == 0 ? 0 : 3, dark)
            };
            ToolTipService.SetToolTip(bar, $"{stats.Start.AddDays((41 + i) * 7):MM/dd}  ·  {weeks[i]}");
            bars.Children.Add(bar);
        }
        trendStack.Children.Add(bars);
        trendCard.Child = trendStack;
        bottom.Children.Add(trendCard);

        var rankCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 16, 18, 16)
        };
        AttachCardShadow(rankCard, 14f);
        var rankStack = new StackPanel { Spacing = 10 };
        void AddRanking(string title, Dictionary<string, int> dict)
        {
            rankStack.Children.Add(new TextBlock
            {
                Text = title, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = GitXPalette.TextPrimary(dark)
            });
            var top = dict.OrderByDescending(p => p.Value).Take(5).ToArray();
            int maxVal = Math.Max(1, top.FirstOrDefault().Value);
            foreach (var (name, count) in top)
            {
                var item = new StackPanel { Spacing = 3 };
                var line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.Children.Add(new TextBlock { Text = name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = GitXPalette.TextPrimary(dark) });
                var cnt = new TextBlock { Text = count.ToString(), FontSize = 11.5, Foreground = GitXPalette.TextSecondary(dark) };
                Grid.SetColumn(cnt, 1);
                line.Children.Add(cnt);
                item.Children.Add(line);
                item.Children.Add(new Border
                {
                    Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left,
                    Width = Math.Max(12, 280.0 * count / maxVal),
                    Background = GitXPalette.RepoGradientBrush(name)
                });
                rankStack.Children.Add(item);
            }
        }
        AddRanking(T("贡献者排行", "Contributors"), stats.Authors);
        AddRanking(T("热点文件", "Hot files"), stats.Files);
        if (stats.Unavailable.Count > 0)
            rankStack.Children.Add(new TextBlock
            {
                Text = T("未计入：", "Skipped: ") + string.Join(", ", stats.Unavailable),
                FontSize = 11, Foreground = GitXPalette.TextSecondary(dark), TextWrapping = TextWrapping.Wrap
            });
        rankCard.Child = rankStack;
        Grid.SetColumn(rankCard, 1);
        bottom.Children.Add(rankCard);
        host.Children.Add(bottom);
    }
}
