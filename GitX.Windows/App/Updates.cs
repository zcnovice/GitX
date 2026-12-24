using GitX.Client;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private static readonly HttpClient ReleasesHttp = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 4_000_000 };
    private static bool checkedOnLaunch;
    private bool settingsDialogOpen;
    private ReleaseCheckResult? lastUpdateResult;
    private DateTimeOffset? lastUpdateCheckedAt;
    private string? lastUpdateError;
    private static Version Installed => typeof(App).Assembly.GetName().Version!;

    private void UpdateMenu(MenuFlyout library)
    {
        Entry(library, T("检查更新", "Check for updates"), () => CheckUpdate(false));
        Entry(library, T("打开发布页", "Open Releases"), () =>
        {
            OpenExternalUrl(Release.RepositoryUrl + "/releases");
            return Task.CompletedTask;
        });
    }

    private static void OpenExternalUrl(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private static void CleanupOldUpdateDirs()
    {
        try
        {
            var tempRoot = Path.GetTempPath();
            var cutoff = DateTime.UtcNow.AddHours(-24);
            foreach (var dir in Directory.EnumerateDirectories(tempRoot, "GitX-update-*"))
            {
                try
                {
                    if (Directory.GetCreationTimeUtc(dir) < cutoff)
                        Directory.Delete(dir, true);
                }
                catch { }
            }
        }
        catch { }
    }

    private async Task<ReleaseCheckResult> PerformUpdateCheckAsync()
    {
        try
        {
            var result = await Release.CheckLatest(ReleasesHttp, Installed, lifetime.Token);
            lastUpdateResult = result;
            lastUpdateCheckedAt = DateTimeOffset.Now;
            lastUpdateError = null;
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !lifetime.IsCancellationRequested)
        {
            lastUpdateCheckedAt = DateTimeOffset.Now;
            lastUpdateError = ex.Message;
            throw;
        }
    }

    private async void StartupUpdate(object sender, RoutedEventArgs args)
    {
        if (checkedOnLaunch || !State.CheckUpdates) return;
        checkedOnLaunch = true;
        CleanupOldUpdateDirs();
        try
        {
            var result = await PerformUpdateCheckAsync();
            if (result.Status == ReleaseCheckStatus.Available
                && result.Release is { } release
                && release.Version.ToString() != State.SkippedVersion
                && !busy && !settingsDialogOpen && !lifetime.IsCancellationRequested)
            {
                await Execute(() => CheckUpdate(true, release));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or System.Text.Json.JsonException or InvalidOperationException or InvalidDataException)
        {
            if (!lifetime.IsCancellationRequested) Notice.Text = T("自动检查更新失败，可在设置中重试。", "Update check failed. Retry in Settings.");
        }
    }

    private async Task CheckUpdate(bool automatic, Release? release = null)
    {
        CleanupOldUpdateDirs();
        if (release == null)
        {
            var result = await PerformUpdateCheckAsync();
            if (result.Status == ReleaseCheckStatus.UpToDate)
            {
                if (!automatic)
                {
                    var msg = T($"当前版本 v{Installed.ToString(3)} 已是最新。", $"GitX v{Installed.ToString(3)} is up to date.");
                    Notice.Text = msg;
                    await ShowInfoDialog(T("已是最新版本", "You're Up to Date"), msg);
                }
                return;
            }
            if (result.Status == ReleaseCheckStatus.NoWindowsAsset)
            {
                if (!automatic)
                {
                    var ver = result.LatestVersion?.ToString() ?? "";
                    var msg = T(
                        $"发现新版本 v{ver}，但 Windows x64 安装包暂未上传完成，请稍后重试或前往 GitHub Releases 查看。",
                        $"Found v{ver}, but the Windows x64 installer is not uploaded yet. Please try again later or open Releases.");
                    Notice.Text = msg;
                    await ShowInfoDialog(T("Windows 安装包尚未就绪", "Windows Installer Pending"), msg);
                }
                return;
            }
            release = result.Release!;
        }

        var dark = IsDark;
        var headerPills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        headerPills.Children.Add(GitXPalette.CreatePillBadge($"v{Installed.ToString(3)}",
            GitXPalette.TextSecondary(dark).Color, GitXPalette.PillBrush(dark).Color, 11));
        headerPills.Children.Add(new TextBlock
        {
            Text = "→", Foreground = GitXPalette.TextSecondary(dark),
            VerticalAlignment = VerticalAlignment.Center, FontSize = 12
        });
        headerPills.Children.Add(GitXPalette.CreatePillBadge($"v{release.Version}",
            GitXPalette.AccentBrush(dark).Color, GitXPalette.AccentSoftBrush(dark).Color, 11));
        headerPills.Children.Add(GitXPalette.CreatePillBadge(FormatBytes(release.Size),
            GitXPalette.TextSecondary(dark).Color, GitXPalette.PillBrush(dark).Color, 11));
        headerPills.Children.Add(GitXPalette.CreatePillBadge("SHA-256",
            Color.FromArgb(255, 0x05, 0x96, 0x69), Color.FromArgb(30, 0x10, 0xB9, 0x81), 11));

        var notesBox = new Border
        {
            Background = GitXPalette.CardBrush(dark),
            BorderBrush = GitXPalette.BorderBrush(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Child = new ScrollViewer
            {
                MaxHeight = 290,
                Content = Note(string.IsNullOrWhiteSpace(release.Notes)
                    ? T("暂无更新说明。", "No release notes provided.")
                    : release.Notes)
            }
        };

        var dialog = new ContentDialog
        {
            XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.RequestedTheme,
            Title = T($"发现新版本 GitX v{release.Version}", $"New Version GitX v{release.Version}"),
            PrimaryButtonText = T("下载并更新", "Download & Update"),
            SecondaryButtonText = T("跳过此版本", "Skip Version"),
            CloseButtonText = T("稍后提醒", "Later"),
            DefaultButton = ContentDialogButton.Primary,
            Content = Form(headerPills, notesBox)
        };
        var choice = await dialog.ShowAsync();
        if (choice == ContentDialogResult.Secondary)
        {
            State.SkippedVersion = release.Version.ToString();
            Save();
            Notice.Text = T($"已跳过版本 v{release.Version}", $"Skipped version v{release.Version}");
        }
        if (choice != ContentDialogResult.Primary) return;

        using var downloadCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var percentText = new TextBlock
        {
            Text = "0%", FontSize = 12.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = GitXPalette.AccentBrush(dark)
        };
        var bytesText = new TextBlock
        {
            Text = $"0 B / {FormatBytes(release.Size)}", FontSize = 11.5,
            Foreground = GitXPalette.TextSecondary(dark)
        };
        var progressHeader = new Grid();
        progressHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        progressHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        progressHeader.Children.Add(new TextBlock { Text = $"GitX-v{release.Version}-Windows-x64.exe", FontSize = 12, FontFamily = new FontFamily("Consolas"), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(percentText, 1);
        progressHeader.Children.Add(percentText);

        var progressDialog = new ContentDialog
        {
            XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.RequestedTheme,
            Title = T($"正在下载 GitX v{release.Version}", $"Downloading GitX v{release.Version}"),
            CloseButtonText = T("取消下载", "Cancel"),
            Content = Form(progressHeader, bar, bytesText,
                Note(T("下载完成后将自动校验 SHA-256 完整性。", "SHA-256 integrity will be verified automatically after download.")))
        };
        progressDialog.CloseButtonClick += (_, _) => downloadCts.Cancel();
        var dialogTask = progressDialog.ShowAsync().AsTask();

        string? path = null;
        Exception? downloadError = null;
        try
        {
            var byteProgress = new Progress<(long Downloaded, long Total)>(p =>
            {
                int pct = p.Total > 0 ? Math.Clamp((int)(p.Downloaded * 100 / p.Total), 0, 100) : 0;
                bar.Value = pct;
                percentText.Text = $"{pct}%";
                bytesText.Text = $"{FormatBytes(p.Downloaded)} / {FormatBytes(p.Total)}";
                Notice.Text = T($"下载更新 {pct}%", $"Downloading {pct}%");
            });
            path = await release.DownloadVerified(ReleasesHttp, null, downloadCts.Token, byteProgress);
        }
        catch (OperationCanceledException) when (downloadCts.IsCancellationRequested)
        {
            Notice.Text = T("已取消下载更新", "Update download cancelled");
            return;
        }
        catch (Exception ex)
        {
            downloadError = ex;
        }
        finally
        {
            progressDialog.Hide();
            try { await dialogTask; } catch { }
        }
        if (downloadError != null) throw downloadError;
        if (path == null) return;

        bool started = false;
        FileStream? guard = null;
        try
        {
            guard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var trust = await Release.VerifyPublisher(path, lifetime.Token);
            var trustNote = trust == PublisherTrust.Verified
                ? T("✓ 已通过 GitHub Releases SHA-256 校验与发布者数字签名验证。",
                    "✓ Verified SHA-256 checksum and matching publisher signature.")
                : T("✓ 已通过 GitHub Releases SHA-256 完整性校验。\nℹ 当前为开源未签名构建，如出现 Windows SmartScreen 提示请核对来源为 github.com/zcnovice/GitX。",
                    "✓ Verified GitHub Releases SHA-256 checksum.\nℹ This is an unsigned open-source CI build. Confirm source is github.com/zcnovice/GitX if SmartScreen prompts.");
            if (!await Ask(
                T("开始安装更新？", "Install Update?"),
                Form(Note(trustNote), Note(T("点击继续后将关闭 GitX 并启动安装程序。", "GitX will close and launch the installer."))),
                T("启动安装并关闭 GitX", "Install & Close GitX")))
                return;

            await guard.DisposeAsync();
            guard = null;
            SaveDraft();
            Save();
            started = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }) != null;
            if (started) Application.Current.Exit();
        }
        finally
        {
            if (guard != null) await guard.DisposeAsync();
            if (!started)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    var dir = Path.GetDirectoryName(path);
                    if (dir != null && Directory.Exists(dir)) Directory.Delete(dir);
                }
                catch { }
            }
        }
    }

    private async Task ShowInfoDialog(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.RequestedTheme,
            Title = title, Content = Note(message),
            CloseButtonText = T("好", "OK")
        };
        await dialog.ShowAsync();
    }
}
