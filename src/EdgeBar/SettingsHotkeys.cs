using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private Action? _stopHotkeyRecording;
    private readonly HashSet<Action> _hotkeyRows = [];
    private const double HotkeyBoxWidth = 180;
    private const double ArrowBoxWidth = 200;
    private static readonly ControlTemplate HotkeyBoxTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate TargetType='Button' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
        "<Border Background='Transparent'><ContentPresenter VerticalAlignment='Center'/></Border></ControlTemplate>");
    internal const int HotkeysPage = 11;

    private void HotkeysSettings()
    {
        SectionTitle(Loc.S("settingshotkeys.expand_and_show"));
        Group([.. new[] { HotkeyKind.Hide, HotkeyKind.Expand, HotkeyKind.CycleStyle, HotkeyKind.LineStyle }.Select(HotkeyRow)]);
        SectionTitle(Loc.S("settingshotkeys.switch_pages"));
        Group([.. Enumerable.Range(0, 10).Select(place => HotkeyRow(HotkeyKind.Page1 + place))]);
        SectionTitle(Loc.S("settingshotkeys.position_and_size"));
        Group([.. new[] { HotkeyKind.Move, HotkeyKind.Resize }.Select(HotkeyRow)]);
        SectionTitle(Loc.S("settingshotkeys.other"));
        Group([.. new[] { HotkeyKind.ClickThrough, HotkeyKind.HoldClickThrough, HotkeyKind.OpenSettings, HotkeyKind.Refresh, HotkeyKind.NextProfile, HotkeyKind.Notices, HotkeyKind.DockMenu, HotkeyKind.ReleaseMemory }.Select(HotkeyRow)]);
    }

    private static string HotkeyTitle(HotkeyKind kind) => kind switch
    {
        HotkeyKind.Hide => Loc.S("settingshotkeys.hide_show_notch_capsule_or_bar"),
        HotkeyKind.Expand => Loc.S("settingshotkeys.expand_collapse_panel"),
        HotkeyKind.Resize => Loc.S("settingshotkeys.resize_panel"),
        HotkeyKind.Move => Loc.S("settingshotkeys.move_notch_capsule_or_bar"),
        HotkeyKind.ClickThrough => Loc.S("settingshotkeys.mouse_pass_through_on_off"),
        HotkeyKind.HoldClickThrough => Loc.S("settingshotkeys.temporary_mouse_pass_through"),
        HotkeyKind.OpenSettings => Loc.S("settingshotkeys.open_close_settings"),
        HotkeyKind.Refresh => Loc.S("settingshotkeys.sync_usage_now"),
        HotkeyKind.CycleStyle => Loc.S("settingshotkeys.switch_notch_capsule_or_bar"),
        HotkeyKind.LineStyle => Loc.S("settingshotkeys.switch_between_bar_and_notch_or"),
        HotkeyKind.NextProfile => Loc.S("settingshotkeys.switch_to_the_next_profile"),
        HotkeyKind.Notices => Loc.S("settingshotkeys.open_notices"),
        HotkeyKind.DockMenu => Loc.S("settingshotkeys.open_dock_quick_menu"),
        HotkeyKind.ReleaseMemory => Loc.S("settingshotkeys.free_memory"),
        _ => Loc.S("settingshotkeys.expand_collapse_page", PagePlace(kind) + 1)
    };

    private static string? HotkeyHelp(HotkeyKind kind) => kind switch
    {
        HotkeyKind.Resize => Loc.S("settingshotkeys.when_expanded_changes_the_current_page"),
        HotkeyKind.Move => Loc.S("settingshotkeys.the_notch_and_the_bar_move"),
        HotkeyKind.ClickThrough => Loc.S("settingshotkeys.turns_mouse_pass_through_on_or"),
        HotkeyKind.HoldClickThrough => Loc.S("settingshotkeys.clicks_go_through_the_panel_while"),
        HotkeyKind.OpenSettings => Loc.S("settingshotkeys.opens_the_settings_window_press_again"),
        HotkeyKind.Refresh => Loc.S("settingshotkeys.reads_ai_usage_and_model_consumption"),
        HotkeyKind.CycleStyle => Loc.S("settingshotkeys.cycles_the_collapsed_style_notch_capsule"),
        HotkeyKind.LineStyle => Loc.S("settingshotkeys.turns_the_notch_or_capsule_into"),
        HotkeyKind.NextProfile => Loc.S("settingshotkeys.switches_to_the_next_profile_in"),
        HotkeyKind.Notices => Loc.S("settingshotkeys.with_a_notice_on_screen_opens"),
        HotkeyKind.DockMenu => Loc.S("settingshotkeys.opens_the_dock_quick_launch_menu"),
        HotkeyKind.ReleaseMemory => Loc.S("settingshotkeys.frees_caches_now_lowering_the_memory"),
        _ => null
    };

    private static int PagePlace(HotkeyKind kind) => kind - HotkeyKind.Page1;

    private static string HotkeyName(HotkeyKind kind) => "“" + HotkeyTitle(kind) + "”";

    private FrameworkElement HotkeyRow(HotkeyKind kind)
    {
        string title = HotkeyTitle(kind);
        Func<string>? help = HotkeyHelp(kind) is { } helpText ? () => helpText : null;
        bool arrows = HotkeyText.IsArrows(kind);
        bool bareOk = HotkeyText.AllowsBareKey(kind);
        string waiting = arrows ? Loc.S("settingshotkeys.press_ctrl_shift_or_win")
            : bareOk ? Loc.S("settingshotkeys.press_a_key_or_combination")
            : Loc.S("settingshotkeys.press_a_combination");
        string Saved() => S.Hotkey(kind);
        IEnumerable<(string Text, string Name)> Others() => Enum.GetValues<HotkeyKind>()
            .Where(other => other != kind && (arrows || !HotkeyText.IsArrows(other)) && (other != HotkeyKind.Notices || S.NoticesEnabled))
            .Select(other => (S.Hotkey(other), HotkeyName(other)));

        var text = TextLine("", 12, TextPrimary);
        text.VerticalAlignment = VerticalAlignment.Center; text.TextTrimming = TextTrimming.CharacterEllipsis; text.Margin = new Thickness(10, 0, 32, 0);
        var box = new Button
        {
            Template = HotkeyBoxTemplate, Content = text, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand,
            FocusVisualStyle = (Style)FindResource("SettingsFocus")
        };
        Grid.SetColumnSpan(box, 2);
        AutomationProperties.SetName(box, arrows ? Loc.S("settingshotkeys.other_modifiers_of", title) : title);
        var cross = new Path { Data = System.Windows.Media.Geometry.Parse("M 1,1 L 9,9 M 9,1 L 1,9"), StrokeThickness = 1.3, Width = 10, Height = 10 };
        cross.SetBinding(Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var clear = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Content = cross, Width = 24, Height = 24, Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(clear, 1);
        AutomationProperties.SetName(clear, Loc.S("settingshotkeys.clear", title));
        clear.ToolTip = Loc.S("settingsdevices.clear");
        ToolTipService.SetShowOnDisabled(clear, false);
        var inner = new Grid();
        inner.ColumnDefinitions.Add(new ColumnDefinition()); inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var slot = new Border { Background = System.Windows.Media.Brushes.Transparent, Width = 27 }; Grid.SetColumn(slot, 1);
        inner.Children.Add(box); inner.Children.Add(slot); inner.Children.Add(clear);
        var chrome = new Border
        {
            Child = inner, Width = arrows ? ArrowBoxWidth : HotkeyBoxWidth, Height = 30, CornerRadius = new CornerRadius(6), Background = UI.Brush(_palette.Input),
            BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center
        };
        var note = TextLine("", 11.5, _palette.Dark ? "#F0A6AA" : "#B12E3A");
        note.TextWrapping = TextWrapping.Wrap; note.TextTrimming = TextTrimming.CharacterEllipsis; note.MaxWidth = 300; note.MaxHeight = 34; note.HorizontalAlignment = HorizontalAlignment.Right;
        note.TextAlignment = TextAlignment.Right; note.Margin = new Thickness(0, 0, 12, 0);
        note.VerticalAlignment = VerticalAlignment.Center; note.Visibility = Visibility.Hidden;
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Assertive);

        bool recording = false, swallowKeyUp = false;
        var held = HotkeyModifiers.None;
        void Note(string message) { note.Text = message; note.ToolTip = message.Length > 0 ? message : null; note.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Hidden; }
        void Show()
        {
            string saved = Saved();
            text.Text = recording ? waiting
                : saved.Length == 0 ? (arrows ? Loc.S("settingshotkeys.click_then_ctrl_shift_or_win")
                    : bareOk ? Loc.S("settingshotkeys.not_set_single_key_ok")
                    : Loc.S("settingshotkeys.not_set"))
                : arrows && HotkeyText.ArrowExtras(saved) is { Length: > 0 } extras ? extras : HotkeyDisplay(saved, bareOk);
            text.Foreground = UI.Brush(recording ? TextSecondary : saved.Length == 0 ? TextTertiary : TextPrimary);
            box.ToolTip = !recording && saved.Length > 0 ? HotkeyDisplay(saved, bareOk) : null;
            chrome.BorderBrush = UI.Brush(recording ? _palette.Accent : _palette.InputBorder);
            clear.IsEnabled = saved.Length > 0; clear.Opacity = clear.IsEnabled ? 1 : .35;
            if (!recording) Note(HotkeyProblem(kind, saved, Others()));
            AutomationProperties.SetHelpText(box, (saved.Length == 0 ? Loc.S("settingshotkeys.not_set_2") : HotkeyDisplay(saved, bareOk) + Loc.S("settingshotkeys.text")) + help?.Invoke());
        }
        Action stop = null!;
        void Start()
        {
            if (recording) return;
            _stopHotkeyRecording?.Invoke();
            recording = true; _stopHotkeyRecording = stop; held = HotkeyModifiers.None;
            SuspendAppHotkeys();
            box.Focus(); Note(""); Show();
        }
        stop = () =>
        {
            if (!recording) return;
            recording = false;
            if (_stopHotkeyRecording == stop) _stopHotkeyRecording = null;
            ResumeAppHotkeys();
            Show();
        };
        box.Click += (_, _) => { if (!recording) Start(); };
        bool Save(string gesture)
        {
            if (Others().FirstOrDefault(other => SameHotkey(gesture, other.Text)) is { Name: { } clash })
            {
                Note(Loc.S("settingshotkeys.this_is_already_choose_another_combinati", clash));
                text.Text = waiting; text.Foreground = UI.Brush(TextSecondary); held = HotkeyModifiers.None;
                return false;
            }
            Change(s => s.SetHotkey(kind, gesture));
            return true;
        }
        void ShowHeld()
        {
            var extras = HotkeyGesture.FromWpf(CurrentModifiers()) & ~HotkeyModifiers.Alt;
            text.Text = extras == HotkeyModifiers.None ? waiting : HotkeyText.FormatModifiers(extras) + "…";
            text.Foreground = UI.Brush(extras == HotkeyModifiers.None ? TextSecondary : TextPrimary);
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (!recording) return;
            var key = HotkeyGesture.KeyOf(e);
            if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed) return;
            e.Handled = true;
            var modifiers = CurrentModifiers();
            if (arrows)
            {
                held |= HotkeyGesture.FromWpf(modifiers) & ~HotkeyModifiers.Alt;
                if (IsModifierKey(key)) { if (held != HotkeyModifiers.None) Note(""); ShowHeld(); return; }
                if (held == HotkeyModifiers.None)
                {
                    Note(Loc.S("settingshotkeys.press_ctrl_shift_or_win_one"));
                    text.Text = waiting; text.Foreground = UI.Brush(TextSecondary);
                    return;
                }
                if (Save(HotkeyText.FromArrowExtras(held))) { swallowKeyUp = true; stop(); }
                return;
            }
            if (IsModifierKey(key))
            {
                text.Text = ModifierDisplay(modifiers) + "+…"; text.Foreground = UI.Brush(TextPrimary);
                return;
            }
            if (IsCharacterKey(key) && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0)
            {
                Note(Loc.S("settingshotkeys.letter_digit_and_other_character_keys"));
                text.Text = waiting; text.Foreground = UI.Brush(TextSecondary);
                return;
            }
            string gesture = FormatHotkey(modifiers, key, bareOk);
            if (gesture.Length == 0)
            {
                Note(bareOk
                    ? Loc.S("settingshotkeys.use_a_single_key_such_as")
                    : Loc.S("settingshotkeys.hold_ctrl_alt_shift_or_win"));
                text.Text = waiting; text.Foreground = UI.Brush(TextSecondary);
                return;
            }
            if (Save(gesture)) { swallowKeyUp = true; stop(); }
        };
        box.PreviewKeyUp += (_, e) =>
        {
            if (!recording && !swallowKeyUp) return;
            e.Handled = true;
            var key = HotkeyGesture.KeyOf(e);
            if (!recording && !IsModifierKey(key)) swallowKeyUp = false;
            if (recording && IsModifierKey(key))
            {
                var modifiers = CurrentModifiers();
                if (arrows)
                {
                    if (held != HotkeyModifiers.None && (HotkeyGesture.FromWpf(modifiers) & ~HotkeyModifiers.Alt) == HotkeyModifiers.None)
                    {
                        if (Save(HotkeyText.FromArrowExtras(held))) { swallowKeyUp = true; stop(); }
                    }
                    else ShowHeld();
                    return;
                }
                text.Text = modifiers == ModifierKeys.None ? waiting : ModifierDisplay(modifiers) + "+…";
            }
        };
        box.LostKeyboardFocus += (_, _) => { swallowKeyUp = false; stop(); };
        clear.Click += (_, _) => { stop(); Change(s => s.SetHotkey(kind, "")); Note(""); Show(); };

        FrameworkElement control = chrome;
        if (arrows)
        {
            var before = TextLine("Alt +", 12, TextSecondary); before.VerticalAlignment = VerticalAlignment.Center; before.Margin = new Thickness(0, 0, 8, 0);
            var after = TextLine(Loc.S("settingshotkeys.arrow_keys"), 12, TextSecondary); after.VerticalAlignment = VerticalAlignment.Center; after.Margin = new Thickness(8, 0, 0, 0);
            var parts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            parts.Children.Add(before); parts.Children.Add(chrome); parts.Children.Add(after);
            control = parts;
        }
        var row = new Grid { MinHeight = 44 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = SettingLabel(title, help); label.Margin = new Thickness(0, 0, 12, 0); row.Children.Add(label);
        Grid.SetColumn(note, 1); row.Children.Add(note);
        Grid.SetColumn(control, 2); row.Children.Add(control);
        Action refresh = () => { if (!recording) Show(); };
        row.Loaded += (_, _) => { if (_hotkeyRows.Add(refresh) && _hotkeyRows.Count == 1) WatchAppHotkeys(true); Show(); };
        row.Unloaded += (_, _) => { stop(); if (_hotkeyRows.Remove(refresh) && _hotkeyRows.Count == 0) WatchAppHotkeys(false); };
        Show();
        return row;
    }

    private void AppHotkeysChanged() { foreach (var refresh in _hotkeyRows.ToList()) refresh(); }

    private string HotkeyProblem(HotkeyKind kind, string saved, IEnumerable<(string Text, string Name)> others)
    {
        if (saved.Length == 0) return "";
        if (others.FirstOrDefault(other => SameHotkey(saved, other.Text)) is { Name: { } clash })
            return Loc.S("settingshotkeys.this_is_already_choose_another_combinati", clash);
        return AppHotkeyState(kind) switch
        {
            HotkeyStatus.InUse => Loc.S("settingshotkeys.another_program_already_uses_this_combin"),
            HotkeyStatus.Invalid => Loc.S("settingshotkeys.this_combination_is_not_recognized_recor"),
            HotkeyStatus.Duplicate => Loc.S("settingshotkeys.this_is_already_another_shortcut_choose"),
            _ => ""
        };
    }

    private static ModifierKeys CurrentModifiers()
    {
        var modifiers = Keyboard.Modifiers;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= ModifierKeys.Windows;
        return modifiers;
    }

    private static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private static string ModifierDisplay(ModifierKeys modifiers)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        return string.Join("+", parts);
    }

    private static string HotkeyDisplay(string saved, bool bareKeyOk = false)
    {
        if (HotkeyText.TryParseArrows(saved, out var arrowModifiers))
            return HotkeyText.Format(arrowModifiers, Loc.S("settingshotkeys.arrow_keys_2"));
        if (!ParseHotkey(saved, out var modifiers, out var key, bareKeyOk)) return saved;
        string name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (char)('0' + (key - Key.NumPad0)),
            Key.Add => "Num +", Key.Subtract => "Num -", Key.Multiply => "Num *", Key.Divide => "Num /", Key.Decimal => "Num .",
            Key.OemPlus => "=", Key.OemMinus => "-", Key.OemComma => ",", Key.OemPeriod => ".", Key.OemQuestion => "/", Key.OemSemicolon => ";",
            Key.OemQuotes => "'", Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]", Key.OemPipe => "\\", Key.OemTilde => "`",
            Key.Space => Loc.S("settingshotkeys.space"), Key.Return => "Enter", Key.Back => "Backspace", Key.Escape => "Esc",
            Key.CapsLock => "CapsLock", Key.PrintScreen => "PrintScreen",
            Key.PageUp => "PageUp", Key.PageDown => "PageDown", Key.Delete => "Delete", Key.Insert => "Insert",
            Key.Left => "←", Key.Right => "→", Key.Up => "↑", Key.Down => "↓",
            _ => key.ToString()
        };
        return modifiers == ModifierKeys.None ? name : ModifierDisplay(modifiers) + "+" + name;
    }

    private static bool ParseHotkey(string text, out ModifierKeys modifiers, out Key key, bool bareKeyOk = false)
        => HotkeyGesture.TryParse(text, out modifiers, out key, bareKeyOk);
    private static string FormatHotkey(ModifierKeys modifiers, Key key, bool bareKeyOk = false)
        => HotkeyGesture.Format(modifiers, key, bareKeyOk);
    private HotkeyStatus AppHotkeyState(HotkeyKind kind) => _app.StatusOf(kind);
    private void SuspendAppHotkeys() => _app.SuspendHotkeys();
    private void ResumeAppHotkeys() => _app.ResumeHotkeys();
    private EventHandler? _hotkeysChanged;
    private void WatchAppHotkeys(bool watch)
    {
        if (watch && _hotkeysChanged is null) { _hotkeysChanged = (_, _) => AppHotkeysChanged(); _app.HotkeysChanged += _hotkeysChanged; }
        else if (!watch && _hotkeysChanged is not null) { _app.HotkeysChanged -= _hotkeysChanged; _hotkeysChanged = null; }
    }

    private static bool SameHotkey(string first, string second) => HotkeyText.Overlap(first, second);

    private static bool IsCharacterKey(Key key)
        => key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9
               or Key.Space or Key.Add or Key.Subtract or Key.Multiply or Key.Divide or Key.Decimal
           || key.ToString().StartsWith("Oem", StringComparison.Ordinal);
}
