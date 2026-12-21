using System.IO;
using System.Windows;
using System.Windows.Controls;
using EdgeBar.Core;

namespace EdgeBar;

internal static class DataStartup
{
    public static bool Load()
    {
        while (true)
        {
            if (!DataHome.TryLoad(out var error))
            {
                if (Retry(DataHome.PlacePath, error)) continue;
                return false;
            }
            if (DataHome.Places.Root is not { } root) return true;
            try
            {
                if ((File.GetAttributes(root) & FileAttributes.Directory) != 0) return true;
            }
            catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException or DriveNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (Retry(root, ex)) continue;
                return false;
            }
            var dialog = new DataUnavailableDialog(root);
            dialog.ShowModal();
            switch (dialog.Choice)
            {
                case DataUnavailableDialog.Answer.Retry: continue;
                case DataUnavailableDialog.Answer.Default:
                    try { DataHome.Save(DataHome.Places with { Root = null }); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        if (Retry(DataHome.PlacePath, ex, saving: true)) continue;
                        return false;
                    }
                    return true;
                default: return false;
            }
        }
    }

    private static bool Retry(string path, Exception error, bool saving = false)
    {
        Loc.Use(Loc.SystemLanguage());
        string reason = error is InvalidDataException
            ? Loc.S("datastartup.the_data_location_file_is_damaged")
            : DataMove.Reason(error) switch
            {
                DataMove.Denied => saving
                    ? Loc.S("datastartup.you_do_not_have_write_access")
                    : Loc.S("datastartup.you_do_not_have_read_access_2"),
                DataMove.InUse => Loc.S("datastartup.another_program_is_using_the_file"),
                _ => error.Message,
            };
        string title = saving ? Loc.S("datastartup.could_not_save_the_data_location")
            : Loc.S("datastartup.could_not_read_the_data_location");
        string text = Loc.S("datastartup.edgebar_cannot_start_the_data_location", reason, path);
        return MessageBox.Show(text, title, MessageBoxButton.RetryCancel, MessageBoxImage.Warning) == MessageBoxResult.Retry;
    }

    internal static string FolderProblem(Exception error) => DataMove.Reason(error) switch
    {
        DataMove.Denied => Loc.S("datastartup.you_do_not_have_read_access"),
        DataMove.Missing => Loc.S("datastartup.the_folder_or_drive_could_not"),
        _ => error.Message,
    };

    internal static async Task CheckParts(CancellationToken stop)
    {
        var parts = DataHome.Places.Parts;
        if (parts.Count == 0) return;
        var errors = await Task.Run(() => parts.Select(pair =>
            (pair.Key, pair.Value, Error: DataHome.FolderError(pair.Value))).Where(p => p.Error is not null).ToList());
        if (stop.IsCancellationRequested || errors.Count == 0) return;
        var details = string.Join("\n\n", errors.Select(p =>
            $"{SettingsWindow.PartName(p.Key)}\n{p.Value}\n{FolderProblem(p.Error!)} {SettingsWindow.PartPaused(p.Key)}"));
        MessageBox.Show(Loc.S("datastartup.some_data_folders_are_unavailable_their", details),
            "EdgeBar", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

}

internal sealed class DataUnavailableDialog : ControlDialog
{
    public enum Answer { Exit, Default, Retry }
    public Answer Choice { get; private set; } = Answer.Exit;

    public DataUnavailableDialog(string root) : base(SettingsTheme.System, LocalizedTitle())
    {
        ShowInTaskbar = true;
        string drive = Path.GetPathRoot(root) ?? "";
        bool noDrive = drive.Length > 0 && !Directory.Exists(drive);
        Add(noDrive
            ? Loc.T($"EdgeBar 的数据保存在 {root}，但现在找不到 {drive.TrimEnd('\\').TrimEnd(':')} 盘，可能是移动硬盘没有接入或网络位置没有连接。为避免在别处生成一份空白数据，EdgeBar 暂不启动。",
                $"EdgeBar keeps its data in {root}, but drive {drive.TrimEnd('\\')} cannot be found now. A removable drive may be unplugged, or a network location disconnected. EdgeBar does not start, so that no empty data is made elsewhere.")
            : Loc.S("datastartup.edgebar_keeps_its_data_in_but", root), 14, 13, Palette.Primary);
        var notice = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 16, 0, 0), Background = UI.Brush(Palette.Inset) };
        notice.Child = Text(Loc.S("datastartup.with_use_the_default_place_edgebar", DataHome.Default, root), 12, Palette.Secondary);
        Body.Children.Add(notice);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        Button Make(string text, Answer answer, bool primary)
        {
            var button = new Button { Content = text, Style = (Style)FindResource(primary ? "ControlDialogPrimaryButton" : "ControlDialogButton"), Margin = new Thickness(10, 0, 0, 0) };
            button.Click += (_, _) => { Choice = answer; Close(); };
            buttons.Children.Add(button);
            return button;
        }
        var exit = Make(Loc.S("common.exit"), Answer.Exit, false); exit.IsCancel = true; exit.Margin = new Thickness(0);
        Make(Loc.S("datastartup.use_the_default_place"), Answer.Default, false);
        var retry = Make(Loc.S("datastartup.try_again"), Answer.Retry, true);
        Body.Children.Add(buttons);
        Content = new Border { Background = UI.Brush(Palette.Surface), Padding = new Thickness(28, 24, 28, 24), Child = Body };
        Loaded += (_, _) => retry.Focus();
    }

    private static string LocalizedTitle()
    {
        Loc.Use(Loc.SystemLanguage());
        return Loc.S("datastartup.the_data_folder_cannot_be_reached");
    }
}
