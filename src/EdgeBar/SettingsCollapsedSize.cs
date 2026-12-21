using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private Action? _refreshCollapsedRanges;
    private bool _updatingCollapsedRanges;

    private sealed class SizeControl
    {
        public required Grid Row;
        public required Slider Slider;
        public required TextBlock Note;
        public Action Refresh = () => { };
    }

    private bool Across(CompactStyle style) => style != CompactStyle.Capsule && S.CompactEdge(style) is ScreenEdge.Left or ScreenEdge.Right;

    private FrameworkElement EdgeRow(CompactStyle style) => MusicChoice(Loc.S("settingscollapsedsize.edge"), S.CompactEdge(style),
        [(ScreenEdge.Top, Loc.S("settingscollapsedsize.top")), (ScreenEdge.Bottom, Loc.S("settingscollapsedsize.bottom")), (ScreenEdge.Left, Loc.S("settingsclock.left")), (ScreenEdge.Right, Loc.S("settingsclock.right"))],
        value =>
        {
            if (S.CompactEdge(style) == value) return;
            Change(s => { if (style == CompactStyle.Line) s.LineEdge = value; else s.NotchEdge = value; });
        });

    private FrameworkElement? AnchorRow(CompactStyle style)
    {
        var edge = S.CompactEdge(style);
        if (!_app.PreviewPanel.TaskbarOn(edge)) return null;
        var chosen = AppSettings.Anchor(style, edge, style == CompactStyle.Line ? S.LineAnchor : S.NotchAnchor);
        return MusicChoice(Loc.S("settingscollapsedsize.hang_from"), chosen, [(EdgeAnchor.Screen, Loc.S("settingscollapsedsize.screen_edge")), (EdgeAnchor.Taskbar, Loc.S("settingscollapsedsize.taskbar_edge"))],
            value =>
            {
                _builtDock = (style, S.CompactEdge(style), value);
                ChangeCollapsed(s => { if (style == CompactStyle.Line) s.LineAnchor = value; else s.NotchAnchor = value; });
            });
    }

    private void CollapsedSizeOptions(CompactStyle style)
    {
        var reset = KeepPreview(ActionButton(Loc.S("settingscollapsedsize.reset_to_default_size"), () => ResetCollapsedSize(style))); reset.FontSize = 11;
        AutomationProperties.SetName(reset, Loc.S("settingscollapsedsize.reset_to_default_size_2", StyleName(style)));
        SectionTitle(Loc.S("settingscollapsedsize.size_and_position") + StyleName(style), reset);
        switch (style)
        {
            case CompactStyle.Notch:
            {
                bool across = Across(style);
                var edge = EdgeRow(style);
                var auto = AutoWidthRow(style);
                var width = SizeRow(across ? Loc.S("mainwindow_shelfdetail.length") : Loc.S("common.width"), S.NotchWidth, CollapsedLimits.NotchWidthMin, CollapsedLimits.NotchWidthMax, 1, v => ChangeCollapsed(s => { s.NotchWidth = v; s.NotchAutoWidth = false; }));
                var height = SizeRow(across ? Loc.S("settingscollapsedsize.content_size") : Loc.S("common.height"), S.NotchHeight, CollapsedLimits.NotchHeightMin, CollapsedLimits.NotchHeightMax, 1, v => ChangeCollapsed(s => s.NotchHeight = v),
                    help: across ? Loc.S("settingscollapsedsize.at_the_left_or_right_edge") : null);
                var offset = SizeRow(across ? Loc.S("settingscollapsedsize.vertical_offset") : Loc.S("settingscollapsedsize.horizontal_offset"), S.NotchOffsetX, 0, 0, 1, v => ChangeCollapsed(s => s.NotchOffsetX = v), centered: true, vertical: across);
                _refreshCollapsedRanges = () =>
                {
                    double shown = ShownWidth(style);
                    var limits = _app.PreviewPanel.CurrentCollapsedRanges(style, shown, S.NotchHeight);
                    SetCollapsedRange(width, limits.WidthMin, limits.WidthMax, shown);
                    SetAutoWidth(auto, width, S.NotchAutoWidth);
                    SetCollapsedRange(offset, -Whole(limits.OffsetMax), Whole(limits.OffsetMax), S.NotchOffsetX);
                };
                Group(Rows(edge, AnchorRow(style), auto, width.Row, height.Row, offset.Row));
                _builtDock = (style, S.NotchEdge, S.NotchAnchor);
                break;
            }
            case CompactStyle.Capsule:
            {
                var auto = AutoWidthRow(style);
                var width = SizeRow(Loc.S("common.width"), S.CapsuleWidth, CollapsedLimits.CapsuleWidthMin, CollapsedLimits.CapsuleWidthMax, 1, v => ChangeCollapsed(s => { s.CapsuleWidth = v; s.CapsuleAutoWidth = false; }));
                var height = SizeRow(Loc.S("common.height"), S.CapsuleHeight, CollapsedLimits.CapsuleHeightMin, CollapsedLimits.CapsuleHeightMax, 1, v => ChangeCollapsed(s => s.CapsuleHeight = v));
                var top = SizeRow(Loc.S("settingscollapsedsize.vertical_offset"), S.CapsuleTop, Math.Min(0, S.CapsuleTop), Math.Max(0, S.CapsuleTop), 1, v => ChangeCollapsed(s => s.CapsuleTop = v),
                    help: Loc.S("settingscollapsedsize.distance_between_the_capsule_and_the"));
                var offset = SizeRow(Loc.S("settingscollapsedsize.horizontal_offset"), S.CapsuleOffsetX, 0, 0, 1, v => ChangeCollapsed(s => s.CapsuleOffsetX = v), centered: true);
                _refreshCollapsedRanges = () =>
                {
                    double shown = ShownWidth(style);
                    var limits = _app.PreviewPanel.CurrentCollapsedRanges(style, shown, S.CapsuleHeight);
                    SetCollapsedRange(width, limits.WidthMin, limits.WidthMax, shown);
                    SetAutoWidth(auto, width, S.CapsuleAutoWidth);
                    SetCollapsedRange(top, -Whole(-limits.TopMin), Whole(limits.TopMax), S.CapsuleTop);
                    SetCollapsedRange(offset, -Whole(-limits.OffsetMin), Whole(limits.OffsetMax), S.CapsuleOffsetX);
                };
                Group(auto, width.Row, height.Row, top.Row, offset.Row);
                _builtDock = null;
                break;
            }
            default:
            {
                var length = SizeRow(Loc.S("mainwindow_shelfdetail.length"), S.LineLength, CollapsedLimits.LineLengthMin, CollapsedLimits.LineLengthMax, 1, v => ChangeCollapsed(s => s.LineLength = v));
                var thickness = SizeRow(Loc.S("settingscollapsedsize.thickness"), S.LineThickness, CollapsedLimits.LineThicknessMin, CollapsedLimits.LineThicknessMax, CollapsedLimits.LineThicknessStep, v => ChangeCollapsed(s => s.LineThickness = CollapsedGeometry.RoundLineThickness(v)));
                bool across = Across(style);
                var edge = EdgeRow(style);
                var top = SizeRow(Loc.S("settingscollapsedsize.distance_from_edge"), S.LineTop, CollapsedLimits.LineTopMin, CollapsedLimits.LineTopMax, 1, v => ChangeCollapsed(s => s.LineTop = v));
                var offset = SizeRow(across ? Loc.S("settingscollapsedsize.vertical_offset") : Loc.S("settingscollapsedsize.horizontal_offset"), S.LineOffsetX, 0, 0, 1, v => ChangeCollapsed(s => s.LineOffsetX = v), centered: true, vertical: across);
                _refreshCollapsedRanges = () =>
                {
                    var limits = _app.PreviewPanel.CurrentCollapsedRanges(style, S.LineLength, S.LineThickness);
                    SetCollapsedRange(length, limits.WidthMin, limits.WidthMax, S.LineLength);
                    SetCollapsedRange(top, CollapsedLimits.LineTopMin, Math.Min(CollapsedLimits.LineTopMax, Whole(limits.TopMax)), S.LineTop);
                    SetCollapsedRange(offset, -Whole(limits.OffsetMax), Whole(limits.OffsetMax), S.LineOffsetX);
                };
                Group(Rows(edge, AnchorRow(style), length.Row, thickness.Row, top.Row, offset.Row));
                _builtDock = (style, S.LineEdge, S.LineAnchor);
                break;
            }
        }
        _refreshCollapsedRanges();
    }

    private static double Whole(double limit) => double.IsFinite(limit) ? Math.Max(0, Math.Floor(limit)) : 0;

    private void SetCollapsedRange(SizeControl control, double min, double max, double stored)
    {
        _updatingCollapsedRanges = true;
        try
        {
            max = Math.Max(min, max);
            if (min <= control.Slider.Maximum) { control.Slider.Minimum = min; control.Slider.Maximum = max; }
            else { control.Slider.Maximum = max; control.Slider.Minimum = min; }
            control.Slider.Value = Math.Clamp(stored, min, max);
            control.Slider.IsEnabled = max > min;
        }
        finally { _updatingCollapsedRanges = false; }
        control.Refresh();
    }

    private FrameworkElement AutoWidthRow(CompactStyle style)
    {
        string title = Across(style) ? Loc.S("settingscollapsedsize.fit_length_to_content") : Loc.S("settingscollapsedsize.fit_width_to_content");
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = S.CompactAutoWidth(style), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0) };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => ChangeCollapsed(s => s.SetCompactAutoWidth(style, true));
        toggle.Unchecked += (_, _) => { double shown = ShownWidth(style); ChangeCollapsed(s => { s.SetCompactWidth(style, shown); s.SetCompactAutoWidth(style, false); }); };
        var row = Row(title, toggle);
        row.Tag = toggle;
        return row;
    }

    private void SetAutoWidth(FrameworkElement auto, SizeControl width, bool on)
    {
        _updatingCollapsedRanges = true;
        try { if (auto.Tag is CheckBox toggle) toggle.IsChecked = on; }
        finally { _updatingCollapsedRanges = false; }
        width.Row.IsEnabled = !on;
    }

    private double ShownWidth(CompactStyle style)
    {
        var shape = _app.PreviewPanel.Collapsed;
        return S.CompactAutoWidth(style) && shape.Style == style ? shape.Surface.Width / _app.PreviewPanel.Scale : style == CompactStyle.Capsule ? S.CapsuleWidth : S.NotchWidth;
    }

    internal void CollapsedChanged()
    {
        if (!IsLoaded || _page != 1) return;
        if (_builtDock is { } built && (built.Edge != S.CompactEdge(built.Style) || built.Anchor != (built.Style == CompactStyle.Line ? S.LineAnchor : S.NotchAnchor)))
        {
            using (OwnFonts()) ShowStyleOptions(built.Style, null);
        }
        else _refreshCollapsedRanges?.Invoke();
    }
    private (CompactStyle Style, ScreenEdge Edge, EdgeAnchor? Anchor)? _builtDock;
    private static FrameworkElement[] Rows(params FrameworkElement?[] rows) => [.. rows.OfType<FrameworkElement>()];

    private FrameworkElement GripDoubleClickRow() => MusicChoice(Loc.S("settingscollapsedsize.double_click_a_resize_handle"), S.GripDoubleClick,
        [(GripDoubleClick.AutoWidth, Loc.S("settingscollapsedsize.toggle_auto_width")), (GripDoubleClick.Move, Loc.S("settingscollapsedsize.move")), (GripDoubleClick.Off, Loc.S("settingscollapsedsize.hide_handles"))],
        value => Change(s => s.GripDoubleClick = value),
        help: Loc.S("settingscollapsedsize.pointing_at_either_end_of_the"),
        width: Loc.IsEnglish ? 360 : 324);

    private void ChangeCollapsed(Action<AppSettings> edit)
    {
        if (_updatingCollapsedRanges) return;
        Change(edit);
        StartCollapsedPreview();
        _refreshCollapsedRanges?.Invoke();
    }

    private void StartCollapsedPreview()
    {
        if (_preview) return;
        _preview = true;
        _app.PreviewPanel.Preview(true, expanded: false);
    }

    private void ResetCollapsedSize(CompactStyle style)
    {
        var defaults = new AppSettings();
        Change(s => CopyCollapsedSize(s, defaults, style));
        StartCollapsedPreview();
        using (OwnFonts()) ShowStyleOptions(style, null);
    }

    private static void CopyCollapsedSize(AppSettings target, AppSettings source, CompactStyle? style = null)
    {
        if (style is null or CompactStyle.Notch)
        { target.NotchWidth = source.NotchWidth; target.NotchHeight = source.NotchHeight; target.NotchOffsetX = source.NotchOffsetX; target.NotchAutoWidth = source.NotchAutoWidth; }
        if (style is null or CompactStyle.Capsule)
        { target.CapsuleWidth = source.CapsuleWidth; target.CapsuleHeight = source.CapsuleHeight; target.CapsuleOffsetX = source.CapsuleOffsetX; target.CapsuleTop = source.CapsuleTop; target.CapsuleAutoWidth = source.CapsuleAutoWidth; }
        if (style is null or CompactStyle.Line)
        { target.LineLength = source.LineLength; target.LineThickness = source.LineThickness; target.LineTop = source.LineTop; target.LineOffsetX = source.LineOffsetX; }
    }

    private SizeControl SizeRow(string title, double value, double min, double max, double step, Action<double> changed,
        string? help = null, bool centered = false, string? hint = null, bool vertical = false)
    {
        string format = step < 1 ? "0.#" : "0";
        string Text(double number) => number.ToString(format, CultureInfo.InvariantCulture);
        var slider = KeepPreview(new Slider
        {
            Style = (Style)FindResource(centered ? "SettingsCenteredSlider" : "SettingsSlider"), Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max),
            SmallChange = step, LargeChange = step * (centered ? 10 : 2), TickFrequency = step, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0)
        });
        var input = new TextBox { Style = (Style)FindResource("SettingsNumber"), Width = 44, Text = Text(slider.Value), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, title); AutomationProperties.SetName(input, Loc.S("settingscollapsedsize.value", title));
        var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(input);
        var units = TextLine("DIP", 10, TextTertiary); units.Margin = new Thickness(4, 0, 6, 0); units.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(units);
        var minus = new RepeatButton { Style = (Style)FindResource("SettingsStepper"), Content = "−" };
        var plus = new RepeatButton { Style = (Style)FindResource("SettingsStepper"), Content = "+" };
        AutomationProperties.SetName(minus, Loc.S("settingscollapsedsize.decrease", title)); AutomationProperties.SetName(plus, Loc.S("settingscollapsedsize.increase", title));
        line.Children.Add(new Border { Width = 1, Background = UI.Brush(Divider), Margin = new Thickness(2, 5, 3, 5) }); line.Children.Add(minus); line.Children.Add(plus);
        var chip = KeepPreview(new Border
        {
            Child = line, Height = 30, CornerRadius = new CornerRadius(6), Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder),
            BorderThickness = new Thickness(1), Padding = new Thickness(7, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center
        });
        FieldFocus(chip, input, () => UI.Brush(_palette.InputBorder));

        var row = new Grid { MinHeight = 44 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(174) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) }); row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.Children.Add(SettingLabel(title, help is null ? null : () => help));
        Grid.SetColumn(slider, 1); row.Children.Add(slider);
        Grid.SetColumn(chip, 2); row.Children.Add(chip);
        var note = TextLine(hint ?? "", 10.5, hint is null ? TextSecondary : TextTertiary);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(8, -6, 18, 10); note.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        Grid.SetRow(note, 1); Grid.SetColumn(note, 1); row.Children.Add(note);
        var control = new SizeControl { Row = row, Slider = slider, Note = note };

        FrameworkElement? fill = null;
        void UpdateFill()
        {
            fill ??= slider.Template?.FindName("CenterFill", slider) as FrameworkElement;
            if (fill is null) return;
            double track = slider.ActualWidth - 16, span = slider.Maximum - slider.Minimum;
            if (track <= 0 || span <= 0) { fill.Width = 0; return; }
            double X(double number) => 8 + track * (number - slider.Minimum) / span;
            double zero = X(0), thumb = X(slider.Value);
            fill.Margin = new Thickness(Math.Min(zero, thumb), 0, 0, 0); fill.Width = Math.Abs(thumb - zero);
        }
        void UpdateEdge()
        {
            if (!centered) return;
            bool left = slider.Maximum > 0 && slider.Value <= slider.Minimum, right = slider.Maximum > 0 && slider.Value >= slider.Maximum;
            note.Text = vertical
                ? left ? Loc.S("settingscollapsedsize.at_the_top_edge_of_the")
                    : right ? Loc.S("settingscollapsedsize.at_the_bottom_edge_of_the") : ""
                : left ? Loc.S("settingscollapsedsize.at_the_left_edge_of_the")
                    : right ? Loc.S("settingscollapsedsize.at_the_right_edge_of_the") : "";
            note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        control.Refresh = () => { input.Text = Text(slider.Value); UpdateFill(); UpdateEdge(); };
        if (centered) { slider.Loaded += (_, _) => UpdateFill(); slider.SizeChanged += (_, _) => UpdateFill(); }

        void Set(double number)
        {
            var next = Math.Clamp(Math.Round(number / step) * step, slider.Minimum, slider.Maximum);
            if (Math.Abs(slider.Value - next) < step / 100) { input.Text = Text(next); return; }
            slider.Value = next;
        }
        slider.ValueChanged += (_, _) =>
        {
            input.Text = Text(slider.Value); UpdateFill(); UpdateEdge();
            if (!_updatingCollapsedRanges) changed(slider.Value);
        };
        void Commit()
        {
            if (double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)) Set(number);
            input.Text = Text(slider.Value);
        }
        minus.Click += (_, _) => Set(slider.Value - step); plus.Click += (_, _) => Set(slider.Value + step);
        input.LostKeyboardFocus += (_, _) => Commit();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            if (e.Key == Key.Escape) { input.Text = Text(slider.Value); e.Handled = true; }
        };
        UpdateEdge();
        return control;
    }
}
