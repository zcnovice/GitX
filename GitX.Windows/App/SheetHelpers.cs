using GitX.Client;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private void ConfigureSheetDialog(ContentDialog dialog, double width = 540)
    {
        dialog.XamlRoot = Shell.XamlRoot;
        dialog.RequestedTheme = Shell.RequestedTheme;
        dialog.Resources["ContentDialogMaxWidth"] = width + 48;
        dialog.Resources["ContentDialogMinWidth"] = width + 40;
    }

    private string DefaultWorkspaceParent()
    {
        if (repo != null)
        {
            var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(repo.Root))?.FullName;
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) return parent;
        }
        var recentRoot = recent.FirstOrDefault()?.Root ?? State.Projects.FirstOrDefault()?.Root;
        if (!string.IsNullOrEmpty(recentRoot))
        {
            var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(recentRoot))?.FullName;
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) return parent;
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var codeDir = Path.Combine(home, "Code");
        if (Directory.Exists(codeDir)) return codeDir;
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return string.IsNullOrEmpty(docs) ? home : docs;
    }

    private Grid SheetHeader(string title, string subtitle, string glyph, Color tint, UIElement? badge = null)
    {
        var dark = IsDark;
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        grid.Children.Add(new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(11),
            Background = GitXPalette.MakeGradient(tint, Color.FromArgb(255,
                (byte)Math.Max(0, tint.R - 26), (byte)Math.Max(0, tint.G - 26), (byte)Math.Max(0, tint.B - 18))),
            Child = new FontIcon
            {
                Glyph = glyph, FontSize = 16, Foreground = new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
        info.Children.Add(new TextBlock
        {
            Text = title, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = GitXPalette.TextPrimary(dark)
        });
        if (badge != null)
            info.Children.Add(badge);
        else if (!string.IsNullOrEmpty(subtitle))
            info.Children.Add(new TextBlock
            {
                Text = subtitle, FontSize = 11.5, Foreground = GitXPalette.TextSecondary(dark),
                TextWrapping = TextWrapping.Wrap
            });
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);
        return grid;
    }

    private Border SheetCard(params UIElement[] children)
    {
        var dark = IsDark;
        var stack = new StackPanel { Spacing = 12 };
        bool first = true;
        foreach (var child in children)
        {
            if (!first)
                stack.Children.Add(new Border { Height = 1, Background = GitXPalette.BorderBrush(dark) });
            stack.Children.Add(child);
            first = false;
        }
        return new Border
        {
            Background = GitXPalette.CardBrush(dark),
            BorderBrush = GitXPalette.BorderBrush(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(15, 13, 15, 13),
            Child = stack
        };
    }

    private StackPanel SheetFieldRow(string label, UIElement input)
    {
        var dark = IsDark;
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock
        {
            Text = label, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = GitXPalette.TextSecondary(dark)
        });
        stack.Children.Add(input);
        return stack;
    }

    private Grid SheetSwitchRow(string title, string subtitle, ToggleSwitch toggle)
    {
        var dark = IsDark;
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        info.Children.Add(new TextBlock
        {
            Text = title, FontSize = 12.5, FontWeight = Microsoft.UI.Text.FontWeights.Medium,
            Foreground = GitXPalette.TextPrimary(dark)
        });
        if (!string.IsNullOrEmpty(subtitle))
            info.Children.Add(new TextBlock
            {
                Text = subtitle, FontSize = 11, Foreground = GitXPalette.TextSecondary(dark),
                TextWrapping = TextWrapping.Wrap
            });
        grid.Children.Add(info);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.OnContent = "";
        toggle.OffContent = "";
        toggle.MinWidth = 0;
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);
        return grid;
    }

    private Border SheetWarningBanner(out TextBlock textBlock)
    {
        var dark = IsDark;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new FontIcon
        {
            Glyph = "\uE946", FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 0xF5, 0x9E, 0x0B)),
            VerticalAlignment = VerticalAlignment.Center
        });
        textBlock = new TextBlock
        {
            FontSize = 11.5, Foreground = GitXPalette.TextPrimary(dark),
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 440
        };
        row.Children.Add(textBlock);
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(dark ? (byte)42 : (byte)26, 0xF5, 0x9E, 0x0B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 0xF5, 0x9E, 0x0B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 8),
            Child = row
        };
    }

    private Border SheetSegmentedControl(IEnumerable<(string Key, string Label)> options, string current, Action<string> onPick, bool fullWidth = true)
    {
        var dark = IsDark;
        var list = options.ToArray();
        UIElement content;
        if (fullWidth)
        {
            var grid = new Grid { ColumnSpacing = 2 };
            for (int i = 0; i < list.Length; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var (key, label) = list[i];
                var btn = MakeSegButton(key, label, key == current, onPick, dark, stretch: true);
                Grid.SetColumn(btn, i);
                grid.Children.Add(btn);
            }
            content = grid;
        }
        else
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var (key, label) in list)
                panel.Children.Add(MakeSegButton(key, label, key == current, onPick, dark, stretch: false));
            content = panel;
        }
        return new Border
        {
            Background = GitXPalette.PillBrush(dark),
            BorderBrush = GitXPalette.BorderBrush(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(3),
            HorizontalAlignment = fullWidth ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            Child = content
        };
    }

    private static Button MakeSegButton(string key, string label, bool active, Action<string> onPick, bool dark, bool stretch)
    {
        var target = key;
        var btn = new Button
        {
            Content = label,
            FontSize = 11.5,
            Padding = new Thickness(11, 5, 11, 5),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            Background = active ? GitXPalette.CardBrush(dark) : new SolidColorBrush(Colors.Transparent),
            Foreground = active ? GitXPalette.TextPrimary(dark) : GitXPalette.TextSecondary(dark)
        };
        btn.Click += (_, _) => onPick(target);
        return btn;
    }

    private static void SetSheetWarning(Border banner, TextBlock textBlock, string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            banner.Visibility = Visibility.Collapsed;
        }
        else
        {
            textBlock.Text = message;
            banner.Visibility = Visibility.Visible;
        }
    }
}
