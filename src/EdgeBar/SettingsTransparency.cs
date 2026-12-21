using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private readonly record struct SeeThroughPart(string Title, bool Expanded, Func<AppSettings, int> Get, Action<AppSettings, int> Set);
    private readonly HashSet<string> _openSeeThrough = [];
    private bool? _seeThroughShown;
    private const double SeeThroughArrow = 26;
    private const double SeeThroughIndent = 20;

    private FrameworkElement BackgroundTransparencyRow() => TransparencyRow("background", Loc.S("settingstransparency.background_transparency"),
        AppSettings.MaxSurfaceTransparency,
        () => Loc.S("settingstransparency.how_see_through_the_panel_s"),
        [
            new(Loc.S("settingstransparency.collapsed_background"), false, s => s.CompactSurfaceTransparency, (s, value) => s.CompactSurfaceTransparency = value),
            new(Loc.S("settingstransparency.collapsed_outline"), false, s => s.CompactRimTransparency, (s, value) => s.CompactRimTransparency = value),
            new(Loc.S("settingstransparency.expanded_background"), true, s => s.ExpandedSurfaceTransparency, (s, value) => s.ExpandedSurfaceTransparency = value),
            new(Loc.S("settingstransparency.expanded_outline"), true, s => s.ExpandedRimTransparency, (s, value) => s.ExpandedRimTransparency = value),
        ]);

    private FrameworkElement ContentTransparencyRow() => TransparencyRow("content", Loc.S("settingstransparency.text_and_icon_transparency"),
        AppSettings.MaxContentTransparency,
        () => Loc.S("settingstransparency.the_text_icons_and_pictures_on"),
        [
            new(Loc.S("settingsdevices.collapsed"), false, s => s.CompactContentTransparency, (s, value) => s.CompactContentTransparency = value),
            new(Loc.S("settingstransparency.expanded"), true, s => s.ExpandedContentTransparency, (s, value) => s.ExpandedContentTransparency = value),
        ]);

    private FrameworkElement TransparencyRow(string key, string title, int max, Func<string> help, SeeThroughPart[] parts)
    {
        string mixed = Loc.S("settingstransparency.mixed");
        bool syncing = false;
        int? Shared() { var values = parts.Select(part => part.Get(S)).Distinct().ToList(); return values.Count == 1 ? values[0] : null; }
        var partSliders = new Slider[parts.Length];

        var head = new Grid { Height = 44 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(174) });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SeeThroughArrow) });
        head.Children.Add(SettingLabel(title, help));
        var (slider, number) = NumericControls(title, Shared() ?? parts.Max(part => part.Get(S)), 0, max, 5, "%", value =>
        {
            if (syncing) return;
            int chosen = (int)value;
            Change(s => { foreach (var part in parts) part.Set(s, chosen); });
            syncing = true;
            foreach (var part in partSliders) part.Value = chosen;
            syncing = false;
            PreviewSeeThrough(true);
        }, null, out var input);
        void ShowShared()
        {
            if (Shared() is { } shared)
            {
                syncing = true; slider.Value = shared; syncing = false;
                input.Text = shared.ToString(CultureInfo.InvariantCulture);
            }
            else input.Text = mixed;
        }
        input.LostKeyboardFocus += (_, _) => { if (Shared() is null && input.Text == ((int)slider.Value).ToString(CultureInfo.InvariantCulture)) input.Text = mixed; };
        if (Shared() is null) input.Text = mixed;
        Place(head, slider, number);

        var rows = new StackPanel();
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            var row = new Grid { Height = 40 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(174 - SeeThroughIndent) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SeeThroughArrow) });
            row.Children.Add(SubSettingLabel(part.Title));
            var controls = NumericControls(part.Title, part.Get(S), 0, max, 5, "%", value =>
            {
                if (syncing) return;
                Change(s => part.Set(s, (int)value));
                ShowShared();
                PreviewSeeThrough(part.Expanded);
            });
            partSliders[i] = controls.Slider;
            Place(row, controls.Slider, controls.Number);
            rows.Children.Add(row);
        }
        var rowsBox = SubPanel(rows, margin: new Thickness(8, 2, 0, 8), padding: new Thickness(9.5, 2, 0, 4));

        Button arrow = null!;
        void Show(bool open)
        {
            if (open) _openSeeThrough.Add(key); else _openSeeThrough.Remove(key);
            rowsBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            PointArrow(arrow, open);
        }
        arrow = ChevronButton(Loc.S("settingstransparency.show") + title, () => Show(rowsBox.Visibility != Visibility.Visible));
        arrow.Margin = new Thickness(8, 0, 0, 0); arrow.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(arrow, "transparency-" + key);
        Grid.SetColumn(arrow, 3); head.Children.Add(arrow);
        Show(_openSeeThrough.Contains(key));

        var body = new StackPanel();
        body.Children.Add(head); body.Children.Add(rowsBox);
        return body;

        static void Place(Grid row, Slider slider, Border number)
        {
            KeepPreview(slider); KeepPreview(number);
            slider.Margin = new Thickness(0, 0, 18, 0); Grid.SetColumn(slider, 1); row.Children.Add(slider);
            number.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(number, 2); row.Children.Add(number);
        }
    }

    private void PreviewSeeThrough(bool expanded)
    {
        if (_preview && _seeThroughShown == expanded) return;
        _preview = true; _seeThroughShown = expanded;
        _app.PreviewPanel.Preview(true, expanded);
    }
}
