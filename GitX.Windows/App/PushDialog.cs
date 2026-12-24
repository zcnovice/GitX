using GitX.Client;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private async Task ChoosePushDestination(BranchPush plan)
    {
        var current = repo!;
        var dialog = new ContentDialog
        {
            PrimaryButtonText = T("推送", "Push"), CloseButtonText = T("取消", "Cancel"),
            IsPrimaryButtonEnabled = false
        };
        ConfigureSheetDialog(dialog, 520);
        var upstream = new RadioButton { Content = T($"推送到上游  {plan.UpstreamLabel}", $"Push to upstream  {plan.UpstreamLabel}") };
        var create = new RadioButton { Content = T($"仅新建同名远程分支  {plan.SameNameLabel}", $"Create new branch only  {plan.SameNameLabel}") };
        var tags = new CheckBox { Content = T("包含全部标签", "Include all tags") };
        var lease = new CheckBox { Content = T("带租约强制推送到上游", "Force push to upstream with lease"), IsEnabled = false };
        var warning = SheetWarningBanner(out var message);
        warning.Visibility = Visibility.Collapsed;
        var fields = SheetCard(Form(upstream, create), Form(tags, lease));
        var scroller = new ScrollViewer { Content = fields, MaxHeight = Math.Clamp(Shell.ActualHeight - 360, 140, 340) };
        dialog.Content = Form(SheetHeader(T("选择推送目标", "Choose push destination"),
            $"{plan.Local}  ·  {plan.Tip[..8]}", "\uE898", GitXPalette.AccentBrush(IsDark).Color),
            Note(T("本地和上游分支名称不同。本次推送保留原跟踪关系。", "Local and upstream names differ. This push preserves tracking.")),
            scroller, warning);
        bool sending = false;
        void SelectTarget(bool allowLease)
        {
            lease.IsEnabled = allowLease;
            if (!allowLease) lease.IsChecked = false;
            dialog.IsPrimaryButtonEnabled = true;
            warning.Visibility = Visibility.Collapsed;
        }
        upstream.Checked += (_, _) => SelectTarget(true);
        create.Checked += (_, _) => SelectTarget(false);
        dialog.Closing += (_, args) => args.Cancel = sending;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            if (sending || !dialog.IsPrimaryButtonEnabled) return;
            var target = upstream.IsChecked == true ? PushDestination.Upstream : PushDestination.CreateSameName;
            sending = true;
            dialog.IsPrimaryButtonEnabled = scroller.IsEnabled = false;
            try
            {
                await current.Push(plan, target, tags.IsChecked == true, lease.IsChecked == true);
                sending = false;
                dialog.Hide();
            }
            catch (Exception ex)
            {
                sending = false;
                dialog.IsPrimaryButtonEnabled = scroller.IsEnabled = true;
                SetSheetWarning(warning, message, ex.Message);
            }
        };
        await dialog.ShowAsync();
        await Load(current);
    }

    private static CheckBox PushAfterCommitOption() => new()
    {
        Content = T("提交后选择推送目标", "Choose push destination after commit")
    };
}
