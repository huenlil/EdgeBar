using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private bool _dataOpen;

    internal static string PartName(DataPart part) => part switch
    {
        DataPart.Agenda => Loc.S("settingsdata.events_to_dos_and_notes"),
        DataPart.Shelf => Loc.S("settingsdata.clipboard_history_and_file_transfer"),
        DataPart.Notices => Loc.S("settingsdata.notice_history"),
        DataPart.Updates => Loc.S("settingsdata.update_downloads"),
        DataPart.Themes => Loc.S("settingsbackup.custom_themes"),
        _ => Loc.S("settingsdata.settings_backups"),
    };

    internal static string PartPaused(DataPart part) => part switch
    {
        DataPart.Agenda => Loc.S("settingsdata.the_planner_is_not_read_or"),
        DataPart.Shelf => Loc.S("settingsdata.the_clipboard_history_is_not_saved"),
        DataPart.Notices => Loc.S("settingsdata.the_notice_history_is_not_saved"),
        DataPart.Updates => Loc.S("settingsdata.updates_cannot_be_downloaded_for_now"),
        DataPart.Themes => Loc.S("settingsdata.custom_themes_cannot_be_read_for"),
        _ => Loc.S("settingsdata.importing_settings_is_refused_as_no"),
    };

    private void DataStorage()
    {
        SectionTitle(Loc.S("settingsdata.data_storage"));
        string root = DataHome.Root;
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 12, 10) };
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        var title = TextLine(Loc.S("settingsdata.data_folder"), 13, TextPrimary, FontWeights.SemiBold); title.VerticalAlignment = VerticalAlignment.Center;
        heading.Children.Add(title);
        var details = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        Button? arrow = null;
        void Show(bool open) { _dataOpen = open; details.Visibility = open ? Visibility.Visible : Visibility.Collapsed; if (arrow is not null) PointArrow(arrow, open); }
        arrow = ChevronButton(Loc.S("settingsdata.where_each_part_is_kept"), () => Show(!_dataOpen));
        arrow.Margin = new Thickness(2, 0, 0, 0); heading.Children.Add(arrow);
        labels.Children.Add(heading);
        var where = TextLine(root, 12, TextSecondary); where.TextWrapping = TextWrapping.Wrap; where.Margin = new Thickness(0, 2, 0, 0);
        labels.Children.Add(where);
        if (DataHome.Places.Leftover is { } leftover) labels.Children.Add(LeftoverLine(leftover));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Button Outline(string text, Action action) { var button = ActionButton(text, action); button.Style = (Style)FindResource("SettingsOutlineButton"); button.Margin = new Thickness(8, 0, 0, 0); return button; }
        var change = Outline(Loc.S("settingsdata.change_2"), () => ChangeData(null)); change.Margin = new Thickness(0);
        buttons.Children.Add(change);
        buttons.Children.Add(Outline(Loc.S("common.open"), () => OpenDataFolder(root)));
        var back = Outline(Loc.S("settingsdata.use_default"), () => AskDataMove(null, DataHome.Default));
        back.IsEnabled = DataHome.Moved;
        buttons.Children.Add(back);

        var header = new Grid { MinHeight = 44, Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(labels); Grid.SetColumn(buttons, 1); header.Children.Add(buttons);

        var intro = TextLine(Loc.S("settingsdata.the_data_folder_holds_the_settings"), 12, TextSecondary);
        intro.TextWrapping = TextWrapping.Wrap; intro.Margin = new Thickness(0, 10, 0, 0);
        details.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
        details.Children.Add(intro);
        var partsTitle = TextLine(Loc.S("settingsdata.where_each_part_is_kept_2"), 12, TextSecondary); partsTitle.Margin = new Thickness(0, 14, 0, 4);
        details.Children.Add(partsTitle);
        var sizes = new Dictionary<DataPart, TextBlock>();
        var problems = new Dictionary<DataPart, TextBlock>();
        var opens = new Dictionary<DataPart, Button>();
        foreach (var part in Enum.GetValues<DataPart>())
        {
            details.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            details.Children.Add(PartRow(part, sizes, problems, opens));
        }

        var row = new StackPanel(); row.Children.Add(header); row.Children.Add(details);
        header.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is not Button) { Show(!_dataOpen); e.Handled = true; } };
        Show(_dataOpen);
        Group(row);

        var places = DataHome.Places;
        _ = Task.Run(() =>
        {
            long total = FolderSize(root, null);
            var parts = Enum.GetValues<DataPart>().ToDictionary(part => part, part =>
            {
                string folder = places.Parts.TryGetValue(part, out var apart) ? apart : root;
                var error = DataHome.FolderError(folder);
                return (Error: error, Size: error is null ? FolderSize(folder, DataHome.Names(part)) : -1);
            });
            return (total, parts);
        }).ContinueWith(task =>
        {
            if (!task.IsCompletedSuccessfully) return;
            var (total, parts) = task.Result;
            where.Text = total >= 0 ? root + " · " + Loc.S("settingsdata.text") + DataMoveWindow.Size(total) + Loc.S("settingsdata.used") : root;
            foreach (var (part, (error, size)) in parts)
            {
                if (sizes.TryGetValue(part, out var text) && size >= 0) text.Text += " · " + DataMoveWindow.Size(size);
                if (error is not null && problems.TryGetValue(part, out var problem))
                {
                    problem.Text = DataStartup.FolderProblem(error) + " " + PartPaused(part);
                    problem.Visibility = Visibility.Visible;
                    if (opens.TryGetValue(part, out var open)) { open.Content = Loc.S("common.retry"); AutomationProperties.SetName(open, Loc.S("common.retry") + " " + PartName(part)); open.Tag = "retry"; }
                }
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private FrameworkElement PartRow(DataPart part, Dictionary<DataPart, TextBlock> sizes, Dictionary<DataPart, TextBlock> problems, Dictionary<DataPart, Button> opens)
    {
        bool apart = DataHome.KeptApart(part);
        string folder = DataHome.Folder(part);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 12, 8) };
        labels.Children.Add(TextLine(PartName(part), 13, TextPrimary));
        var where = TextLine(apart ? folder : Loc.S("settingsdata.follows_the_data_folder"), 12, TextSecondary); where.TextWrapping = TextWrapping.Wrap;
        labels.Children.Add(where); sizes[part] = where;
        var problem = TextLine("", 12, _palette.Negative); problem.TextWrapping = TextWrapping.Wrap; problem.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Polite);
        labels.Children.Add(problem); problems[part] = problem;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var change = ActionButton(Loc.S("settingsdata.change_2"), () => ChangeData(part)); change.Style = (Style)FindResource("SettingsOutlineButton");
        AutomationProperties.SetName(change, Loc.S("settingsdata.change") + " " + PartName(part));
        buttons.Children.Add(change);
        if (apart)
        {
            Button? open = null;
            open = ActionButton(Loc.S("common.open"), () => { if ("retry".Equals(open!.Tag)) ShowPage(7); else OpenDataFolder(folder); });
            open.Style = (Style)FindResource("SettingsOutlineButton"); open.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetName(open, Loc.S("common.open") + " " + PartName(part));
            buttons.Children.Add(open); opens[part] = open;
        }
        var back = ActionButton(Loc.S("settingsdata.use_default"), () => AskDataMove(part, DataHome.Root));
        back.Style = (Style)FindResource("SettingsOutlineButton"); back.Margin = new Thickness(8, 0, 0, 0); back.IsEnabled = apart;
        AutomationProperties.SetName(back, Loc.S("settingsdata.use_default") + " " + PartName(part));
        buttons.Children.Add(back);
        var row = new Grid { MinHeight = 44 };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(labels); Grid.SetColumn(buttons, 1); row.Children.Add(buttons);
        return row;
    }

    private FrameworkElement LeftoverLine(DataLeftover leftover)
    {
        var line = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = UI.Brush(_palette.Caution) };
        var text = TextLine(Loc.T($"原位置还有 {leftover.Files.Count} 个文件未删除", $"{leftover.Files.Count} {(leftover.Files.Count == 1 ? "file" : "files")} could not be deleted from the old place"), 12, TextSecondary);
        line.Children.Add(new MarkedLine(dot, text, 7));
        Button Link(string label, Action action)
        {
            var button = ActionButton(label, action); button.Style = (Style)FindResource("SettingsLink"); button.Margin = new Thickness(10, 0, 0, 0); button.FontSize = 12;
            return button;
        }
        line.Children.Add(Link(Loc.S("settingsdata.details"), () => ShowLeftover(null)));
        line.Children.Add(Link(Loc.S("settingsdata.delete_again"), () => _ = DeleteLeftoverAsync(null)));
        return line;
    }

    private static bool Reachable(string folder)
    {
        try { return Directory.Exists(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static long FolderSize(string folder, IReadOnlyList<string>? names)
    {
        try { return DataMove.List(folder, DataMove.Entries(folder, names, DataHome.StaysHome)).Files.Sum(file => file.Length); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return -1; }
    }

    private void OpenDataFolder(string folder)
    {
        if (!Reachable(folder)) { SaveStatus(Loc.S("settingsdata.the_folder_cannot_be_reached"), true); return; }
        OpenFolder(folder);
    }

    private void ChangeData(DataPart? part) => AskDataMove(part, part is { } p ? DataHome.Folder(p) : DataHome.Root);

    private sealed record DataCheck(bool Ok, string Text);
    private sealed record DataTarget(List<DataCheck> Checks, bool Existing, DateTime? Saved, long ExistingSize);

    private static DataTarget CheckDataTarget(DataPart? part, string from, string to)
    {
        var checks = new List<DataCheck>();
        var names = part is { } p ? DataHome.Names(p) : null;
        long need = FolderSize(from, names);
        if (DataHome.Same(from, to)) checks.Add(new(false, Loc.S("settingsdata.the_data_is_already_here")));
        long? free = Native.DiskSpace.FreeFor(to);
        string drive = Path.GetPathRoot(to)?.TrimEnd('\\') ?? to;
        string named = drive.Length == 2 && drive[1] == ':' ? drive[..1] + " 盘" : drive;
        if (free is null) checks.Add(new(false, Loc.T($"找不到 {named}", $"{drive} cannot be found")));
        else
        {
            bool room = free >= need + 16L * 1024 * 1024;
            string sizes = Loc.T($"需要 {DataMoveWindow.Size(Math.Max(need, 0))}，{named}剩余 {DataMoveWindow.Size(free.Value)}",
                $"{DataMoveWindow.Size(Math.Max(need, 0))} needed, {DataMoveWindow.Size(free.Value)} free on {drive}");
            checks.Add(new(room, (room ? Loc.S("settingsdata.free_space") : Loc.S("settingsdata.not_enough_space")) + sizes));
        }
        checks.Add(Writable(to));
        bool there = Reachable(to);
        if (!there) checks.Add(new(true, Loc.S("settingsdata.the_folder_does_not_exist_the")));
        else if (part is null)
            checks.Add(DataHome.CanHoldData(to) ? new(true, Loc.S("settingsdata.the_folder_is_empty_or_holds"))
                : new(false, Loc.S("settingsdata.the_folder_holds_other_files_everything")));
        checks.Add(Overlap(part, from, to));
        string install = AppContext.BaseDirectory;
        bool linked = false;
        try { linked = there && (new DirectoryInfo(to).Attributes & FileAttributes.ReparsePoint) != 0; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (linked) checks.Add(new(false, Loc.S("settingsdata.this_folder_is_a_link_and")));
        else if (DataHome.Same(to, install)) checks.Add(new(false, Loc.S("settingsdata.edgebar_s_install_folder_itself_cannot")));
        else if (part is null && DataHome.Within(install, to)) checks.Add(new(false, Loc.S("settingsdata.a_folder_that_holds_edgebar_s")));
        else checks.Add(new(true, Loc.S("settingsdata.not_a_link_and_not_edgebar")));

        bool existing = false; DateTime? saved = null; long existingSize = 0;
        try
        {
            if (!DataHome.Same(from, to) && Directory.Exists(to))
            {
                if (part is { } kept) existing = DataHome.Names(kept).Any(name => File.Exists(Path.Combine(to, name)) || Directory.Exists(Path.Combine(to, name)));
                else existing = DataMove.Entries(to, null, DataHome.StaysHome).Count > 0;
                if (existing)
                {
                    existingSize = Math.Max(0, FolderSize(to, names));
                    string settings = Path.Combine(to, "settings.json");
                    if (part is null && File.Exists(settings)) saved = File.GetLastWriteTime(settings);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new(checks, existing, saved, existingSize);
    }

    private static DataCheck Overlap(DataPart? part, string from, string to)
    {
        var folders = new List<(string Folder, string Name)>();
        if (part is null)
        {
            folders.Add((from, Loc.S("settingsdata.the_current_data_folder")));
            foreach (var (apart, folder) in DataHome.Places.Parts) folders.Add((folder, Loc.T($"“{PartName(apart)}”单独设置的位置", $"the folder the {PartName(apart).ToLowerInvariant()} are kept in")));
        }
        else if (!DataHome.Same(to, DataHome.Root)) folders.Add((DataHome.Root, Loc.S("settingsdata.the_data_folder")));
        foreach (var (folder, name) in folders)
        {
            if (DataHome.Same(folder, from) && DataHome.Same(to, from)) continue;
            if (DataHome.Same(to, folder)) return new(false, Loc.S("settingsdata.the_new_place_is", name));
            if (DataHome.Within(to, folder)) return new(false, Loc.S("settingsdata.the_new_place_is_inside", name));
            if (DataHome.Within(folder, to)) return new(false, Loc.S("settingsdata.the_new_place_holds", name));
        }
        return new(true, part is null
            ? DataHome.Places.Parts.Count > 0 ? Loc.S("settingsdata.neither_inside_the_current_data_folder_2")
                : Loc.S("settingsdata.neither_inside_the_current_data_folder")
            : Loc.S("settingsdata.neither_inside_the_data_folder_nor"));
    }

    private static DataCheck Writable(string to)
    {
        string? had = null;
        try
        {
            had = Native.DiskSpace.Existing(to);
            Directory.CreateDirectory(to);
            string probe = Path.Combine(to, ".edgebar-write-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return new(true, Loc.S("settingsdata.can_be_written_to"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(false, ex is UnauthorizedAccessException ? Loc.S("settingsdata.cannot_be_written_to_access_denied") : Loc.S("settingsdata.cannot_be_written_to") + ex.Message.Trim().TrimEnd('.', '。'));
        }
        finally
        {
            if (had is not null)
                for (string? at = to; at is not null && !DataHome.Same(at, had); at = Path.GetDirectoryName(at)) DataMove.RemoveIfEmpty(at);
        }
    }

    private static string? DataTargetPath(DataPart? part, string text)
    {
        string? to = DataHome.FullPath(text);
        return to is not null && part is not null && DataHome.Same(to, DataHome.Root) ? DataHome.Root : to;
    }

    private void AskDataMove(DataPart? part, string chosen)
    {
        string from = part is { } p ? DataHome.Folder(p) : DataHome.Root;
        string title = part is { } named ? Loc.T($"更改{PartName(named)}的位置", $"Move the {PartName(named).ToLowerInvariant()}") : Loc.S("settingsdata.change_the_data_folder");
        var shell = SyncDialog(title, 480);
        shell.Window.UseLayoutRounding = true;
        var body = shell.Body;
        FrameworkElement PathBox(string label, string path)
        {
            var box = new StackPanel { Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 14, 0, 0) };
            box.Children.Add(TextLine(label, 12, TextSecondary));
            var value = TextLine(path, 12.5, TextPrimary); value.TextWrapping = TextWrapping.Wrap;
            box.Children.Add(new Border { Background = UI.Brush(_palette.Inset), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 6, 0, 0), Child = value });
            return box;
        }
        body.Children.Add(PathBox(Loc.S("settingsdata.now"), from));
        var newPlace = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        newPlace.Children.Add(TextLine(Loc.S("settingsdata.new_place"), 12, TextSecondary));
        var input = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 33, FontSize = 12.5, Padding = new Thickness(9, 0, 9, 0),
            Text = DataTargetPath(part, chosen) ?? chosen };
        AutomationProperties.SetName(input, Loc.S("settingsdata.new_place"));
        var browse = ActionButton(Loc.S("settingsdata.browse"), () => { }); browse.Style = (Style)FindResource("SettingsOutlineButton"); browse.Margin = new Thickness(8, 0, 0, 0);
        AutomationProperties.SetName(browse, Loc.S("settingsdata.browse_for_the_new_place"));
        var inputRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        inputRow.ColumnDefinitions.Add(new ColumnDefinition()); inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inputRow.Children.Add(input); Grid.SetColumn(browse, 1); inputRow.Children.Add(browse);
        newPlace.Children.Add(inputRow);
        body.Children.Add(newPlace);
        var checks = new StackPanel();
        var checkCard = new Border { Background = UI.Brush(_palette.Inset), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 14, 0, 0), Child = checks };
        AutomationProperties.SetLiveSetting(checks, AutomationLiveSetting.Polite);
        body.Children.Add(checkCard);
        var keep = new CheckBox { Content = TextLine(Loc.S("settingsdata.keep_the_files_in_the_old"), 12.5, TextPrimary), Margin = new Thickness(0, 14, 0, 0), IsChecked = false };
        body.Children.Add(keep);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = ActionButton(Loc.S("common.cancel"), shell.Window.Close); cancel.Style = (Style)FindResource("SettingsOutlineButton");
        var go = ActionButton(Loc.S("settingsdata.move_and_restart"), () => { }, true); go.Margin = new Thickness(8, 0, 0, 0); go.IsEnabled = false;
        buttons.Children.Add(cancel); buttons.Children.Add(go);
        body.Children.Add(buttons);
        DataTarget? target = null;
        string? to = null;
        int round = 0;
        go.Click += (_, _) =>
        {
            if (target is null || to is null) return;
            var request = new DataMoveRequest { Kind = part is null ? "root" : "part", Part = part, From = from, To = to, KeepOld = keep.IsChecked == true, Mode = "move", Theme = S.Theme.ToString(), Language = S.Language };
            if (target.Existing) AskExisting(shell, part, request, target);
            else StartDataMove(shell.Window, request);
        };
        void Check()
        {
            int mine = ++round;
            target = null; go.IsEnabled = false;
            checks.Children.Clear();
            to = DataTargetPath(part, input.Text);
            if (to is null)
            {
                checks.Children.Add(CheckLine(new(false, Loc.S("settingsdata.enter_a_full_folder_path_such"))));
                return;
            }
            if (DataHome.Same(to, from))
            {
                var hint = TextLine(Loc.S("settingsdata.type_the_new_place_or_choose"), 12, TextSecondary);
                hint.TextWrapping = TextWrapping.Wrap; checks.Children.Add(hint);
                return;
            }
            checks.Children.Add(TextLine(Loc.S("settingsdata.checking_the_new_place"), 12, TextSecondary));
            string place = to;
            _ = Task.Run(() => CheckDataTarget(part, from, place)).ContinueWith(task =>
            {
                if (mine != round) return;
                checks.Children.Clear();
                if (!task.IsCompletedSuccessfully) { checks.Children.Add(CheckLine(new(false, Loc.S("settingsdata.the_new_place_could_not_be")))); return; }
                target = task.Result;
                foreach (var check in target.Checks) checks.Children.Add(CheckLine(check));
                go.IsEnabled = target.Checks.All(check => check.Ok);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        var typing = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        typing.Tick += (_, _) => { typing.Stop(); Check(); };
        input.TextChanged += (_, _) =>
        {
            round++; target = null; go.IsEnabled = false;
            typing.Stop(); typing.Start();
        };
        input.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { typing.Stop(); Check(); e.Handled = true; } };
        browse.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = part is { } chosenPart ? Loc.T($"选择{PartName(chosenPart)}的位置", $"Choose where to keep the {PartName(chosenPart).ToLowerInvariant()}") : Loc.S("settingsdata.choose_the_data_folder"),
            };
            if (DataHome.FullPath(input.Text) is { } typed && Native.DiskSpace.Existing(typed) is { } near) dialog.InitialDirectory = near;
            if (dialog.ShowDialog(shell.Window) != true) return;
            input.Text = dialog.FolderName;
            input.CaretIndex = input.Text.Length;
            typing.Stop(); Check();
        };
        shell.Window.Closed += (_, _) => typing.Stop();
        Check();
        shell.Window.ShowModal();
    }

    private FrameworkElement CheckLine(DataCheck check)
    {
        var mark = new System.Windows.Shapes.Path { Width = 14, Height = 14, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Data = Geometry.Parse(check.Ok ? "M 3,7.1 L 5.6,9.7 L 11,4.3" : "M 4,4 L 10,10 M 10,4 L 4,10"),
            Stroke = UI.Brush(check.Ok ? _palette.Positive : _palette.Negative) };
        var text = TextLine(check.Text, 12, check.Ok ? TextPrimary : _palette.Negative); text.TextWrapping = TextWrapping.Wrap;
        return new MarkedLine(mark, text, 8) { Margin = new Thickness(0, 3, 0, 3) };
    }

    private void AskExisting(SyncDialogShell shell, DataPart? part, DataMoveRequest request, DataTarget target)
    {
        string title = part is null ? Loc.S("settingsdata.the_new_place_already_has_edgebar") : Loc.S("settingsdata.the_new_place_already_has_this");
        var body = new StackPanel();
        string what = target.Saved is { } saved
            ? Loc.S("settingsdata.already_holds_edgebar_data_settings_last", request.To, saved, DataMoveWindow.Size(target.ExistingSize))
            : Loc.S("settingsdata.already_holds_data_in_all", request.To, DataMoveWindow.Size(target.ExistingSize));
        var intro = TextLine(what, 12.5, TextPrimary); intro.TextWrapping = TextWrapping.Wrap; body.Children.Add(intro);
        var legend = TextLine(Loc.S("settingsdata.which_data_to_use"), 12, TextSecondary); legend.Margin = new Thickness(0, 14, 0, 8); body.Children.Add(legend);
        RadioButton Option(string head, string detail, bool chosen)
        {
            var content = new StackPanel();
            content.Children.Add(TextLine(head, 13, TextPrimary, FontWeights.SemiBold));
            var line = TextLine(detail, 12, TextSecondary); line.TextWrapping = TextWrapping.Wrap; content.Children.Add(line);
            var option = new RadioButton { Content = content, IsChecked = chosen, GroupName = "DataExisting", Margin = new Thickness(0, 0, 0, 10), VerticalContentAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(option, head);
            body.Children.Add(option);
            return option;
        }
        var use = Option(Loc.S("settingsdata.use_the_data_in_the_new"), Loc.S("settingsdata.the_current_data_is_not_moved"), true);
        string aside = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(request.To)) + $".replaced-{DateTime.Now:yyyyMMdd}";
        Option(Loc.S("settingsdata.replace_it_with_the_current_data"), part is null
            ? Loc.S("settingsdata.the_data_in_the_new_place", aside)
            : Loc.S("settingsdata.this_part_s_data_in_the", DateTime.Now), false);
        var restart = TextLine(Loc.S("settingsdata.either_way_edgebar_restarts"), 12, TextSecondary); restart.Margin = new Thickness(0, 4, 0, 0); body.Children.Add(restart);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = ActionButton(Loc.S("common.cancel"), shell.Window.Close); cancel.Style = (Style)FindResource("SettingsOutlineButton");
        var go = ActionButton(Loc.S("settingsdata.continue"), () => StartDataMove(shell.Window, request with { Mode = use.IsChecked == true ? "use" : "replace" }), true);
        go.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(cancel); buttons.Children.Add(go); body.Children.Add(buttons);
        shell.Window.Title = title;
        shell.Window.Content = SyncDialogFrame(title, body, shell.Window.Close);
    }

    private void StartDataMove(Window dialog, DataMoveRequest request)
    {
        if (!DataMover.Start(request))
        {
            dialog.Close();
            SaveStatus(Loc.S("settingsdata.the_move_could_not_start_the"), true);
            return;
        }
        dialog.Close();
        _app.ExitApplication();
    }

    internal void ShowDataMoveResult(DataMoveResult result)
    {
        _dataOpen = result.Kind == "part";
        ShowPage(7);
        if (!result.Ok) ShowMoveFailed(result);
        else if (DataHome.Places.Leftover is not null) ShowLeftover(result);
    }

    private static string MoveReason(DataMoveResult result)
    {
        string file = result.File;
        string drive = Path.GetPathRoot(result.To)?.TrimEnd('\\') ?? "";
        string named = drive.Length == 2 && drive[1] == ':' ? drive[..1] + " 盘" : drive;
        return result.Reason switch
        {
            DataMove.DiskFull => Loc.T($"{named}空间不足。", $"{drive} is full.") + (result.Needed > 0 ? Loc.S("settingsdata.about_more_is_needed", DataMoveWindow.Size(result.Needed)) : "")
                + (file.Length > 0 ? Loc.S("settingsdata.failed_at", file) : ""),
            DataMove.InUse => Loc.S("settingsdata.a_file_is_in_use_by", file),
            DataMove.Denied => Loc.S("settingsdata.access_denied_2", (file.Length > 0 ? file : result.To)),
            DataMove.Missing => Loc.S("settingsdata.the_new_place_cannot_be_found"),
            DataMove.Mismatch => Loc.S("settingsdata.a_copy_does_not_match_its", file),
            DataMove.Exists => Loc.S("settingsdata.the_new_place_already_has_a", file),
            "busy" => Loc.S("settingsdata.edgebar_did_not_close_within_60"),
            "source-unavailable" => Loc.S("settingsdata.cannot_read_the_original_folder_check", file),
            _ => result.Detail.Length > 0 ? result.Detail : Loc.S("settingsdata.something_unexpected_went_wrong"),
        };
    }

    private void ShowMoveFailed(DataMoveResult result)
    {
        string title = Loc.S("settingsdata.the_move_failed_the_data_stays");
        var shell = SyncDialog(title, 480);
        var body = shell.Body;
        var first = TextLine(Loc.S("settingsdata.edgebar_goes_on_using_the_data", result.From), 12.5, TextPrimary);
        first.TextWrapping = TextWrapping.Wrap; body.Children.Add(first);
        var reason = new StackPanel();
        reason.Children.Add(TextLine(Loc.S("settingsdata.why"), 11.5, _palette.Negative));
        string why = MoveReason(result);
        var whyText = TextLine(why, 12.5, TextPrimary); whyText.TextWrapping = TextWrapping.Wrap; whyText.Margin = new Thickness(0, 2, 0, 0);
        reason.Children.Add(whyText);
        body.Children.Add(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 14, 0, 0),
            Background = UI.Brush(_palette.Dark ? "#3A2024" : "#FBEDEE"), Child = reason });
        string copied = result.Copied == 0 || result.Mode == "use" ? "" : result.UndoLeft > 0
            ? Loc.S("settingsdata.copied_files_could_not_be_deleted", result.To, result.UndoLeft)
            : Loc.S("settingsdata.the_files_copied_to_were_deleted", result.To);
        if (copied.Length > 0) { var note = TextLine(copied, 12, TextSecondary); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 14, 0, 0); body.Children.Add(note); }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var copy = ActionButton(Loc.S("settingsdata.copy_the_details"), () =>
        {
            try { Clipboard.SetText($"{title}\n{why}\n{result.From} → {result.To}\n{result.Reason} {result.File} {result.Detail}".Trim()); } catch (System.Runtime.InteropServices.COMException) { }
        });
        copy.Style = (Style)FindResource("SettingsOutlineButton");
        var ok = ActionButton(Loc.S("settingsdata.ok"), shell.Window.Close, true); ok.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(copy); buttons.Children.Add(ok); body.Children.Add(buttons);
        shell.Window.ShowModal();
    }

    private static string LeftoverReason(string reason) => reason switch
    {
        DataMove.InUse => Loc.S("settingsdata.in_use_by_another_program"),
        DataMove.Denied => Loc.S("settingsdata.access_denied"),
        DataMove.Missing => Loc.S("settingsdata.not_found"),
        _ => Loc.S("settingsdata.could_not_be_deleted"),
    };

    private void ShowLeftover(DataMoveResult? result)
    {
        if (DataHome.Places.Leftover is not { } leftover) return;
        string title = Loc.S("settingsdata.moved_some_files_stay_in_the");
        var shell = SyncDialog(title, 480);
        var body = shell.Body;
        long size = leftover.Files.Sum(file => { try { var info = new FileInfo(Path.Combine(leftover.Folder, file.Path)); return info.Exists ? info.Length : 0; } catch (Exception) { return 0; } });
        string now = result?.Kind == "part" && result.Part is { } part ? DataHome.Folder(part) : DataHome.Root;
        var intro = TextLine(Loc.S("settingsdata.edgebar_now_uses_files_in_could", now, leftover.Folder, leftover.Files.Count, DataMoveWindow.Size(size)), 12.5, TextPrimary);
        intro.TextWrapping = TextWrapping.Wrap; body.Children.Add(intro);
        var list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var file in leftover.Files.Take(8))
        {
            var row = new Grid { MinHeight = 30 };
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = TextLine(file.Path, 12, TextPrimary); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center; name.ToolTip = file.Path;
            var why = TextLine(LeftoverReason(file.Reason), 12, TextSecondary); why.VerticalAlignment = VerticalAlignment.Center; why.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(why, 1); row.Children.Add(name); row.Children.Add(why);
            list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            list.Children.Add(row);
        }
        if (leftover.Files.Count > 8)
        {
            list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            var more = TextLine(Loc.S("settingsdata.more", leftover.Files.Count - 8), 12, TextSecondary); more.Margin = new Thickness(0, 6, 0, 0); list.Children.Add(more);
        }
        body.Children.Add(list);
        var note = TextLine(Loc.S("settingsdata.these_files_are_no_longer_used"), 12, TextSecondary);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 12, 0, 0); body.Children.Add(note);
        var status = TextLine("", 12, _palette.Negative); status.TextWrapping = TextWrapping.Wrap; status.Margin = new Thickness(0, 8, 0, 0); status.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        body.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var open = ActionButton(Loc.S("settingsdata.open_the_old_place"), () => OpenDataFolder(leftover.Folder)); open.Style = (Style)FindResource("SettingsOutlineButton");
        var later = ActionButton(Loc.S("settingsdata.later"), shell.Window.Close); later.Style = (Style)FindResource("SettingsOutlineButton"); later.Margin = new Thickness(8, 0, 0, 0);
        Button? again = null;
        again = ActionButton(Loc.S("settingsdata.delete_again"), async () =>
        {
            again!.IsEnabled = false;
            int left = await DeleteLeftoverAsync(null);
            if (left == 0) shell.Window.Close();
            else { status.Text = Loc.S("settingsdata.files_still_cannot_be_deleted", left); status.Visibility = Visibility.Visible; again.IsEnabled = true; }
        }, true);
        again.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(open); buttons.Children.Add(later); buttons.Children.Add(again); body.Children.Add(buttons);
        shell.Window.ShowModal();
    }

    private async Task<int> DeleteLeftoverAsync(Action? done)
    {
        if (DataHome.Places.Leftover is not { } leftover) return 0;
        var left = await Task.Run(() => DataMove.DeleteAgain(leftover));
        try { DataHome.Save(DataHome.Places with { Leftover = left.Count > 0 ? leftover with { Files = left } : null }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (_page == 7) ShowPage(7);
        done?.Invoke();
        return left.Count;
    }
}
