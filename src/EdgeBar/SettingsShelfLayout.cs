using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using EdgeBar.Core;

namespace EdgeBar;

public partial class SettingsWindow
{
    internal const int ShelfLayoutSettingsPage = 17;

    private static string ArrangementName(ShelfArrangement arrangement) =>
        arrangement == ShelfArrangement.Split ? Loc.S("settingsshelflayout.side_by_side") : Loc.S("settingsshelflayout.stacked");

    private void ShelfLayoutSettings()
    {
        FrameworkElement? arranging = null, clips = null, files = null;
        void Show(ShelfShown shown)
        {
            if (arranging is null || clips is null || files is null) return;
            arranging.Visibility = shown == ShelfShown.Both ? Visibility.Visible : Visibility.Collapsed;
            clips.Visibility = shown != ShelfShown.Files ? Visibility.Visible : Visibility.Collapsed;
            files.Visibility = shown != ShelfShown.Clipboard ? Visibility.Visible : Visibility.Collapsed;
        }
        Group(MusicChoice(Loc.S("settingsshelflayout.show"), S.ShelfShown,
            [(ShelfShown.Clipboard, Loc.S("common.clipboard")), (ShelfShown.Files, Loc.S("common.file_transfer")), (ShelfShown.Both, Loc.S("settingsshelflayout.both"))],
            value => { Change(s => s.ShelfShown = value); Show(value); }));
        arranging = Collect(Arrangement);
        clips = Collect(() => ViewCards(Loc.S("settingsshelflayout.how_the_clipboard_shows_entries"), "ShelfClipView",
            [(ClipView.Single, Loc.S("settingsshelflayout.one_line")), (ClipView.Three, Loc.S("settingsshelflayout.three_lines")), (ClipView.Blocks, Loc.S("plannerpage_day.blocks"))],
            S.ShelfClipView, value => { if (S.ShelfClipView != value) Change(s => s.ShelfClipView = value); }, value => ShelfViewPreview.Create(value, _palette)));
        files = Collect(() => ViewCards(Loc.S("settingsshelflayout.how_the_file_transfer_shows_files"), "ShelfFileView",
            [(FileView.Single, Loc.S("settingsshelflayout.one_line")), (FileView.Two, Loc.S("settingsshelflayout.two_lines")), (FileView.Grid, Loc.S("settingsshelflayout.grid")),
                (FileView.Row, Loc.S("settingsshelflayout.row")), (FileView.Column, Loc.S("settingsshelflayout.column"))],
            S.ShelfFileView, value =>
            {
                if (S.ShelfFileView != value) Change(s => s.ShelfFileView = value);
                if (_shareSlider is { } slider) slider.Maximum = 100 - ShelfLayout.LeastShare(value);
            }, value => ShelfViewPreview.Create(value, _palette)));
        Target.Children.Add(arranging); Target.Children.Add(clips); Target.Children.Add(files);
        Show(S.ShelfShown);
    }

    private void ViewCards<T>(string title, string group, IReadOnlyList<(T Value, string Name)> choices, T current, Action<T> choose, Func<T, FrameworkElement> preview) where T : struct, Enum
    {
        SectionTitle(title);
        var cards = new UniformGrid { Columns = choices.Count, Margin = new Thickness(-6, 0, -6, 12) };
        foreach (var (value, name) in choices)
        {
            var card = new RadioButton
            {
                Style = (Style)FindResource("SettingsChoice"), Content = preview(value), Margin = new Thickness(6, 3, 6, 0), Tag = name, GroupName = group,
                IsChecked = EqualityComparer<T>.Default.Equals(current, value)
            };
            AutomationProperties.SetName(card, name);
            card.Checked += (_, _) => choose(value);
            cards.Children.Add(card);
        }
        Target.Children.Add(cards);
    }

    private void Arrangement()
    {
        SectionTitle(Loc.S("settingsshelflayout.arrangement"));
        var cards = new UniformGrid { Columns = 2, Margin = new Thickness(-6, 0, -6, 24) };
        var options = new Grid();
        void Show(ShelfArrangement arrangement, ShelfArrangement? previous)
        {
            var incoming = Collect(() =>
            {
                if (arrangement == ShelfArrangement.Split)
                    Group(ColumnWidths());
                else
                {
                    Group(MusicChoice(Loc.S("settingsshelflayout.stack_position"), S.ShelfSameSideStack,
                        [(false, Loc.S("settingsshelflayout.opposite_sides")), (true, Loc.S("settingsshelflayout.same_side"))],
                        value => Change(s => s.ShelfSameSideStack = value)));
                    SectionTitle(Loc.S("settingsshelflayout.switching"), help: () => Loc.S("settingsshelflayout.a_click_on_the_sidebar_the"));
                    Group(Toggle(Loc.S("settingsshelflayout.switch_by_turning_the_wheel_over"), S.ShelfStripWheelSwitch, value => Change(s => s.ShelfStripWheelSwitch = value)),
                        Toggle(Loc.S("settingsshelflayout.switch_with_a_middle_click"), S.ShelfMiddleSwitch, value => Change(s => s.ShelfMiddleSwitch = value)),
                        Toggle(Loc.S("settingsshelflayout.switch_with_a_two_finger_sideways"), S.ShelfSwipeSwitch, value => Change(s => s.ShelfSwipeSwitch = value)));
                }
            });
            SwapOptions(options, incoming, previous is { } from && from != arrangement ? (arrangement > from ? 1 : -1) : 0);
        }
        foreach (var arrangement in Enum.GetValues<ShelfArrangement>())
        {
            var card = new RadioButton
            {
                Style = (Style)FindResource("SettingsChoice"), Content = ShelfArrangementPreview.Create(arrangement, _palette),
                Margin = new Thickness(6, 3, 6, 0), Tag = ArrangementName(arrangement), GroupName = "ShelfArrangement", IsChecked = S.ShelfArrangement == arrangement
            };
            AutomationProperties.SetName(card, ArrangementName(arrangement));
            card.Checked += (_, _) =>
            {
                var previous = S.ShelfArrangement;
                if (previous != arrangement) Change(s => s.ShelfArrangement = arrangement);
                Show(arrangement, previous);
            };
            cards.Children.Add(card);
        }
        Target.Children.Add(cards); Target.Children.Add(options);
        Show(S.ShelfArrangement, null);
    }

    private Slider? _shareSlider;
    private bool _shareFollowing;
    internal void ShelfShareChanged()
    {
        if (!IsLoaded || _page != ShelfLayoutSettingsPage || _shareSlider is not { IsLoaded: true } slider) return;
        _shareFollowing = true;
        try { slider.Value = Math.Clamp(100 - ShelfLayout.ClampShare(S.ShelfFileShare, S.ShelfFileView), slider.Minimum, slider.Maximum); }
        finally { _shareFollowing = false; }
    }
    private FrameworkElement ColumnWidths()
    {
        double least = 100 - ShelfLayout.MaxShare, most = 100 - ShelfLayout.LeastShare(S.ShelfFileView);
        var slider = new Slider
        {
            Style = (Style)FindResource("SettingsSlider"), Minimum = least, Maximum = most, Value = Math.Clamp(100 - ShelfLayout.ClampShare(S.ShelfFileShare, S.ShelfFileView), least, most),
            SmallChange = 1, LargeChange = 5, IsMoveToPointEnabled = true, Width = 190,
            Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center
        };
        TextBlock Number(TextAlignment align)
        {
            var number = TextLine("", 12, TextPrimary, FontWeights.SemiBold);
            number.MinWidth = 32; number.TextAlignment = align; number.VerticalAlignment = VerticalAlignment.Center;
            Typography.SetNumeralAlignment(number, FontNumeralAlignment.Tabular);
            return number;
        }
        TextBlock Name(string text) { var name = TextLine(text, 12, TextSecondary); name.VerticalAlignment = VerticalAlignment.Center; return name; }
        var clipsNumber = Number(TextAlignment.Right); var filesNumber = Number(TextAlignment.Left);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in new UIElement[] { Name(Loc.S("common.clipboard")), clipsNumber, slider, filesNumber, Name(Loc.S("common.file_transfer")) }) line.Children.Add(part);
        void Show()
        {
            double clips = slider.Value;
            clipsNumber.Text = clips.ToString("0", CultureInfo.InvariantCulture) + "%";
            filesNumber.Text = (100 - clips).ToString("0", CultureInfo.InvariantCulture) + "%";
            AutomationProperties.SetName(slider, Loc.S("settingsshelflayout.column_widths_clipboard_file_transfer", clips, 100 - clips));
        }
        Show();
        _shareSlider = slider;
        KeepPreview(slider);
        bool dragging = false;
        double Share() => Math.Round(100 - slider.Value, 1);
        slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) =>
        {
            dragging = true;
            if (!PanelPages.Shown(S, PanelPage.Clipboard)) return;
            _preview = true; _app.PreviewPanel.Preview(true); _app.PreviewPanel.SelectPage(PanelPage.Clipboard, remember: false);
        }));
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            dragging = false;
            double share = Share();
            if (Math.Abs(share - S.ShelfFileShare) >= .05) Change(s => s.ShelfFileShare = share);
            _app.PreviewPanel.PreviewShelfShare(null);
        }));
        slider.ValueChanged += (_, _) =>
        {
            Show();
            if (_shareFollowing) return;
            double share = Share();
            if (dragging) _app.PreviewPanel.PreviewShelfShare(share);
            else if (Math.Abs(share - S.ShelfFileShare) >= .05) Resize(s => s.ShelfFileShare = share, PanelPage.Clipboard);
        };
        return Row(Loc.S("common.column_widths"), line, help: () => Loc.S("settingsshelflayout.dragging_the_divider_on_the_panel"));
    }
}
