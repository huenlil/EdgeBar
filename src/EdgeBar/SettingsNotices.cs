using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Core.Notices;
using EdgeBar.Native;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    internal const int NoticesSettingsPage = 19, NoticeAppsSettingsPage = 20;
    private readonly List<Action> _noticeStatusLines = [];
    private readonly HashSet<string> _noticeAppsOpen = new(StringComparer.Ordinal);

    private static string LevelTitle(NoticeLevel level) => level switch
    {
        NoticeLevel.Plain => Loc.S("settingsnotices.subtle"),
        NoticeLevel.Persistent => Loc.S("settingsnotices.stay"),
        _ => Loc.S("settingsnotices.flash")
    };

    private static string LevelHeading(NoticeLevel level) => level switch
    {
        NoticeLevel.Plain => Loc.S("settingsnotices.subtle_track_changes_clipboard_quota_and"),
        NoticeLevel.Persistent => Loc.S("settingsnotices.stay_calls_reminders_and_other_notices"),
        _ => Loc.S("settingsnotices.flash_everyday_notices_such_as_new")
    };

    private static readonly NoticeLevel[] Levels = [NoticeLevel.Plain, NoticeLevel.Glow, NoticeLevel.Persistent];

    private void NoticesPage()
    {
        var center = _app.Notices;
        _noticeStatusLines.Clear();
        NoticesPageOffRow();
        NoticeStripSection();
        foreach (var level in Levels)
        {
            string sample = Loc.S("settingsnotices.send_a_sample");
            var test = ActionButton(sample, () => center.SendTest(level));
            AutomationProperties.SetName(test, sample + " " + LevelTitle(level));
            SectionTitle(LevelHeading(level), test);
            Group([.. LevelRows(level, S.NoticeStyles.For(level), change => Change(s => change(s.NoticeStyles.For(level))), level.ToString())]);
        }
        NoticeSoundSection(center);
        NoticeQuietSection(center);
        NoticeHistorySection(center);
#if !ENABLE_MAIL
        NoticeCodesSection();
#endif
        WatchNotices(center);
    }

    private void NoticesPageOffRow()
    {
        if (S.NoticesOn) return;
        var note = TextLine(Loc.S("settingsnotices.screens_using_this_profile_show_no"), 11.5, TextSecondary);
        Group(Row(Loc.S("settingsnotices.notices_are_off_in_this_profile"), ActionButton(Loc.S("settingsnotices.expanded_view"), () => ShowPage(2)), note));
    }

    private void NoticesOffRow()
    {
        if (S.NoticesEnabled) return;
        var note = TextLine(Loc.S("settingsnotices.turn_on_show_notices_under_expanded"), 11.5, TextSecondary);
        Group(Row(Loc.S("settingsnotices.notices_are_off"), ActionButton(Loc.S("settingsnotices.expanded_view"), () => ShowPage(2)), note));
    }

    private void NoticeStripSection()
    {
        SectionTitle(Loc.S("common.collapsed_view"));
        var merge = Toggle(Loc.S("settingsnotices.stack_as_one_group"), S.NoticeAgentsMerged, value => Change(s => s.NoticeAgentsMerged = value),
            help: Loc.S("settingsnotices.puts_the_agents_sessions_and_the"));
        merge.IsEnabled = S.NoticeStripAgents;
        Group(Toggle(Loc.S("settingsnotices.show_app_icons"), S.NoticeStripIcons, value => Change(s => s.NoticeStripIcons = value),
                help: Loc.S("settingsnotices.shows_up_to_5_app_icons")),
            Toggle(Loc.S("settingsnotices.show_the_newest_notice"), S.NoticeStripSummary, value => Change(s => s.NoticeStripSummary = value),
                help: Loc.S("settingsnotices.shows_the_sender_and_words_of")),
            Toggle(Loc.S("settingsnotices.unread_dot_on_the_indicator"), S.NoticeLineDot, value => Change(s => s.NoticeLineDot = value),
                help: Loc.S("settingsnotices.shows_a_small_dot_at_the")),
            Toggle(Loc.S("settingsnotices.show_agent_sessions"), S.NoticeStripAgents, value => { Change(s => s.NoticeStripAgents = value, PanelRefresh.AgentStrip); merge.IsEnabled = value; },
                help: Loc.S("settingsnotices.shows_the_agents_sessions_that_are")),
            merge,
            Toggle(Loc.S("settingsnotices.no_hover_expand_during_a_notice"), S.NoticeHoverStays, value => Change(s => s.NoticeHoverStays = value), enabled: !S.ClickToExpand,
                help: Loc.S("settingsnotices.works_only_when_the_panel_opens")));
    }

    private List<FrameworkElement> LevelRows(NoticeLevel level, NoticeStyle style, Action<Action<NoticeStyle>> edit, string name)
    {
        if (level == NoticeLevel.Plain)
        {
            var chosenMotion = style.EffectiveMotion == NoticeShapeMotion.Rebound ? NoticeShapeMotion.Rebound : NoticeShapeMotion.None;
            return
            [
                NoticeChoice<NoticeShapeMotion>(Loc.S("settingsagents_styles.motion"), "NoticeMotion" + name, chosenMotion,
                    [(NoticeShapeMotion.None, Loc.S("common.none")), (NoticeShapeMotion.Rebound, Loc.S("settingsnotices.rebound"))],
                    value => edit(s => { s.Motion = value; s.Liquid = false; s.Light = false; }), Loc.IsEnglish ? 180 : 150),
                StepsRow(Loc.S("settingsagents_styles.shown_for"), style.Seconds, NoticeStyle.SecondsSteps, Loc.S("common.s"), value => edit(s => s.Seconds = value))
            ];
        }

        bool stay = level == NoticeLevel.Persistent;
        var colors = LightRow(style, edit, name);
        var (motion, glow) = MotionAndGlow(level, style, edit, Loc.S("settingsagents_styles.motion"), "NoticeMotion" + name, LevelTitle(level) + " · " + Loc.S("settingsagents_styles.glow"),
            colors, Loc.IsEnglish ? 270 : 240);

        var rows = new List<FrameworkElement>
        {
            Row(Loc.S("settingsagents_styles.motion"), motion),
            Row(Loc.S("settingsagents_styles.glow"), glow),
            colors
        };
        if (!stay)
            rows.Add(StepsRow(Loc.S("settingsagents_styles.shown_for"), style.Seconds, NoticeStyle.SecondsSteps, Loc.S("common.s"), value => edit(s => s.Seconds = value)));
        else
            rows.Add(SliderRow(Loc.S("settingsnotices.stays_at_most"), S.NoticeStaySeconds, AppSettings.MinNoticeStay, AppSettings.MaxNoticeStay, 10, Loc.S("common.s"),
                value => Change(s => s.NoticeStaySeconds = (int)Math.Round(value))));
        rows.Add(SoundRow(level, style, edit, name));
        return rows;
    }

    private (Border Motion, CheckBox Glow) MotionAndGlow(NoticeLevel level, NoticeStyle style, Action<Action<NoticeStyle>> edit, string title, string group,
        string glowName, FrameworkElement colors, double width)
    {
        bool stay = level == NoticeLevel.Persistent;
        var current = style.EffectiveMotion;
        (NoticeShapeMotion Value, string Label)[] options =
            [(NoticeShapeMotion.None, Loc.S("common.none")), (NoticeShapeMotion.Liquid, Loc.S("settingsnotices.liquid")), (NoticeShapeMotion.Rebound, Loc.S("settingsnotices.rebound"))];
        bool light = stay && current == NoticeShapeMotion.None || style.Light;
        colors.Visibility = light ? Visibility.Visible : Visibility.Collapsed;
        CheckBox? glow = null;
        bool syncing = false;
        var motion = NoticeSegments(title, group, current, options, value =>
        {
            if (syncing) return;
            current = value;
            bool forceLight = stay && value == NoticeShapeMotion.None && glow?.IsChecked != true;
            edit(s => { s.Motion = value; s.Liquid = value == NoticeShapeMotion.Liquid; if (forceLight) s.Light = true; });
            if (!forceLight || glow is null) return;
            syncing = true; glow.IsChecked = true; syncing = false;
            colors.Visibility = Visibility.Visible;
        }, width);
        glow = NoticeToggle(glowName, light, on =>
        {
            if (syncing) return;
            bool forceLiquid = stay && !on && current == NoticeShapeMotion.None;
            edit(s => { s.Light = on; if (forceLiquid) { s.Motion = NoticeShapeMotion.Liquid; s.Liquid = true; } });
            colors.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!forceLiquid || motion.Child is not UniformGrid grid) return;
            current = NoticeShapeMotion.Liquid;
            syncing = true;
            for (int i = 0; i < options.Length && i < grid.Children.Count; i++)
                if (grid.Children[i] is RadioButton button) button.IsChecked = options[i].Value == current;
            syncing = false;
        });
        return (motion, glow);
    }

    private FrameworkElement SoundRow(NoticeLevel level, NoticeStyle style, Action<Action<NoticeStyle>> edit, string name)
        => Row(Loc.S("settingsagents_styles.sound"), SoundCombo(level, style, edit, Loc.S("settingsagents_styles.sound") + " " + name + " " + LevelTitle(level)));

    private ComboBox SoundCombo(NoticeLevel level, NoticeStyle style, Action<Action<NoticeStyle>> edit, string label, double width = 200)
    {
        var center = _app.Notices;
        var kind = NoticeSounds.KindOf(level) ?? NoticeSoundKind.Short;
        string chosen = NoticeSounds.Of(style.Sound, level);
        var choices = new List<(string Sound, string Label)>();
        var combo = new ComboBox { Width = width, Style = (Style)FindResource("SettingsCombo") };
        AutomationProperties.SetName(combo, label);
        bool filling = false;
        int Shown() => Math.Max(0, choices.FindIndex(choice => string.Equals(choice.Sound, chosen, StringComparison.OrdinalIgnoreCase)));
        void Show() { filling = true; combo.SelectedIndex = Shown(); filling = false; }
        void Fill()
        {
            var next = new List<(string Sound, string Label)> { (NoticeSounds.None, Loc.S("common.none")) };
            next.AddRange(NoticeSounds.BuiltIn.Where(sound => sound.Kind == kind).Select(sound => (sound.Id, sound.Name)));
            var files = NoticeSounds.Files(NoticeSounds.GroupFolder(center.SoundFolder, kind));
            next.AddRange(files.Select(file => (NoticeSounds.ForFile(kind, file), file)));
            if (NoticeSounds.Imported(chosen) is { } gone && !files.Contains(gone.Name, StringComparer.OrdinalIgnoreCase)) next.Add((chosen, gone.Name + Loc.S("settingsnotices.missing")));
            if (next.SequenceEqual(choices)) return;
            choices.Clear(); choices.AddRange(next);
            var labels = choices.Select(choice => choice.Label).ToList();
            labels.Add(Loc.S("settingsnotices.import_a_file"));
            filling = true; combo.ItemsSource = labels; filling = false;
            Show();
        }
        Fill();
        combo.DropDownOpened += (_, _) => Fill();
        combo.SelectionChanged += async (_, _) =>
        {
            int picked = combo.SelectedIndex;
            if (filling || picked < 0) return;
            if (picked < choices.Count)
            {
                string sound = choices[picked].Sound;
                if (string.Equals(sound, chosen, StringComparison.OrdinalIgnoreCase)) return;
                chosen = sound;
                center.Sounds.Once(sound);
                edit(s => s.Sound = sound);
                return;
            }
            Show();
            if (await ImportSoundAsync(center, kind) is not { } imported) return;
            chosen = imported;
            center.Sounds.Once(imported);
            edit(s => s.Sound = imported);
            Fill();
            Show();
        };
        return combo;
    }

    private async Task<string?> ImportSoundAsync(NoticeCenter center, NoticeSoundKind group)
    {
        string kinds = string.Join(';', NoticeSounds.FileExtensions.Select(extension => "*" + extension));
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Loc.S("settingsnotices.import_a_sound"), Filter = Loc.S("settingsnotices.audio_files") + $" ({kinds})|{kinds}", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return null;
        string source = dialog.FileName, folder = NoticeSounds.GroupFolder(center.SoundFolder, group);
        try
        {
            long length = new FileInfo(source).Length;
            if (length > NoticeSounds.MaxFileBytes) { SaveStatus(Loc.S("settingsnotices.the_file_is_larger_than_50"), true); return null; }
            if (!NoticeSounds.FileExtensions.Contains(Path.GetExtension(source).ToLowerInvariant()) || !await NoticeSoundPlayer.PlayableAsync(source))
            {
                SaveStatus(Loc.S("settingsnotices.this_file_cannot_be_played_wav"), true);
                return null;
            }
            SaveStatus("");
            string name = NoticeSounds.ImportName(source, []), target = Path.Combine(folder, name);
            bool inFolder = string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase);
            if (inFolder || File.Exists(target) && new FileInfo(target).Length == length) return NoticeSounds.ForFile(group, name);
            Directory.CreateDirectory(folder);
            name = NoticeSounds.ImportName(source, NoticeSounds.Files(folder));
            target = Path.Combine(folder, name);
            await Task.Run(() => File.Copy(source, target));
            return NoticeSounds.ForFile(group, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveStatus(Loc.S("settingsnotices.the_file_could_not_be_imported"), true);
            return null;
        }
    }

    private System.Windows.Threading.DispatcherTimer? _soundTry;
    private void NoticeSoundSection(NoticeCenter center)
    {
        SectionTitle(Loc.S("settingsbackup.sounds"), ActionButton(Loc.S("settingsagenda.open_folder"), () => OpenFolder(center.SoundFolder)),
            () => Loc.S("settingsnotices.flash_s_sound_plays_once_stay"));
        void Try()
        {
            if (_soundTry is null)
            {
                _soundTry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                _soundTry.Tick += (_, _) =>
                {
                    _soundTry.Stop();
                    center.Sounds.Once(NoticeSounds.Of(S.NoticeStyles.Flash.Sound, NoticeLevel.Glow) is { Length: > 0 } sound ? sound : NoticeSounds.DefaultShort);
                };
            }
            _soundTry.Stop(); _soundTry.Start();
        }
        Group(SliderRow(Loc.S("mainwindow_music.volume"), S.NoticeSoundVolume, 0, 100, 5, "%", value => { Change(s => s.NoticeSoundVolume = (int)Math.Round(value), PanelRefresh.None); Try(); }));
    }

    private FrameworkElement NoticeChoice<T>(string title, string group, T selected, (T Value, string Label)[] options, Action<T> change, double width, Func<string>? help = null) where T : notnull
        => Row(title, NoticeSegments(title, group, selected, options, change, width), help: help);

    private Border NoticeSegments<T>(string title, string group, T selected, (T Value, string Label)[] options, Action<T> change, double width) where T : notnull
    {
        var strip = new UniformGrid { Columns = options.Length, Width = width };
        foreach (var option in options)
        {
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = option.Label, GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(option.Value, selected) };
            AutomationProperties.SetName(choice, title + " " + option.Label); choice.Checked += (_, _) => change(option.Value); strip.Children.Add(choice);
        }
        return SegmentBorder(strip);
    }

    private FrameworkElement LightRow(NoticeStyle style, Action<Action<NoticeStyle>> edit, string name)
    {
        string title = Loc.S("common.color");
        return Row(title, LightSwatches(style, edit, name, title, Loc.S("settingsnotices.the_app_icon_s_color")));
    }

    private StackPanel LightSwatches(NoticeStyle style, Action<Action<NoticeStyle>> edit, string name, string title, string appColor)
    {
        const string Custom = "custom";
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        var choices = new List<(string Value, string Label)> { ("", Loc.S("settingsnotices.white")) };
        choices.AddRange(NoticeStyle.Swatches.Select(color => (color, ColorWord(color))));
        choices.Add((Custom, Loc.S("settingsclock.custom_color")));
        choices.Add((NoticeStyle.AppColor, appColor));
        string custom = style.Custom;
        foreach (var (value, label) in choices)
        {
            bool isCustom = value == Custom;
            var swatch = new RadioButton { Style = (Style)FindResource("SettingsClockSwatch"), GroupName = "NoticeLight" + name,
                IsChecked = isCustom ? style.IsCustom : style.Color == value, ToolTip = label, Margin = new Thickness(swatches.Children.Count == 0 ? 0 : 6, 0, 0, 0) };
            swatch.Background = value switch
            {
                "" => new SolidColorBrush(IslandNotice.DefaultLight),
                NoticeStyle.AppColor => AppColorBrush(),
                Custom => UI.Brush(custom),
                _ => UI.Brush(value)
            };
            AutomationProperties.SetName(swatch, title + " " + label);
            if (isCustom)
            {
                swatch.Content = Pencil(ClockFace.Parse(custom));
                swatch.Checked += (_, _) => { string kept = custom; edit(s => { s.Color = kept; s.CustomColor = kept; }); };
                AttachClockPicker(swatch, () => custom, NoticeStyle.DefaultCustom, value =>
                {
                    custom = value;
                    edit(s => { s.Color = value; s.CustomColor = value; });
                    swatch.Background = UI.Brush(value); swatch.Content = Pencil(ClockFace.Parse(value));
                });
            }
            else
            {
                string chosen = value;
                swatch.Checked += (_, _) => edit(s => s.Color = chosen);
            }
            swatches.Children.Add(swatch);
        }
        return swatches;
    }

    private static LinearGradientBrush AppColorBrush()
    {
        string[] colors = [NoticeStyle.Swatches[0], NoticeStyle.Swatches[4], NoticeStyle.Swatches[3], NoticeStyle.Swatches[2]];
        double[] offsets = [.08, .36, .64, .92];
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]), offsets[i]));
        brush.Freeze();
        return brush;
    }

    private static string ColorWord(string color) => Array.IndexOf(NoticeStyle.Swatches, color) switch
    {
        0 => Loc.S("settingsnotices.blue"), 1 => Loc.S("settingsnotices.green"), 2 => Loc.S("settingsnotices.amber"), 3 => Loc.S("settingsnotices.red"), _ => Loc.S("settingsnotices.purple")
    };

    private void NoticeQuietSection(NoticeCenter center)
    {
        SectionTitle(Loc.S("settingsnotices.quiet_times"));
        static string PauseLabel(NoticeCenter center) => center.Paused ? Loc.S("settingsnotices.resume") : Loc.S("settingsnotices.pause_for_1_hour");
        var pause = ActionButton(PauseLabel(center), () => { center.Pause(center.Paused ? null : TimeSpan.FromHours(1)); ShowPage(NoticesSettingsPage); });
        _noticeStatusLines.Add(() => pause.Content = PauseLabel(center));
        var pauseStatus = StatusLine(() => center.Paused && S.NoticesPausedUntil is { } until
            ? (Loc.S("settingsnotices.paused_until_notices_meanwhile_only_go", until.ToLocalTime()), false) : ("", false));
        var focusStatus = StatusLine(() => center.Quiet && !center.Paused ? (Loc.S("settingsnotices.windows_is_in_focus_presentation_or"), false) : ("", false));
        Group(Row(Loc.S("settingsnotices.quiet_during_focus_and_presentations"), NoticeToggle(Loc.S("settingsnotices.quiet_during_focus_and_presentations"), S.NoticeRespectFocus, value => Change(s => s.NoticeRespectFocus = value)),
                focusStatus, () => center.FocusSupported ? Loc.S("settingsnotices.no_notices_show_during_a_windows")
                    : Loc.S("settingsnotices.this_version_of_windows_does_not")),
            Row(Loc.S("settingsnotices.pause_notices"), pause, pauseStatus));
    }

    private CheckBox NoticeToggle(string name, bool value, Action<bool> changed, bool enabled = true)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = value, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, name);
        toggle.Checked += (_, _) => changed(true); toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }

    private static void CenterInColumn(CheckBox toggle)
    {
        toggle.HorizontalAlignment = HorizontalAlignment.Center;
        toggle.Padding = new Thickness(0);
    }

    private void NoticeHistorySection(NoticeCenter center)
    {
        var clear = ActionButton(Loc.S("settingsnotices.clear", center.Hub.Notices.Count), () => { center.Clear(); _app.Agents?.ClearRecords(); ShowPage(NoticesSettingsPage); });
        AutomationProperties.SetName(clear, Loc.S("settingsnotices.clear_notice_history"));
        SectionTitle(Loc.S("settingsdata.notice_history"), clear, () => Loc.S("settingsnotices.at_most_500_are_kept"));
        int[] hours = [1, 24, 72, 168, 720];
        var labels = new List<string> { Loc.S("settingsnotices.until_exit") };
        labels.AddRange(hours.Select(h => h < 24 ? Loc.S("power.h", h) : Loc.T($"{h / 24} 天", Loc.Count(h / 24, "day", "days"))));
        int index = !S.NoticeHistory ? 0 : Array.IndexOf(hours, S.NoticeHistoryHours) is var at && at >= 0 ? at + 1 : 2;
        var keep = new ComboBox { Width = 120, Style = (Style)FindResource("SettingsCombo"), ItemsSource = labels, SelectedIndex = index };
        AutomationProperties.SetName(keep, Loc.S("settingsnotices.keep_for"));
        keep.SelectionChanged += (_, _) =>
        {
            int chosen = keep.SelectedIndex;
            if (chosen < 0) return;
            Change(s => { s.NoticeHistory = chosen > 0; if (chosen > 0) s.NoticeHistoryHours = hours[chosen - 1]; });
        };
        var rows = new List<FrameworkElement> { Row(Loc.S("settingsnotices.keep_for"), keep) };
        Button Rebuild() => ActionButton(Loc.S("settingsnotices.clear_and_start_again"), () => { center.ResetHistory(); ShowPage(NoticesSettingsPage); });
        string Reason() => center.HistoryState == NoticeHistoryState.Refused && center.HistoryRefusal is { } refusal ? NoticeStorage.Describe(refusal, center.HistoryClosable) : NoticeHistory.Describe(center.HistoryState);
        if (center.HistoryState == NoticeHistoryState.Unreadable || center.HistoryState == NoticeHistoryState.Refused && center.HistoryRefusal is null)
            rows.Add(Row(Loc.S("settingsnotices.saved_notices_unreadable"), Rebuild(), TextLine(Reason(), 11, _palette.Negative)));
        else if (center.HistoryState is NoticeHistoryState.Unavailable or NoticeHistoryState.Refused or NoticeHistoryState.Denied)
        {
            var reason = StatusLine(() => center.HistoryState is NoticeHistoryState.Unavailable or NoticeHistoryState.Refused or NoticeHistoryState.Denied
                ? (Reason(), true) : (Loc.S("settingsnotices.read"), false));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            void Add(Button button) { if (buttons.Children.Count > 0) button.Margin = new Thickness(8, 0, 0, 0); buttons.Children.Add(button); }
            string title;
            if (center.HistoryState == NoticeHistoryState.Refused)
            {
                title = Loc.S("settingsnotices.the_notices_folder_cannot_be_used");
                if (center.HistoryRefusal == NoticeStorage.FolderTrust.Shared && center.HistoryClosable)
                    Add(ActionButton(Loc.S("settingsnotices.make_it_mine_only"), async () => { await center.CloseHistoryFolderAsync(); ShowPage(NoticesSettingsPage); }));
            }
            else
            {
                title = center.HistoryState == NoticeHistoryState.Denied ? Loc.S("settingsnotices.saved_notices_not_readable") : Loc.S("settingsnotices.saved_notices_not_reachable");
                Add(ActionButton(Loc.S("common.retry"), center.RetryHistory));
                if (center.HistoryState == NoticeHistoryState.Denied) Add(Rebuild());
            }
            rows.Add(Row(title, buttons, reason));
        }
        Group([.. rows]);
    }

    private void WatchNotices(NoticeCenter center)
    {
        var watcher = new Border();
        Action refresh = () => { foreach (var line in _noticeStatusLines.ToList()) line(); };
        EventHandler banners = (_, _) => { foreach (var read in _bannerSwitches.ToList()) read(); };
        watcher.Loaded += (_, _) => { center.Changed += refresh; Activated += banners; };
        watcher.Unloaded += (_, _) => { center.Changed -= refresh; Activated -= banners; };
        Target.Children.Add(watcher);
    }

    private readonly List<Action> _bannerSwitches = [];

    private TextBlock StatusLine(Func<(string Text, bool Problem)> read)
    {
        var line = TextLine("", 11.5, TextSecondary);
        line.TextWrapping = TextWrapping.Wrap; line.TextTrimming = TextTrimming.None; line.Margin = new Thickness(0, 2, 0, 0);
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        void Update() { var (text, problem) = read(); line.Text = text; line.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; line.Foreground = UI.Brush(problem ? _palette.Negative : TextSecondary); }
        Update();
        _noticeStatusLines.Add(Update);
        return line;
    }

    internal Func<bool> CliOnPath = EdgeBarCommand.OnPath;
    internal Func<string?> CliAddToPath = EdgeBarCommand.AddForUser;
    internal Func<string?> CliRemoveFromPath = () => EdgeBarCommand.RemoveForUser(allAppFolders: false);

    private FrameworkElement PathRow()
    {
        bool onPath = CliOnPath(), added = false, removed = false;
        string problem = "", folder = EdgeBarCommand.Folder;
        var title = TextLine("", 13, _palette.Negative, FontWeights.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        var help = HelpIcon(Loc.S("settingsnotices.edgebar_cli_is_not_on_path"), () => Loc.S("settingsnotices.to_add_it_by_hand_search") + folder, 14);
        var heading = new HelpHeading(title, help) { HorizontalAlignment = HorizontalAlignment.Left };
        var detail = StatusLine(() => problem.Length > 0 ? (problem, true)
            : added ? (Loc.S("settingsnotices.open_a_new_terminal_to_use"), false)
            : removed ? (Loc.S("settingsnotices.removed_from_user_path_open_a"), false)
            : onPath ? (Loc.S("settingsnotices.you_can_remove_it_from_path"), false)
            : (Loc.S("settingsnotices.terminals_scripts_and_the_hooks_of"), false));
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 12, 10) };
        labels.Children.Add(heading); labels.Children.Add(detail);
        var row = new Grid { MinHeight = 44 };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        string copyName = Loc.S("settingsnotices.copy_folder");
        Button? copy = null;
        copy = ActionButton(copyName, () =>
        {
            bool done = NoticeCenter.Copy(folder);
            copy!.Content = done ? Loc.S("common.copied") : Loc.S("settingsagents_connect.copy_failed");
            var back = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            back.Tick += (_, _) => { back.Stop(); copy.Content = copyName; };
            back.Start();
        });
        copy.ToolTip = folder;
        var add = ActionButton(Loc.S("settingsnotices.add_to_path"), () => { });
        add.Style = (Style)FindResource("SettingsOutlineButton");
        var remove = ActionButton(Loc.S("settingsnotices.remove_from_path"), () => { });
        remove.Style = (Style)FindResource("SettingsOutlineButton");
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(copy); controls.Children.Add(add); controls.Children.Add(remove);
        Grid.SetColumn(controls, 1);
        row.Children.Add(labels); row.Children.Add(controls);
        void Update()
        {
            title.Text = onPath ? Loc.S("settingsnotices.edgebar_cli_is_on_path") : Loc.S("settingsnotices.edgebar_cli_is_not_on_path");
            title.Foreground = UI.Brush(onPath ? TextPrimary : _palette.Negative);
            help.Visibility = copy.Visibility = add.Visibility = onPath ? Visibility.Collapsed : Visibility.Visible;
            remove.Visibility = onPath ? Visibility.Visible : Visibility.Collapsed;
            row.Visibility = Visibility.Visible;
        }
        add.Click += (_, _) =>
        {
            string? failed = CliAddToPath();
            onPath = added = failed is null;
            if (failed is null) removed = false;
            problem = failed is null ? "" : Loc.S("settingsnotices.path_could_not_be_changed") + failed.TrimEnd('.', '。', ' ') + Loc.S("settingsnotices.add_it_by_hand_as_the");
            foreach (var line in _noticeStatusLines.ToList()) line();
        };
        remove.Click += (_, _) =>
        {
            string? failed = CliRemoveFromPath();
            if (failed is null) { onPath = false; added = false; removed = true; problem = ""; }
            else problem = Loc.S("settingsnotices.path_could_not_be_changed_2") + failed.TrimEnd('.', '。', ' ');
            foreach (var line in _noticeStatusLines.ToList()) line();
        };
        Update(); _noticeStatusLines.Add(Update);
        return row;
    }

    private FrameworkElement AccessRow(NoticeCenter center)
    {
        var allow = ActionButton(Loc.S("settingsnotices.allow_access"), async () => { await center.RequestWindowsAccessAsync(); });
        var settings = ActionButton(Loc.S("settingsnotices.open_windows_settings"), () => UI.OpenUrl("ms-settings:privacy-notifications"));
        var controls = new StackPanel { Orientation = Orientation.Horizontal }; controls.Children.Add(allow); controls.Children.Add(settings);
        var title = TextLine("", 13, _palette.Negative, FontWeights.SemiBold);
        var detail = StatusLine(() => center.WindowsState switch
        {
            NoticeSourceState.NeedsAccess => (Loc.S("settingsnotices.once_allowed_edgebar_can_receive_apps"), false),
            NoticeSourceState.Denied => (Loc.S("settingsnotices.allow_apps_to_access_notifications_in"), false),
            NoticeSourceState.Failed => (Loc.S("settingsnotices.trying_again_shortly") + (center.WindowsFailure.Length > 0 ? " " + center.WindowsFailure : ""), false),
            _ => ("", false)
        });
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 12, 10) };
        labels.Children.Add(title); labels.Children.Add(detail);
        var row = new Grid { MinHeight = 44 };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(labels); controls.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(controls, 1); row.Children.Add(controls);
        void Update()
        {
            var state = center.WindowsState;
            title.Text = state switch
            {
                NoticeSourceState.NeedsAccess => Loc.S("settingsnotices.not_allowed_to_read_windows_notification"),
                NoticeSourceState.Denied => Loc.S("settingsnotices.windows_denies_reading_notifications"),
                NoticeSourceState.Failed => Loc.S("settingsnotices.reading_windows_notifications_failed"),
                _ => ""
            };
            allow.Visibility = state == NoticeSourceState.NeedsAccess ? Visibility.Visible : Visibility.Collapsed;
            settings.Visibility = state == NoticeSourceState.Denied ? Visibility.Visible : Visibility.Collapsed;
            row.Visibility = title.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        Update(); _noticeStatusLines.Add(Update);
        return row;
    }

    private CheckBox? BannerSwitch(NoticeCenter center, string appId, string name)
    {
        if (!NoticeBanners.Usable(appId) || appId == WindowsNoticeSource.OwnAppId) return null;
        bool reading = false;
        CheckBox? toggle = null;
        toggle = NoticeToggle(name + " · " + Loc.S("settingsnotices_apps.system_banner"), false, value =>
        {
            if (reading) return;
            if (NoticeBanners.SetShown(center.BannerRegistry, appId, value)) _bannerNotes.Remove(appId);
            else _bannerNotes[appId] = value ? Loc.S("settingsnotices.the_system_banner_could_not_be_2")
                : Loc.S("settingsnotices.the_system_banner_could_not_be");
            Read();
        });
        CenterInColumn(toggle);
        void Read()
        {
            bool? shown;
            try { shown = NoticeBanners.Shown(center.BannerRegistry, appId); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { shown = null; }
            if (shown is null) _bannerNotes[appId] = NotificationsOffNote;
            else if (_bannerNotes.TryGetValue(appId, out var note) && note == NotificationsOffNote) _bannerNotes.Remove(appId);
            reading = true;
            toggle!.IsChecked = shown == true;
            toggle.IsEnabled = shown is not null;
            reading = false;
            foreach (var line in _noticeStatusLines.ToList()) line();
        }
        Read();
        _bannerSwitches.Add(Read);
        return toggle;
    }

    private readonly Dictionary<string, string> _bannerNotes = new(StringComparer.OrdinalIgnoreCase);
    private static string NotificationsOffNote => Loc.S("settingsnotices.this_app_s_notifications_are_off");

    private CheckBox IslandSwitch(string key, string name, NoticeAppRule? rule, Action? refreshLooks = null)
    {
        var toggle = NoticeToggle(name + " · " + Loc.S("settingsmail.on_the_island"), rule?.Level != NoticeLevel.Silent, value =>
        {
            EditRule(key, name, r => r.Level = value ? NoticeLevel.Auto : NoticeLevel.Silent);
            foreach (var line in _noticeStatusLines.ToList()) line();
            refreshLooks?.Invoke();
        });
        CenterInColumn(toggle);
        return toggle;
    }

    private void EditRule(string key, string name, Action<NoticeAppRule> edit) => Change(s => NoticeSourceRules.Edit(s, key, name, edit), PanelRefresh.Notices);

    private sealed record LookKind(string Name, string About, NoticeLevel Level, Func<NoticeLevelStyles, NoticeStyle> Shown, Func<NoticeLevelStyles, NoticeStyle> Pick);

    private static List<LookKind> LookKinds(string key, string name, NoticeAppRule? rule)
    {
        if (ProgramSource(key))
            return
            [
                new(Loc.S("settingsnotices.flash"), Loc.S("settingsnotices.sent_with_level_flash_or_no"), NoticeLevel.Glow, s => s.Flash, s => s.Flash),
                new(Loc.S("settingsnotices.stay"), Loc.S("settingsnotices.sent_with_level_persistent_or_asking"),
                    NoticeLevel.Persistent, s => s.Stay, s => s.Stay)
            ];
        bool chat = NoticeGlyphs.App(key, name) is NoticeGlyph.Chat;
        var kinds = new List<LookKind>
        {
            chat ? new(Loc.S("settingsnotices.messages"), Loc.S("settingsnotices.when_a_new_message_arrives_shown"), NoticeLevel.Glow, s => s.Flash, s => s.Flash)
                 : new(Loc.S("common.notices"), Loc.S("settingsnotices.when_a_notice_arrives_shown_once"), NoticeLevel.Glow, s => s.Flash, s => s.Flash)
        };
        if (key.StartsWith("windows:", StringComparison.Ordinal) && NoticeTimeSources.ForApp(key["windows:".Length..]) is { } source)
            kinds.Add(source.Role switch
            {
                NoticeTimeRole.Clock => new(Loc.S("settingsnotices.alarms_and_timers"), Loc.S("settingsnotices.when_an_alarm_rings_or_a"),
                    NoticeLevel.Persistent, s => s.Stay, s => s.Stay),
                NoticeTimeRole.Reminders => new(Loc.S("settingsagenda.reminders"), Loc.S("settingsnotices.when_a_reminder_is_due_stays"), NoticeLevel.Persistent, s => s.Stay, s => s.Stay),
                _ => new(Loc.S("settingsnotices.event_reminders"), Loc.S("settingsnotices.before_an_event_starts_stays_until"), NoticeLevel.Persistent, s => s.Stay, s => s.Stay)
            });
        return kinds;
    }

    private static bool ProgramSource(string key) => NoticeSourceRules.ProgramSource(key);

    private FrameworkElement OwnLooks(string key, string name, string? iconRef)
    {
        var holder = new Border { Margin = new Thickness(32, 0, 0, 8) };
        void Build()
        {
            var rule = S.NoticeRule(key);
            bool shows = S.NoticeReceives(key) && rule?.Level != NoticeLevel.Silent;
            var panel = new StackPanel();
            void Add(FrameworkElement row)
            {
                panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
                panel.Children.Add(row);
            }
            string styleTitle = Loc.S("settingsnotices.notice_style");
            var choice = NoticeSegments(name + " · " + styleTitle, "NoticeOwn" + key, rule?.Styles is not null,
                [(false, Loc.S("settingsnotices.general_style")), (true, Loc.S("common.custom"))], own =>
                {
                    EditRule(key, name, r =>
                    {
                        if (own) { r.Styles = r.SavedStyles ?? S.NoticeStyles.CopyForApp(); r.SavedStyles = null; }
                        else { r.SavedStyles = r.Styles; r.Styles = null; }
                    });
                    foreach (var line in _noticeStatusLines.ToList()) line();
                    Dispatcher.BeginInvoke(Build);
                }, Loc.IsEnglish ? 240 : 200);
            choice.IsEnabled = shows;
            var off = shows ? null : TextLine(Loc.S("settingsnotices.this_app_s_notices_do_not"), 11.5, TextSecondary);
            Add(Row(styleTitle, choice, off, () => Loc.S("settingsnotices.general_style_as_the_notices_general")));
            if (shows && rule?.Styles is { } styles)
                foreach (var kind in LookKinds(key, name, rule))
                {
                    Add(LookKindRow(kind.Name, kind.About, () =>
                    {
                        if (S.NoticeRule(key)?.Styles is { } now) _app.Notices.SendLookSample(name, iconRef, kind.Name, kind.Level, kind.Shown(now));
                    }));
                    var look = kind.Shown(styles);
                    void Edit(Action<NoticeStyle> change) => EditRule(key, name, r => { r.Styles ??= S.NoticeStyles.Copy(); change(kind.Pick(r.Styles)); });
                    FrameworkElement? time = null;
                    if (kind.Level != NoticeLevel.Persistent)
                    {
                        string title = Loc.S("settingsagents_styles.shown_for");
                        time = LookCell(title, LookSlider(name + " " + kind.Name + " " + title, look.Seconds, NoticeStyle.SecondsSteps,
                            seconds => seconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + Loc.S("common.s"), seconds => Edit(own => own.Seconds = seconds)));
                    }
                    panel.Children.Add(LookForm(time, look, kind.Level, Edit, "NoticeOwn" + key + kind.Name, name + " " + kind.Name, Loc.S("settingsnotices.the_app_icon_s_color")));
                }
            holder.Child = panel;
        }
        Build();
        return holder;
    }

    private FrameworkElement NoticeAppIcon(string name, string? iconRef, double size, NoticeCenter center)
    {
        Image Picture(System.Windows.Media.Imaging.BitmapSource image)
        {
            var picture = new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            return picture;
        }
        if (center.Icons.Get(iconRef, out _) is { } image) return Picture(image);
        var plate = NoticeLetter.Plate(name, size, (Color)ColorConverter.ConvertFromString(_palette.Accent), iconRef: iconRef);
        if (!center.Icons.IsLoading(iconRef)) return plate;
        var holder = new Border { Child = plate };
        void Arrived(string loaded)
        {
            if (loaded != iconRef) return;
            center.Icons.Loaded -= Arrived;
            if (center.Icons.Get(iconRef, out _) is { } icon) holder.Child = Picture(icon);
        }
        center.Icons.Loaded += Arrived;
        return holder;
    }

    private void ProgramSourcesSection(NoticeCenter center)
    {
        var helper = EdgeBarCommand.Installed ? EdgeBarCommand.File : WslNoticeBridge.HelperPath;
        var copy = ActionButton(Loc.S("settingsnotices.copy_command_line_path"), () => { try { Clipboard.SetText(helper); } catch (System.Runtime.InteropServices.ExternalException) { } });
        copy.ToolTip = helper;
        string manageName = Loc.S("settingsnotices.manage_sources");
        var manage = AddAppButton(manageName, ProgramSourceMenu, manageName);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(copy); actions.Children.Add(manage);
        SectionTitle(Loc.S("settingsnotices.command_line_and_programs"), actions, () => Loc.S("settingsnotices.edgebar_comes_with_a_command_line_2"));
        var listed = S.NoticeApps.Where(rule => ProgramSource(rule.Key) && !AgentSource(center, rule.Key)).ToList();
        var rows = new List<FrameworkElement>();
        var pipe = StatusLine(() => center.PipeError is { } error ? (Loc.S("settingsnotices.the_local_channel_is_unavailable") + error, true) : ("", false));
        var pipeRow = new Border { Child = pipe, Padding = new Thickness(0, 10, 0, 10) };
        void ShowPipe() => pipeRow.Visibility = pipe.Visibility;
        ShowPipe(); _noticeStatusLines.Add(ShowPipe);
        rows.Add(pipeRow);
        if (EdgeBarCommand.Installed) rows.Add(PathRow());
        if (listed.Count == 0)
        {
            var what = TextLine(Loc.S("settingsnotices.edgebar_comes_with_a_command_line"), 12, TextSecondary);
            what.TextWrapping = TextWrapping.Wrap; what.LineHeight = 18;
            what.Inlines.Add(InlineLink(Loc.S("settingsnotices.the_documentation"), Updates.GitHubUpdates.RepositoryUrl + Loc.S("settingsnotices.blob_main_docs_en_us_notices")));
            what.Inlines.Add(new System.Windows.Documents.Run(Loc.S("common.text_6")));
            var when = TextLine(Loc.S("settingsnotices.a_program_can_be_listed_here"), 12, TextSecondary);
            when.TextWrapping = TextWrapping.Wrap; when.LineHeight = 18; when.Margin = new Thickness(0, 6, 0, 0);
            var none = new StackPanel(); none.Children.Add(what); none.Children.Add(when);
            rows.Add(new Border { Child = none, Padding = new Thickness(0, 13, 0, 13) });
        }
        else
        {
            rows.Add(AppColumns(windows: false));
            foreach (var rule in listed) rows.Add(NoticeAppRow(center, rule.Key, SourceName(rule.Key, AppName(center, rule)), windows: false));
        }
        rows.Add(Toggle(Loc.S("settingsnotices.let_the_command_line_list_and"), S.NoticeCommandAccess, value => Change(s => s.NoticeCommandAccess = value),
            help: Loc.S("settingsnotices.when_off_the_command_line_lists")));
        GroupShown([.. rows]);
    }

    private static bool AgentSource(NoticeCenter center, string key) => NoticeSourceRules.AgentSource(center.Hub.KnownApps, key);

    private static string SourceName(string key, string name)
    {
        string rest = key.StartsWith("cli:", StringComparison.Ordinal) ? key[4..] : key.StartsWith("wsl:", StringComparison.Ordinal) ? key[4..] : "";
        int colon = rest.IndexOf(':');
        return colon > 0 && rest[(colon + 1)..] == name ? name + " · " + rest[..colon] : name;
    }

    private void WslSection(NoticeCenter center)
    {
        SectionTitle("WSL", help: () => Loc.S("settingsnotices.once_on_programs_in_the_distribution"));
        var rows = new List<FrameworkElement>();
        foreach (var name in WslLocations.Distributions())
        {
            bool on = S.NoticeWslDistros.Contains(name, StringComparer.OrdinalIgnoreCase);
            var toggle = NoticeToggle(name, on, value => Change(s =>
            {
                if (!value) s.NoticeWslDistros.RemoveAll(d => string.Equals(d, name, StringComparison.OrdinalIgnoreCase));
                else if (!s.NoticeWslDistros.Contains(name, StringComparer.OrdinalIgnoreCase)) s.NoticeWslDistros.Add(name);
            }));
            rows.Add(Row(name, toggle, StatusLine(() => on ? WslStatus(center, name) : ("", false))));
        }
        if (rows.Count == 0)
        {
            var none = TextLine(Loc.S("settingsagents_tools.no_wsl_distribution_was_found"), 12, TextSecondary);
            rows.Add(new Border { Child = none, MinHeight = 44, Padding = new Thickness(0, 13, 0, 13) });
        }
        Group([.. rows]);
    }

    private static (string, bool) WslStatus(NoticeCenter center, string name)
    {
        if (!center.WslStates.TryGetValue(name, out var state)) return ("", false);
        if (state.State == WslAgentState.Idle)
            return (Loc.S("settingsnotices.nothing_of_yours_runs_there_any"), false);
        var (text, warning) = state.State switch
        {
            WslAgentState.NotRunning => (Loc.S("settingsnotices.the_distribution_is_not_running_it"), false),
            WslAgentState.NotPackaged => (state.Detail.Length > 0
                ? Loc.S("settingsnotices.this_build_has_no_agent_for", state.Detail)
                : Loc.S("settingsnotices.this_build_has_no_wsl_agent"), true),
            WslAgentState.Unsupported => (Loc.S("settingsnotices.no_agent_runs_on_this_distribution", state.Detail), true),
            WslAgentState.Installing => (Loc.S("settingsnotices.installing_the_agent"), false),
            WslAgentState.Starting => (Loc.S("settingsnotices.starting"), false),
            WslAgentState.Server or WslAgentState.Monitor => (Loc.S("settingsnotices.receiving"), false),
            WslAgentState.MonitorDenied => (Loc.S("settingsnotices.another_notification_service_runs_and_th"), true),
            WslAgentState.NoBus => (Loc.S("settingsnotices.no_session_bus_is_available_the"), true),
            WslAgentState.Failed => (Loc.S("settingsnotices.connection_failed_trying_again_later") + (state.Detail.Length > 0 ? Loc.S("common.text") + state.Detail + Loc.S("common.text_3") : ""), true),
            _ => ("", false)
        };
        if (!state.Conflict) return (text, warning);
        return (text + Loc.S("settingsnotices.a_file_of_your_own_of"), true);
    }

    private void NoticeSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.S("common.width"), S.NoticesWidth, 440, 1200, value => Resize(s => s.NoticesWidth = value, PanelPage.Notices)); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.S("common.height"), S.NoticesHeight, 140, 400, value => Resize(s => s.NoticesHeight = value, PanelPage.Notices)); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
    }

#if !ENABLE_MAIL
    private void NoticeCodesSection()
    {
        SectionTitle(Loc.S("settingsmail.verification_codes"));
        var hide = Toggle(Loc.S("settingsmail.hide_verification_codes"), S.NoticeCodes, value => Change(s => s.NoticeCodes = value, PanelRefresh.Notices),
            help: Loc.S("settingsmail.hides_a_recognized_code_with_dots"));
        hide.IsEnabled = S.NoticeCodeCopy;
        Group(Toggle(Loc.S("settingsmail.recognize_verification_codes"), S.NoticeCodeCopy, value => { Change(s => s.NoticeCodeCopy = value, PanelRefresh.Notices); hide.IsEnabled = value; },
                help: Loc.S("settingsnotices.recognizes_a_verification_code_in_app")),
            hide);
    }
#endif
}
