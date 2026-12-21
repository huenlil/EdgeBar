using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private static string BackupFilter => Loc.S("settingsbackup.file_filter");

    private void BackupSettings()
    {
        SectionTitle(Loc.S("settingsbackup.backup"));
        Button Action(string text, Action action) { var button = ActionButton(text, action); button.Style = (Style)FindResource("SettingsOutlineButton"); return button; }
        Group(Row(Loc.S("settingsbackup.export_settings"), Action(Loc.S("settingsagenda.export"), ExportBackup)),
            Row(Loc.S("settingsbackup.import_settings"), Action(Loc.S("settingsagenda.import"), ImportBackup)),
            Row(Loc.S("settingsagenda.data_folder"), Action(Loc.S("common.open"), () => OpenFolder(_app.Store.DirectoryPath))));
    }

    private void OpenFolder(string folder, string? select = null)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string arguments = select is null ? "\"" + folder + "\"" : "/select,\"" + select + "\"";
            Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { SaveStatus(Loc.S("settingsbackup.the_folder_could_not_be_opened"), true); }
    }

    internal sealed record BackupExportParts(StackPanel Root, CheckBox? Themes, CheckBox? Sounds, CheckBox? Prices, CheckBox? Keys, TextBlock Status, Button Export);

    private BackupExportParts BackupExportView(int themes, int sounds, int prices, int keys, bool customScripts)
    {
        var root = new StackPanel();
        var intro = BackupText(Loc.S("settingsbackup.all_the_settings_are_exported_with"), TextPrimary);
        root.Children.Add(intro);
        var rows = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        CheckBox? Part(string title, string count, bool on)
        {
            var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = on };
            AutomationProperties.SetName(toggle, title);
            var subtitle = TextLine(count, 11.5, TextTertiary);
            if (rows.Children.Count > 0) rows.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            rows.Children.Add(Row(title, toggle, subtitle));
            return toggle;
        }
        var themeSwitch = themes > 0 ? Part(Loc.S("settingsbackup.custom_themes"), Loc.T($"{themes} 个", themes == 1 ? "1 theme" : $"{themes} themes"), true) : null;
        var soundSwitch = sounds > 0 ? Part(Loc.S("settingsbackup.imported_sounds"), Loc.T($"{sounds} 个文件", sounds == 1 ? "1 file" : $"{sounds} files"), true) : null;
        var priceSwitch = prices > 0 ? Part(Loc.S("settingsbackup.model_prices_added_by_hand"), Loc.T($"{prices} 个模型", prices == 1 ? "1 model" : $"{prices} models"), true) : null;
        var keySwitch = keys > 0 ? Part(Loc.S("settingsbackup.api_keys"), Loc.T($"{keys} 个来源", keys == 1 ? "1 source" : $"{keys} sources"), false) : null;
        if (rows.Children.Count > 0) root.Children.Add(rows);
        if (keySwitch is not null)
        {
            var warning = BackupText(Loc.S("settingsbackup.the_keys_are_written_to_the"), "#F0A6AA", 12);
            warning.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError");
            warning.Margin = new Thickness(0, 2, 0, 4);
            warning.Visibility = Visibility.Collapsed;
            keySwitch.Checked += (_, _) => warning.Visibility = Visibility.Visible;
            keySwitch.Unchecked += (_, _) => warning.Visibility = Visibility.Collapsed;
            root.Children.Add(warning);
        }
        var left = BackupText(Loc.S("settingsbackup.sign_ins_the_mailboxes_codes_included"), TextTertiary, 11.5);
        left.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(left);
        var agenda = BackupText(Loc.S("settingsbackup.events_to_dos_and_notes_are"), TextTertiary, 11.5);
        agenda.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(agenda);
        if (customScripts)
        {
            var scripts = BackupText(Loc.S("settingsbackup.the_scripts_of_custom_sources_are"), TextTertiary, 11.5);
            scripts.Margin = new Thickness(0, 4, 0, 0);
            root.Children.Add(scripts);
        }
        var status = BackupStatus();
        root.Children.Add(status);
        var export = BackupButton(Loc.S("settingsbackup.export"));
        root.Children.Add(export);
        return new(root, themeSwitch, soundSwitch, priceSwitch, keySwitch, status, export);
    }

    private StackPanel BackupExportedView(string path, Action? show = null)
    {
        var root = new StackPanel();
        root.Children.Add(BackupText(Loc.S("settingsbackup.exported_to"), TextPrimary));
        var file = BackupText(path, TextSecondary); file.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(file);
        var open = BackupButton(Loc.S("common.show_in_folder"), primary: false);
        if (show is not null) open.Click += (_, _) => show();
        root.Children.Add(open);
        return root;
    }

    private void ExportBackup()
    {
        int themes = ConfigBackup.ReadThemes(PanelTheme.Folder).Count, sounds = ConfigBackup.SoundsToExport(_app.SoundFolder, S).Count, prices = _app.Prices.ManualModels.Count, keys = _app.ReadKeys().Count;
        bool customScripts = S.Apps.Any(app => app.QuotaSource == ProviderId.Custom && app.Script.Trim().Length > 0);
        var shell = SyncDialog(Loc.S("settingsbackup.export_settings"));
        var view = BackupExportView(themes, sounds, prices, keys, customScripts);
        shell.Body.Children.Add(view.Root);
        view.Export.Click += (_, _) =>
        {
            bool withKeys = view.Keys?.IsChecked == true;
            var dialog = new SaveFileDialog { Title = Loc.S("settingsbackup.export_settings"), Filter = BackupFilter, DefaultExt = ConfigBackup.Extension, AddExtension = true,
                OverwritePrompt = true, FileName = ConfigBackup.FileName(DateTime.Today, withKeys) };
            if (dialog.ShowDialog(shell.Window) != true) return;
            try { App.WritePackage(dialog.FileName, _app.ExportContent(view.Themes?.IsChecked == true, view.Sounds?.IsChecked == true, view.Prices?.IsChecked == true, withKeys)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SetBackupStatus(view.Status, Loc.S("settingsbackup.the_file_could_not_be_written"));
                return;
            }
            string path = dialog.FileName;
            shell.Body.Children.Clear();
            shell.Body.Children.Add(BackupExportedView(path, () => OpenFolder(Path.GetDirectoryName(path)!, path)));
        };
        shell.Window.ShowModal();
    }

    internal sealed record BackupImportParts(StackPanel Root, IReadOnlyList<ComboBox> Displays, TextBlock Status, Button Import);

    private BackupImportParts BackupImportView(string fileName, BackupPackage package, IReadOnlyList<BackupDisplay> missing,
        IReadOnlyList<BackupDisplay> here, IReadOnlyList<string?> guesses, bool keptAgents = false)
    {
        var root = new StackPanel();
        var name = TextLine(fileName, 13, TextPrimary, FontWeights.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = fileName;
        root.Children.Add(name);
        var manifest = package.Manifest;
        string time = manifest.Exported.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        string origin = manifest.BeforeImport ? Loc.S("settingsbackup.saved_automatically_before_an_import", time)
            : manifest.Computer.Length > 0 ? Loc.S("settingsbackup.exported_on_edgebar", manifest.Computer, time, manifest.Version)
            : Loc.S("settingsbackup.exported_edgebar", time, manifest.Version);
        var from = TextLine(origin, 11.5, TextTertiary); from.Margin = new Thickness(0, 3, 0, 0); from.TextTrimming = TextTrimming.CharacterEllipsis;
        root.Children.Add(from);

        var settings = package.Settings;
        int profiles = Math.Max(1, settings.Profiles.Count), rules = settings.ProfileRules.Count, sources = settings.Apps.Count;
        var lines = new List<(string, string)>
        {
            (Loc.S("common.settings"), Loc.T($"{profiles} 套配置 · {rules} 条自动切换规则 · {sources} 个用量来源",
                $"{Plural(profiles, "profile")} · {Plural(rules, "switch rule")} · {Plural(sources, "source")}"))
        };
        int mailboxes = settings.MailAccounts.Count;
        if (mailboxes > 0)
        {
            int codes = settings.MailAccounts.Count(account => package.Keys.ContainsKey(account.Id));
            string count = Plural(mailboxes, "mailbox", "mailboxes");
            lines.Add((Loc.S("settingsbackup.mailboxes"), codes == 0 ? Loc.T($"{mailboxes} 个", count)
                : codes == mailboxes ? Loc.T($"{mailboxes} 个，含授权码与登录", count + ", with their codes and sign-ins")
                : Loc.T($"{mailboxes} 个，其中 {codes} 个含授权码与登录", $"{count}, {codes} with their codes and sign-ins")));
        }
        if (package.Themes.Count > 0) lines.Add((Loc.S("settingsbackup.custom_themes"), Loc.T($"{package.Themes.Count} 个", Plural(package.Themes.Count, "theme"))));
        if (package.Sounds.Count > 0) lines.Add((Loc.S("settingsbackup.sounds"), Loc.T($"{package.Sounds.Count} 个文件", Plural(package.Sounds.Count, "file"))));
        if (package.Prices.Count > 0) lines.Add((Loc.S("settingsbackup.model_prices"), Loc.T($"{package.Prices.Count} 个模型", Plural(package.Prices.Count, "model"))));
        int keyed = package.Keys.Keys.Count(id => settings.Entry(id) is not null);
        lines.Add((Loc.S("settingsbackup.api_keys"), keyed > 0 ? Loc.T($"{keyed} 个来源", Plural(keyed, "source")) : Loc.S("settingsbackup.none")));
        var table = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < lines.Count; i++)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = TextLine(lines[i].Item1, 12.5, TextSecondary); label.Margin = new Thickness(0, i == 0 ? 0 : 6, 16, 0);
            var value = BackupText(lines[i].Item2, TextPrimary); value.Margin = new Thickness(0, i == 0 ? 0 : 6, 0, 0);
            Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
            table.Children.Add(label); table.Children.Add(value);
        }
        root.Children.Add(table);

        var combos = new List<ComboBox>();
        if (missing.Count > 0)
        {
            var heading = TextLine(Loc.S("settingsbackup.displays"), 13, TextPrimary, FontWeights.SemiBold); heading.Margin = new Thickness(0, 20, 0, 0);
            root.Children.Add(heading);
            var note = BackupText(missing.Count == 1
                ? Loc.S("settingsbackup.this_display_from_the_file_was")
                : Loc.S("settingsbackup.these_displays_from_the_file_were"), TextSecondary);
            note.Margin = new Thickness(0, 4, 0, 4);
            root.Children.Add(note);
            var options = here.Select(d => d.Name).Append(Loc.S("settingsbackup.none_2")).ToList();
            for (int i = 0; i < missing.Count; i++)
            {
                var old = missing[i];
                string label = old.Name.Length > 0 ? old.Name : Loc.S("common.display");
                int start = guesses.ElementAtOrDefault(i) is { } guess && here.ToList().FindIndex(d => d.Id == guess) is >= 0 and var at ? at : options.Count - 1;
                var combo = new ComboBox { Width = 270, Style = (Style)FindResource("SettingsCombo"), ItemsSource = options, SelectedIndex = start };
                AutomationProperties.SetName(combo, label); PopupMotion.Attach(combo);
                combos.Add(combo);
                var row = DisplayLine(Row(label, combo)); row.MinHeight = 40;
                if (row.Children[0] is StackPanel { Children: [TextBlock text] }) { text.TextTrimming = TextTrimming.CharacterEllipsis; text.ToolTip = label; }
                root.Children.Add(row);
            }
        }

        var added = new List<(string Zh, string En)>();
        if (package.Themes.Count > 0) added.Add(("主题", "themes"));
        if (package.Sounds.Count > 0) added.Add(("提示音", "sounds"));
        if (package.Prices.Count > 0) added.Add(("单价", "prices"));
        string replaced = Loc.S("settingsbackup.the_settings_profiles_automatic_switch_r");
        var replace = BackupText(added.Count > 0
            ? replaced + Loc.T($"；{Joined(added.Select(a => a.Zh).ToList(), "和")}会加入这台电脑，同名的会被替换。",
                $". The {Joined(added.Select(a => a.En).ToList(), "and")} are added to those here, replacing any of the same name.")
            : replaced + Loc.S("common.text_6"), TextTertiary, 11.5);
        replace.Margin = new Thickness(0, 18, 0, 0);
        root.Children.Add(replace);
        if (keptAgents)
        {
            var local = BackupText(Loc.S("settingsbackup.which_agent_tools_are_turned_on"), TextTertiary, 11.5);
            local.Margin = new Thickness(0, 4, 0, 0);
            root.Children.Add(local);
        }
        var undo = BackupText(Loc.S("settingsbackup.the_current_settings_are_backed_up"), TextTertiary, 11.5);
        undo.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(undo);
        var status = BackupStatus();
        root.Children.Add(status);
        var import = BackupButton(Loc.S("settingsbackup.import"));
        root.Children.Add(import);
        return new(root, combos, status, import);
    }

    private static string Plural(int count, string noun, string? nouns = null) => count == 1 ? $"1 {noun}" : $"{count} {nouns ?? noun + "s"}";

    private static string Joined(IReadOnlyList<string> parts, string and)
        => parts.Count == 1 ? parts[0] : string.Join(Loc.S("common.text_4"), parts.Take(parts.Count - 1)) + Loc.T(and, " " + and + " ") + parts[^1];

    private (StackPanel Root, Button Choose) BackupProblemView(string fileName, string message)
    {
        var root = new StackPanel();
        var name = TextLine(fileName, 13, TextPrimary, FontWeights.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = fileName;
        root.Children.Add(name);
        var text = BackupText(message, "#F0A6AA"); text.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError"); text.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(text);
        var choose = BackupButton(Loc.S("settingsbackup.choose_another_file"), primary: false);
        root.Children.Add(choose);
        return (root, choose);
    }

    private static string BackupProblemText(Exception problem) => problem switch
    {
        BackupException { Problem: BackupProblem.Newer } newer => Loc.S("settingsbackup.this_file_was_exported_by_edgebar", newer.Version, ApplicationVersion.Parse(ApplicationVersion.Current).ToString(3)),
        BackupException => Loc.S("settingsbackup.this_is_not_a_edgebar_settings"),
        _ => Loc.S("settingsbackup.the_file_could_not_be_read")
    };

    private StackPanel BackupDoneView(string backupPath, IReadOnlyList<ImportNote> notes, Action? showBackup = null)
    {
        var root = new StackPanel();
        root.Children.Add(BackupText(notes.Count == 0 ? Loc.S("settingsbackup.the_settings_were_imported_nothing_else")
            : Loc.S("settingsbackup.the_settings_were_imported_a_few"), TextPrimary));
        foreach (var note in notes)
        {
            var text = BackupText(note.Text, TextPrimary); text.Margin = new Thickness(0, 14, 0, 0);
            root.Children.Add(text);
            if (note.Names.Count == 0) continue;
            var names = BackupText(string.Join(Loc.S("common.text_4"), note.Names), TextSecondary); names.Margin = new Thickness(0, 3, 0, 0);
            root.Children.Add(names);
        }
        var backup = BackupText(Loc.S("settingsbackup.the_settings_before_the_import_were"), TextTertiary, 11.5);
        backup.Margin = new Thickness(0, 18, 0, 0);
        root.Children.Add(backup);
        var file = BackupText(Path.GetFileName(backupPath), TextSecondary, 11.5); file.Margin = new Thickness(0, 2, 0, 0);
        root.Children.Add(file);
        var open = BackupButton(Loc.S("settingsbackup.open_the_backup_folder"), primary: false);
        if (showBackup is not null) open.Click += (_, _) => showBackup();
        root.Children.Add(open);
        return root;
    }

    private void ImportBackup()
    {
        string? Pick(Window owner)
        {
            var dialog = new OpenFileDialog { Title = Loc.S("settingsbackup.import_settings"), Filter = BackupFilter, CheckFileExists = true };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }
        if (Pick(this) is not { } first) return;
        var shell = SyncDialog(Loc.S("settingsbackup.import_settings"), 460);
        void Show(string title, FrameworkElement view)
        {
            var body = new StackPanel(); body.Children.Add(view);
            shell.Window.Title = title;
            shell.Window.Content = SyncDialogFrame(title, body, shell.Window.Close);
        }
        void Open(string path)
        {
            BackupPackage package;
            try { package = App.OpenPackage(path); }
            catch (Exception ex) when (ex is BackupException or IOException or UnauthorizedAccessException)
            {
                var (problem, choose) = BackupProblemView(Path.GetFileName(path), BackupProblemText(ex));
                choose.Click += (_, _) => { if (Pick(shell.Window) is { } next) Open(next); };
                Show(Loc.S("settingsbackup.import_settings"), problem);
                return;
            }
            var displays = Native.Displays.Current();
            var missing = ConfigBackup.DisplaysToMatch(package.Settings, displays.Select(d => d.Id));
            var named = package.Settings.DisplayMonitors.Select(d => d.Id).Concat(package.Settings.ProfileRules.SelectMany(r => r.Displays).Select(d => d.Id));
            var guesses = ConfigBackup.GuessDisplays(missing, [.. displays.Select(d => new BackupDisplay(d.Id, d.Name))], named);
            var shortened = displays.Select(d => d with { Name = ShortName(d.Name) }).ToList();
            var here = shortened.Select(d => new BackupDisplay(d.Id, Native.Displays.Label(d, shortened) + (d.Primary ? Loc.S("settingsbackup.primary") : ""))).ToList();
            bool keptAgents = App.AgentsToTurnOn(package.Settings).Count > 0;
            var view = BackupImportView(Path.GetFileName(path), package, missing, here, guesses, keptAgents);
            view.Import.Click += (_, _) =>
            {
                var map = new Dictionary<string, BackupDisplay?>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < missing.Count; i++)
                    map[missing[i].Id] = view.Displays[i].SelectedIndex is >= 0 and var at && at < displays.Count ? new BackupDisplay(displays[at].Id, displays[at].Name) : null;
                App.ImportOutcome outcome;
                try { outcome = _app.Import(package, map); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    SetBackupStatus(view.Status, Loc.S("settingsbackup.the_current_settings_could_not_be"));
                    return;
                }
                RebuildTheme();
                Show(Loc.S("settingsbackup.import_complete"), BackupDoneView(outcome.BackupPath, outcome.Notes,
                    () => OpenFolder(Path.GetDirectoryName(outcome.BackupPath)!, outcome.BackupPath)));
            };
            Show(Loc.S("settingsbackup.import_settings"), view.Root);
        }
        Open(first);
        shell.Window.ShowModal();
    }

    private TextBlock BackupStatus()
    {
        var status = BackupText("", TextSecondary); status.Margin = new Thickness(0, 12, 0, 0); status.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        return status;
    }
    private static void SetBackupStatus(TextBlock status, string text)
    {
        status.Text = text; status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        status.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError");
    }

    private static string ShortName(string name) => name.Length <= 24 ? name : name[..23].TrimEnd() + "…";

    private TextBlock BackupText(string text, string color, double size = 12.5)
    {
        var block = TextLine(text, size, color); block.TextWrapping = TextWrapping.Wrap; block.LineHeight = size + 6.5;
        return block;
    }

    private Button BackupButton(string text, bool primary = true)
    {
        var button = ActionButton(text, () => { }, primary);
        if (!primary) button.Style = (Style)FindResource("SettingsOutlineButton");
        button.HorizontalAlignment = HorizontalAlignment.Right; button.MinWidth = 96; button.Padding = new Thickness(16, 6, 16, 6);
        button.Margin = new Thickness(0, 20, 0, 0);
        return button;
    }
}
