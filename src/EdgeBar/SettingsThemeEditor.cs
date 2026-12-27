using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private bool _themeAdvancedOpen, _themeReadabilityOpen, _themeRebuildQueued;

    private static (string Chinese, string English, string[] Keys)[] TokenGroups =>
    [
        ("文字", "Text", ["textPrimary", "textSecondary", "textTertiary", "menuDetail"]),
        ("强调与状态", "Accent and states", ["accent", "onAccent", "danger", "success", "caution", "working", "reminder", "liked", "rangeFill"]),
        ("时间与律动条", "Clock and equalizer", ["clock", "equalizer"]),
        ("面板与收起形态", "Panel and collapsed view", ["surface", "rim", "shadow", "indicator", "indicatorProgress", "coverPlaceholder", "coverOutline"]),
        ("控件", "Controls", ["hairline", "track", "ringTrack", "fill", "fillSelected", "hover", "pressed", "outline", "input", "scrollThumb", "switchFill", "seekRail", "rowDivider", "rowHover"]),
        ("弹出层与提示", "Pop-ups and tooltips", ["popup", "popupBorder", "tooltip", "tooltipBorder", "bubble", "bubbleBorder"]),
    ];

    private static string AppColorName(string key) => key switch
    {
        "claude" => "Claude", "codex" => "Codex", "antigravity" => "Antigravity", "cursor" => "Cursor",
        "grokBot" => "Grok Bot", "opencode" => "OpenCode", "commandcode" => "Command Code", "muse" => "Muse",
        "manual" => Loc.S("settingsthemeeditor.sources_entered_by_hand"), "other" => Loc.S("settingsthemeeditor.other_apps"),
        "warning" => Loc.S("common.warning_2"), "critical" => Loc.S("common.critical"), _ => key
    };

    private void ThemeEditor(PanelThemeInfo theme)
    {
        var palette = PanelTheme.PaletteOf(theme);
        var draft = PanelTheme.DraftOf(theme.Id);
        Button? undoAll = null;
        if (draft is not null)
        {
            undoAll = ActionButton(Loc.S("settingsthemeeditor.undo_all_changes"), () => { PanelTheme.Discard(theme.Id); RebuildThemePage(); });
            undoAll.Style = (Style)FindResource("SettingsLink");
        }
        SectionTitle(Loc.S("settingsthemeeditor.colors"), undoAll, () => Loc.S("settingsthemeeditor.changes_take_effect_only_once_saved"));
        Group(
            ColorRow(theme, palette, draft, PanelThemes.BackgroundKey, Loc.S("settingsthemeeditor.background"), Loc.S("settingsthemeeditor.the_surface_of_the_notch_capsule"), seed: true),
            ColorRow(theme, palette, draft, PanelThemes.ForegroundKey, Loc.S("settingsthemeeditor.foreground"), Loc.S("settingsthemeeditor.primary_text_secondary_text_dividers_and"), seed: true),
            ColorRow(theme, palette, draft, PanelThemes.AccentKey, Loc.S("settingsthemeeditor.accent"), Loc.S("settingsthemeeditor.keyboard_focus_and_chosen_dates"), seed: true));

        var toggle = ActionButton((_themeAdvancedOpen ? Loc.S("settingsthemeeditor.hide_advanced") : Loc.S("settingsthemeeditor.advanced")) + (_themeAdvancedOpen ? " ▴" : " ▾"),
            () => { _themeAdvancedOpen = !_themeAdvancedOpen; RebuildThemePage(); });
        toggle.Style = (Style)FindResource("SettingsLink"); toggle.HorizontalAlignment = HorizontalAlignment.Left; toggle.Margin = new Thickness(0, -12, 0, 20);
        AutomationProperties.SetName(toggle, Loc.S("settingsthemeeditor.advanced_color_settings"));
        Target.Children.Add(toggle);
        if (!_themeAdvancedOpen) return;

        foreach (var (chinese, english, keys) in TokenGroups)
        {
            SectionTitle(Loc.T(chinese, english));
            Group([.. keys.Select(key => PanelThemes.Tokens.First(token => token.Key == key)).Select(token => ColorRow(theme, palette, draft, token.Key, Loc.T(token.Chinese, token.English), TokenNote(token)))]);
        }
        SectionTitle(Loc.S("settingsthemeeditor.default_app_colors"), help: () => Loc.S("settingsthemeeditor.application_columns_without_a_color_chos"));
        Group([.. PanelThemes.AppKeys.Select(key => ColorRow(theme, palette, draft, key, AppColorName(key), "apps." + key, app: true))]);
        SectionTitle(Loc.S("settingsthemeeditor.effects"));
        string Percent(double value) => (value * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
        string Units(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        Group(
            EffectRow(theme, draft, palette, "rimWidth", Loc.S("settingsthemeeditor.rim_width"), .25, value => Units(value) + " DIP"),
            EffectRow(theme, draft, palette, "shadowBlur", Loc.S("settingsthemeeditor.shadow_blur"), 1, Units),
            EffectRow(theme, draft, palette, "shadowDepth", Loc.S("settingsthemeeditor.shadow_depth"), 1, Units),
            EffectRow(theme, draft, palette, "shadowOpacity", Loc.S("settingsthemeeditor.shadow_opacity"), .01, Percent),
            EffectRow(theme, draft, palette, "scanlines", Loc.S("settingsthemeeditor.scan_lines"), .01, Percent),
            EffectRow(theme, draft, palette, "glass", Loc.S("settingsthemeeditor.liquid_glass_sheen"), .05, Percent));
        var rest = TextLine(Loc.S("settingsthemeeditor.the_surface_and_rim_gradients_the"), 11.5, TextTertiary);
        rest.TextWrapping = TextWrapping.Wrap; rest.Margin = new Thickness(0, -16, 0, 28);
        Target.Children.Add(rest);
    }

    private static string TokenNote(PanelThemeToken token)
        => "colors." + token.Key + (token.Minimum > 0 ? Loc.S("settingsthemeeditor.at_least_1", token.Minimum) : "");

    private Grid ColorRow(PanelThemeInfo theme, PanelPalette palette, PanelThemeDraft? draft, string key, string title, string note, bool seed = false, bool app = false)
    {
        var written = app ? palette.WrittenApps[key] : palette.WrittenColors[key];
        bool changed = draft is not null && (app ? draft.Apps.ContainsKey(key) : draft.Colors.ContainsKey(key));
        if (!app && palette.Adjustments.FirstOrDefault(adjustment => adjustment.Key == key) is { } adjusted)
            note += Loc.S("settingsthemeeditor.shown_as_to_stay_readable", adjusted.After);
        var subtitle = TextLine(note, 11, TextTertiary); subtitle.TextWrapping = TextWrapping.Wrap;

        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        if (changed)
        {
            var mark = TextLine(Loc.S("settingsthemeeditor.unsaved"), 11.5, TextSecondary); mark.VerticalAlignment = VerticalAlignment.Center; mark.Margin = new Thickness(0, 0, 10, 0);
            mark.SetResourceReference(TextBlock.ForegroundProperty, "SettingsAccent");
            controls.Children.Add(mark);
            if (!seed)
            {
                var undo = ActionButton(Loc.S("mainwindow_noticeagenda.undo"), () => EditTheme(theme, (d, file) => { if (app) d.SetApp(file, key, null); else d.SetColor(file, key, null); }));
                undo.Style = (Style)FindResource("SettingsLink"); undo.VerticalAlignment = VerticalAlignment.Center; undo.Margin = new Thickness(0, 0, 12, 0);
                AutomationProperties.SetName(undo, Loc.S("settingsthemeeditor.undo_change_to") + title);
                controls.Children.Add(undo);
            }
        }
        controls.Children.Add(ColorChip(title, written, palette.Surface, changed && !seed, value =>
        {
            if (seed) { if (value is { } picked) EditTheme(theme, (d, file) => { foreach (var (token, color) in PanelThemes.Derive(PanelTheme.PaletteOf(PanelTheme.ShownTheme), key, picked)) d.SetColor(file, token, color); }); }
            else EditTheme(theme, (d, file) => { if (value is not { } color) { if (app) d.SetApp(file, key, null); else d.SetColor(file, key, null); }
                else if (app) d.SetApp(file, key, color.WithAlpha(255)); else d.SetColor(file, key, color.WithAlpha(written.A)); });
        }));
        return Row(title, controls, subtitle);
    }

    private Button ColorChip(string title, ThemeColor color, ThemeColor surface, bool canUndo, Action<ThemeColor?> choose)
    {
        var swatch = new Ellipse { Width = 14, Height = 14, Fill = UI.Brush(color.Over(surface).ToString()), Stroke = UI.Brush(_palette.Border), StrokeThickness = 1 };
        var line = new MarkedLine(swatch, TextLine(color.ToString(), 12, TextPrimary), 8);
        var chip = new Button { Style = (Style)FindResource("SettingsButton"), Content = line, MinWidth = 120, HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder), Padding = new Thickness(10, 5, 12, 5) };
        AutomationProperties.SetName(chip, title + " " + color); chip.ToolTip = Loc.S("settingsthemeeditor.choose_a_color");
        var popup = new Popup { PlacementTarget = chip, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Child = ColorPicker(color.WithAlpha(255).ToString(), !canUndo, value =>
        {
            popup.IsOpen = false;
            PopupMotion.AfterClose(() => choose(value.Length == 0 ? null : ThemeColor.Parse(value)));
        }, Loc.S("mainwindow_noticeagenda.undo"));
        TogglePopup(chip, popup);
        return chip;
    }

    private Grid EffectRow(PanelThemeInfo theme, PanelThemeDraft? draft, PanelPalette palette, string key, string title, double tick, Func<double, string> format)
    {
        var (min, max, _) = PanelThemes.EffectRange(key);
        double value = PanelThemes.Effect(palette.Effects, key);
        bool changed = draft?.Effects.ContainsKey(key) == true;
        var row = new Grid { Height = 44 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(174) }); row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(SettingLabel(title));
        var slider = new Slider { Style = (Style)FindResource("SettingsSlider"), Minimum = min, Maximum = max, Value = value, SmallChange = tick, LargeChange = tick * 4,
            TickFrequency = tick, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        AutomationProperties.SetName(slider, title);
        Grid.SetColumn(slider, 1); row.Children.Add(slider);
        var shown = TextLine(format(value), 12, TextSecondary); shown.Width = 64; shown.TextAlignment = TextAlignment.Right; shown.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(shown, 2); row.Children.Add(shown);
        var state = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), MinWidth = 104 };
        if (changed)
        {
            var mark = TextLine(Loc.S("settingsthemeeditor.unsaved"), 11.5, TextSecondary); mark.VerticalAlignment = VerticalAlignment.Center; mark.Margin = new Thickness(0, 0, 10, 0);
            mark.SetResourceReference(TextBlock.ForegroundProperty, "SettingsAccent");
            var undo = ActionButton(Loc.S("mainwindow_noticeagenda.undo"), () => EditTheme(theme, (d, file) => d.SetEffect(file, key, null)));
            undo.Style = (Style)FindResource("SettingsLink"); undo.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(undo, Loc.S("settingsthemeeditor.undo_change_to") + title);
            state.Children.Add(mark); state.Children.Add(undo);
        }
        Grid.SetColumn(state, 3); row.Children.Add(state);
        slider.ValueChanged += (_, _) =>
        {
            double next = Math.Round(Math.Round(slider.Value / tick) * tick, 4);
            shown.Text = format(next);
            var current = PanelTheme.ShownTheme;
            if (current.Id != theme.Id) return;
            PanelTheme.Edit(current, d => d.SetEffect(current.File, key, next));
            if (Mouse.LeftButton == MouseButtonState.Released) QueueThemeRebuild();
        };
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => QueueThemeRebuild()));
        slider.PreviewMouseLeftButtonUp += (_, _) => QueueThemeRebuild();
        return row;
    }

    private void QueueThemeRebuild()
    {
        if (_themeRebuildQueued) return;
        _themeRebuildQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _themeRebuildQueued = false;
            if (IsLoaded && _page == ThemePage) RebuildThemePage();
        });
    }
    private void RebuildThemePage() { _themesFresh = true; ShowPage(ThemePage); }

    private void EditTheme(PanelThemeInfo theme, Action<PanelThemeDraft, PanelThemeFile> edit)
    {
        var current = PanelTheme.ShownTheme;
        if (current.Id == theme.Id) PanelTheme.Edit(current, draft => edit(draft, current.File));
        if (current.Id == theme.Id) RebuildThemePage(); else { _themesFresh = false; ShowPage(ThemePage); }
    }

    private List<FrameworkElement> ReadabilityRows(IReadOnlyList<PanelThemeAdjustment> adjustments)
    {
        if (adjustments.Count == 0) return [];
        int count = adjustments.Count;
        var toggle = ActionButton(Loc.T($"已调整 {count} 项颜色", $"{count} color{(count == 1 ? "" : "s")} adjusted") + (_themeReadabilityOpen ? " ▴" : " ▾"),
            () => { _themeReadabilityOpen = !_themeReadabilityOpen; RebuildThemePage(); });
        toggle.Style = (Style)FindResource("SettingsLink");
        AutomationProperties.SetName(toggle, _themeReadabilityOpen ? Loc.S("settingsthemeeditor.hide_readability_adjustments") : Loc.S("settingsthemeeditor.show_readability_adjustments"));
        var rows = new List<FrameworkElement>
        {
            Row(Loc.S("settingsthemeeditor.readability"), toggle, help: () => Loc.S("settingsthemeeditor.to_keep_text_and_figures_readable"))
        };
        if (_themeReadabilityOpen) rows.AddRange(adjustments.Select(AdjustmentRow));
        return rows;
    }

    private Grid AdjustmentRow(PanelThemeAdjustment adjustment)
    {
        var token = PanelThemes.Tokens.FirstOrDefault(token => token.Key == adjustment.Key);
        string name = token is not null ? Loc.T(token.Chinese, token.English) : Loc.S("settingsthemeeditor.app_color") + AppColorName(adjustment.Key);
        var row = new Grid { MinHeight = 34, Margin = new Thickness(16, 0, 0, 0), ToolTip = adjustment.Describe() };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = TextLine(name, 12, TextSecondary); label.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(label);
        var values = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string ratio = adjustment.Ratio.ToString("0.0", CultureInfo.InvariantCulture), minimum = adjustment.Minimum.ToString("0.#", CultureInfo.InvariantCulture);
        var contrast = TextLine(Loc.S("settingsthemeeditor.contrast_1_needs_1", ratio, minimum), 11.5, TextTertiary);
        contrast.VerticalAlignment = VerticalAlignment.Center; contrast.Margin = new Thickness(0, 0, 16, 0);
        values.Children.Add(contrast);
        void Color(string hex)
        {
            var swatch = new Ellipse { Width = 10, Height = 10, Fill = UI.Brush(hex), Stroke = UI.Brush(_palette.Border), StrokeThickness = 1 };
            values.Children.Add(new MarkedLine(swatch, TextLine(hex, 11.5, TextSecondary), 5));
        }
        Color(adjustment.Before);
        var arrow = TextLine("→", 11.5, TextTertiary); arrow.VerticalAlignment = VerticalAlignment.Center; arrow.Margin = new Thickness(8, 0, 8, 0); values.Children.Add(arrow);
        Color(adjustment.After);
        if (!adjustment.Reached)
        {
            var note = TextLine(Loc.S("settingsthemeeditor.not_fully_reached"), 11.5, _palette.Dark ? "#F0A6AA" : "#B12E3A"); note.VerticalAlignment = VerticalAlignment.Center; note.Margin = new Thickness(10, 0, 0, 0);
            values.Children.Add(note);
        }
        Grid.SetColumn(values, 1); row.Children.Add(values);
        return row;
    }

    private Button SaveCard(string label, string? color, Action save)
    {
        var card = ActionButton("", save);
        card.Style = (Style)FindResource("SettingsSaveCard"); card.Content = null; card.Tag = label; card.Margin = new Thickness(6, 3, 6, 6);
        if (color is null) card.SetResourceReference(ForegroundProperty, "SettingsAccent"); else card.Foreground = UI.Brush(color);
        return card;
    }
    private string OverwriteColor => CautionColor;
    private string CautionColor => _palette.Caution;

    private Button OverwriteCard(PanelThemeInfo theme)
    {
        var card = SaveCard(Loc.S("settingsthemeeditor.overwrite_current_theme"), OverwriteColor, OverwriteThemeDraft);
        card.BorderBrush = UI.Brush("#529DFF");
        card.ToolTip = Loc.S("settingsthemeeditor.writes_the_unsaved_changes_into_the", theme.DisplayName);
        AutomationProperties.SetName(card, Loc.S("settingsthemeeditor.overwrite_current_theme_2") + theme.DisplayName);
        return card;
    }

    private void OverwriteThemeDraft()
    {
        var theme = PanelTheme.ShownTheme;
        if (theme.Path is not { } path || PanelTheme.DraftOf(theme.Id) is not { } draft) return;
        try { File.WriteAllText(path, PanelThemes.WriteDraft(File.ReadAllText(path), draft)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { SaveStatus(Loc.S("settingsthemeeditor.could_not_save_the_theme") + ex.Message, true); return; }
        PanelTheme.Discard(theme.Id);
        SaveStatus("");
        ShowSavedTheme(reload: true);
    }

    private void SaveThemeDraftAsNew()
    {
        var theme = PanelTheme.ShownTheme;
        if (PanelTheme.DraftOf(theme.Id) is not { } draft) return;
        try
        {
            var created = PanelThemes.SaveDraftAsNew(PanelTheme.Folder, theme, draft);
            PanelTheme.Discard(theme.Id);
            PanelTheme.Reload();
            ChooseOwnTheme(created);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { SaveStatus(Loc.S("settingsthemeeditor.could_not_save_the_theme") + ex.Message, true); return; }
        SaveStatus("");
        ShowSavedTheme(reload: false);
    }

    private void ShowSavedTheme(bool reload)
    {
        _themesFresh = !reload; ShowPage(ThemePage);
        _preview = true; _app.PreviewPanel.Preview(true);
    }

    private void ChooseOwnTheme(string path)
    {
        _themeStamp = ThemeFolderStamp();
        var id = PanelTheme.UserThemes.FirstOrDefault(t => t.Usable && string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase))?.Id;
        if (id is not null) Change(s => { var kept = ThemeChoices.From(s); ChooseTheme(s, id); kept.ApplyTo(s); });
    }
}
