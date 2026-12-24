using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private readonly List<(RadioButton Tile, ClockStyle Style)> _clockTiles = [];
    private readonly Dictionary<CompactStyle, RadioButton> _styleCards = [];

    private Border ClockRow(CompactStyle style, StackPanel rows)
    {
        bool notch = style == CompactStyle.Notch;
        return OptionsPartRow(style, CompactPart.Clock, rows, Loc.S("settingsclock.clock"), Loc.S("settingsclock.clock_settings"), S.ShowsClock(style), on =>
        {
            Change(s => { if (notch) s.NotchClock = on; else s.CapsuleClock = on; });
            if (_styleCards.TryGetValue(style, out var card)) card.Content = CompactStylePreview.Create(style, _palette.Dark, on);
        }, ClockOptions(style), new Thickness(16, 14, 16, 0));
    }

    private FrameworkElement ClockOptions(CompactStyle compact)
    {
        var panel = new StackPanel();
        var heading = TextLine(Loc.S("settingsclock.clock_style"), 11.5, TextSecondary); heading.Margin = new Thickness(0, 0, 0, 10); panel.Children.Add(heading);
        var tiles = new UniformGrid { Columns = 3, Margin = new Thickness(-5, -5, -5, 9) };
        _clockTiles.Clear();
        foreach (var style in Enum.GetValues<ClockStyle>())
        {
            var tile = new RadioButton { Style = (Style)FindResource("SettingsClockTile"), GroupName = "ClockStyle" + compact, IsChecked = S.ClockStyle == style,
                Margin = new Thickness(5), Content = ClockPreview(style) };
            AutomationProperties.SetName(tile, Loc.S("settingsclock.clock_style_2") + ClockFace.Title(style));
            tile.Checked += (_, _) => Change(s => s.ClockStyle = style);
            tiles.Children.Add(tile); _clockTiles.Add((tile, style));
        }
        panel.Children.Add(tiles);
        var gradient = new StackPanel();
        RadioButton? gradientSwatch = null;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        ClockColor[] order = [ClockColor.White, ClockColor.Amber, ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime, ClockColor.Custom, ClockColor.Gradient, ClockColor.Cover];
        foreach (var color in order)
        {
            string name = ColorName(color);
            var swatch = new RadioButton { Style = (Style)FindResource("SettingsClockSwatch"), GroupName = "ClockColor" + compact, IsChecked = S.ClockColor == color,
                Background = ColorSwatchFill(color), ToolTip = name, Margin = new Thickness(swatches.Children.Count == 0 ? 0 : 6, 0, 0, 0) };
            AutomationProperties.SetName(swatch, Loc.S("settingsclock.clock_color") + name);
            swatch.Checked += (_, _) =>
            {
                Change(s => s.ClockColor = color); RefreshClockTiles();
                gradient.Visibility = color == ClockColor.Gradient ? Visibility.Visible : Visibility.Collapsed;
            };
            if (color == ClockColor.Cover) swatch.Content = MusicVisuals.Icon("music", 13, UI.Brush(SwatchInk(SampleCover)));
            if (color == ClockColor.Gradient) gradientSwatch = swatch;
            if (color == ClockColor.Custom)
            {
                swatch.Content = Pencil(ClockFace.Parse(S.ClockCustomColor));
                AttachClockPicker(swatch, () => S.ClockCustomColor, ClockColors.DefaultCustom, value =>
                {
                    Change(s => { s.ClockCustomColor = value; s.ClockColor = ClockColor.Custom; });
                    swatch.Background = ColorSwatchFill(ClockColor.Custom); swatch.Content = Pencil(ClockFace.Parse(value)); RefreshClockTiles();
                });
            }
            swatches.Children.Add(swatch);
        }
        panel.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider) });
        panel.Children.Add(Row(Loc.S("common.color"), swatches));
        GradientOptions(gradient, compact, () => { if (gradientSwatch is not null) gradientSwatch.Background = ColorSwatchFill(ClockColor.Gradient); });
        gradient.Visibility = S.ClockColor == ClockColor.Gradient ? Visibility.Visible : Visibility.Collapsed;
        panel.Children.Add(gradient);
        panel.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider) });
        panel.Children.Add(Toggle(Loc.S("settingsclock.24_hour_clock"), S.Clock24Hour, value => { Change(s => s.Clock24Hour = value); RefreshClockTiles(); }));
        panel.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider) });
        panel.Children.Add(Toggle(Loc.S("settingsclock.show_seconds"), S.ClockSeconds, value => { Change(s => s.ClockSeconds = value); RefreshClockTiles(); }));
        panel.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider) });
        var date = DateOptions(compact);
        date.Visibility = S.ClockDate ? Visibility.Visible : Visibility.Collapsed;
        panel.Children.Add(Toggle(Loc.S("settingsclock.show_date"), S.ClockDate, value =>
        {
            Change(s => s.ClockDate = value); RefreshClockTiles();
            date.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }));
        panel.Children.Add(date);
        return panel;
    }

    private StackPanel DateOptions(CompactStyle compact)
    {
        var panel = new StackPanel();
        void Add(FrameworkElement row) { panel.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider) }); panel.Children.Add(row); }
        Add(MusicChoice(Loc.S("settingsclock.date_position"), S.ClockDatePosition,
            [(ClockDatePosition.Left, Loc.S("settingsclock.left")), (ClockDatePosition.Right, Loc.S("settingsclock.right")), (ClockDatePosition.Above, Loc.S("settingsclock.above")), (ClockDatePosition.Below, Loc.S("settingsclock.below"))],
            value => { Change(s => s.ClockDatePosition = value); RefreshClockTiles(); }, group: "ClockDatePosition" + compact, onCard: true));
        var formats = Enum.GetValues<ClockDateFormat>();
        var texts = formats.Select(f => ClockDates.Text(DateTime.Today, f, ClockWeekday.Hidden, Loc.IsEnglish)).ToList();
        var weekdaySection = new StackPanel();
        var format = new ComboBox { Style = (Style)FindResource("SettingsCombo"), HorizontalContentAlignment = HorizontalAlignment.Center,
            ItemsSource = texts, SelectedIndex = Array.IndexOf(formats, S.ClockDateFormat) };
        format.ApplyTemplate();
        if (format.Template.FindName("Selection", format) is ContentPresenter selection) { selection.Margin = new Thickness(10, 0, 28, 0); selection.RenderTransform = Transform.Identity; }
        AutomationProperties.SetName(format, Loc.S("settingsclock.date_format")); PopupMotion.Attach(format);
        format.SelectionChanged += (_, _) =>
        {
            if (format.SelectedIndex < 0) return;
            var selected = formats[format.SelectedIndex];
            Change(s => s.ClockDateFormat = selected);
            weekdaySection.Visibility = selected == ClockDateFormat.WorkWeek ? Visibility.Collapsed : Visibility.Visible;
            RefreshClockTiles();
        };
        var fit = new Grid();
        foreach (var text in texts) fit.Children.Add(new BrowserLabel { Text = text, FontSize = 12, Margin = new Thickness(14, 0, 32, 0), Visibility = Visibility.Hidden });
        fit.Children.Add(format);
        Add(Row(Loc.S("settingsclock.date_format"), fit));
        var weekdayFormat = new StackPanel();
        weekdayFormat.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider) });
        weekdayFormat.Children.Add(MusicChoice(Loc.S("settingsclock.weekday_format"), S.ClockWeekdayFormat,
            [(ClockWeekdayFormat.Default, ClockDates.Weekday(DateTime.Today, ClockWeekdayFormat.Default, Loc.IsEnglish)),
             (ClockWeekdayFormat.WorkWeek, ClockDates.Weekday(DateTime.Today, ClockWeekdayFormat.WorkWeek, Loc.IsEnglish))],
            value => { Change(s => s.ClockWeekdayFormat = value); RefreshClockTiles(); }, group: "ClockWeekdayFormat" + compact, onCard: true));
        weekdayFormat.Visibility = S.ClockWeekday != ClockWeekday.Hidden ? Visibility.Visible : Visibility.Collapsed;
        weekdaySection.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider) });
        weekdaySection.Children.Add(MusicChoice(Loc.S("settingsclock.weekday"), S.ClockWeekday,
            [(ClockWeekday.Hidden, Loc.S("settingsclock.hidden")), (ClockWeekday.Before, Loc.S("settingsclock.before")), (ClockWeekday.After, Loc.S("settingsclock.after"))],
            value => { Change(s => s.ClockWeekday = value); weekdayFormat.Visibility = value != ClockWeekday.Hidden ? Visibility.Visible : Visibility.Collapsed; RefreshClockTiles(); }, group: "ClockWeekday" + compact, onCard: true));
        weekdaySection.Children.Add(weekdayFormat);
        weekdaySection.Visibility = S.ClockDateFormat == ClockDateFormat.WorkWeek ? Visibility.Collapsed : Visibility.Visible;
        panel.Children.Add(weekdaySection);
        return panel;
    }

    private FrameworkElement ClockPreview(ClockStyle style)
        => new Viewbox { StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(26, 0, 26, 0),
            Child = new ClockFace(style, S.Clock24Hour, S.ClockSeconds, ClockFace.Palette(S, _app.PreviewPanel.CoverColor), DateTime.Today.AddHours(14).AddMinutes(32).AddSeconds(8),
                2, date: ClockDate.Of(S)) };
    private int _tileRefresh;
    private void RefreshClockTiles()
    {
        int refresh = ++_tileRefresh;
        foreach (var (tile, style) in _clockTiles)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (refresh == _tileRefresh) tile.Content = ClockPreview(style); });
    }
    private static string ColorName(ClockColor color) => color switch
    {
        ClockColor.Amber => Loc.S("settingsclock.amber"), ClockColor.Cyan => Loc.S("settingsclock.cyan"), ClockColor.Pink => Loc.S("settingsclock.pink"),
        ClockColor.Lime => Loc.S("settingsclock.lime"), ClockColor.Gradient => Loc.S("settingsclock.gradient"), ClockColor.Cover => Loc.S("settingsclock.cover_color"),
        ClockColor.Custom => Loc.S("settingsclock.custom_color"), _ => Loc.S("settingsclock.theme_default")
    };
    private Brush ColorSwatchFill(ClockColor color) => color switch
    {
        ClockColor.Gradient => ClockFace.Fill(S.ClockGradient.Select(ClockFace.Parse).ToList()),
        ClockColor.Custom => ClockFace.Fill([ClockFace.Parse(S.ClockCustomColor)]),
        ClockColor.Cover => ClockFace.Fill([SampleCover]),
        _ => ClockFace.Fill([PanelTheme.Readable(ClockFace.Preset(color), PanelThemes.TextContrast)])
    };
    private static readonly Color SampleCover = Color.FromRgb(0xE0, 0xA4, 0x8C);
    private static string SwatchInk(Color under) => .2126 * under.R + .7152 * under.G + .0722 * under.B > 150 ? "#B3202027" : "#E6FFFFFF";
    private static FrameworkElement Pencil(Color under)
    {
        var path = new Path { Data = Geometry.Parse("M 4,20 L 5,15.5 L 15.5,5 L 19,8.5 L 8.5,19 Z M 13.5,7 L 17,10.5"), Stroke = UI.Brush(SwatchInk(under)),
            StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        var canvas = new Canvas { Width = 24, Height = 24 }; canvas.Children.Add(path);
        return new Viewbox { Width = 12, Height = 12, Child = canvas, IsHitTestVisible = false };
    }
    private void AttachClockPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply)
    {
        var popup = new Popup { PlacementTarget = target, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Opened += (_, _) => target.IsHitTestVisible = false;
        PopupMotion.Attach(popup);
        popup.Closed += (_, _) => target.IsHitTestVisible = true;
        target.Click += (_, _) =>
        {
            var color = current();
            popup.Child = ColorPicker(color, string.Equals(color, fallback, StringComparison.OrdinalIgnoreCase), value => { popup.IsOpen = false; PopupMotion.AfterClose(() => apply(value.Length > 0 ? value : fallback)); });
            popup.IsOpen = true;
        };
    }
    private void GradientOptions(StackPanel host, CompactStyle compact, Action changed)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var presets = new List<(RadioButton Button, string[] Stops)>();
        var stops = new List<Button>();
        bool updating = false;
        void Refresh()
        {
            updating = true;
            foreach (var (button, colors) in presets) button.IsChecked = colors.SequenceEqual(S.ClockGradient, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < stops.Count; i++) stops[i].Foreground = UI.Brush(S.ClockGradient[i]);
            updating = false;
            changed(); RefreshClockTiles();
        }
        foreach (var themed in PanelTheme.Current.ClockGradients)
        {
            string name = themed.DisplayName; string[] colors = [.. themed.Stops];
            var preset = new RadioButton { Style = (Style)FindResource("SettingsClockSwatch"), GroupName = "ClockGradient" + compact, ToolTip = name,
                Background = ClockFace.Fill(colors.Select(ClockFace.Parse).ToList()), Margin = new Thickness(line.Children.Count == 0 ? 0 : 6, 0, 0, 0),
                IsChecked = colors.SequenceEqual(S.ClockGradient, StringComparer.OrdinalIgnoreCase) };
            AutomationProperties.SetName(preset, Loc.S("settingsclock.preset_gradient") + name);
            preset.Checked += (_, _) => { if (updating) return; Change(s => s.ClockGradient = [.. colors]); Refresh(); };
            presets.Add((preset, colors)); line.Children.Add(preset);
        }
        line.Children.Add(new Border { Width = 1, Height = 20, Background = UI.Brush(Divider), Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        string[] names = [Loc.S("settingsclock.start_color"), Loc.S("settingsclock.middle_color"), Loc.S("settingsclock.end_color")];
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var stop = new Button { Style = (Style)FindResource("SettingsColorButton"), Foreground = UI.Brush(S.ClockGradient[i]), ToolTip = names[i], Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0) };
            AutomationProperties.SetName(stop, Loc.S("settingsclock.gradient_2") + names[i]);
            var fallback = PanelTheme.Current.ClockGradients[0].Stops[index];
            AttachClockPicker(stop, () => S.ClockGradient[index], fallback, value => { Change(s => s.ClockGradient[index] = value); Refresh(); });
            stops.Add(stop); line.Children.Add(stop);
        }
        host.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider) });
        host.Children.Add(Row(Loc.S("settingsclock.gradient"), line));
    }
}
