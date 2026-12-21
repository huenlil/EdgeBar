using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private void PlaceClock()
    {
        ClockLabel.HorizontalAlignment = HorizontalAlignment.Center;
        ClockLabel.Margin = new Thickness(0);
        FitPageSwitch();
    }

    private const double SwitchButtonWidth = 28, SwitchNarrowWidth = 24, ClockGap = 8, PagerGap = 11;
    private (string Text, FontFamily Font, System.Globalization.CultureInfo Culture, double Dpi)? _measuredClock;
    private double _measuredClockWidth;

    private double ClockTextWidth()
    {
        var key = (ClockLabel.Text, UI.PanelFont, System.Globalization.CultureInfo.CurrentUICulture, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (_measuredClock != key)
        {
            _measuredClockWidth = ClockLabel.Text.Length > 0 ? TextWidth(ClockLabel.Text, 12, FontWeights.Normal) : 34;
            _measuredClock = key;
        }
        return _measuredClockWidth;
    }

    private void FitPageSwitch()
    {
        HookPageRow();
        var shown = PanelPages.Visible(Settings).ToList();
        int count = shown.Count, slots = count, start = 0;
        double pixel = VisualTreeHelper.GetDpi(this).DpiScaleX, gap = PageSwitchFit.Snap(1, pixel);
        double width = ContentCanvas.Width, each = PageSwitchFit.Snap(SwitchButtonWidth, pixel), padding = 2 * PanelHeader.SwitchPadding;
        int chosen = Math.Max(0, shown.IndexOf(CurrentPage));
        int focused = shown.FindIndex(page => PageButton(page).IsKeyboardFocused);
        bool led = (CurrentPage, focused) != _rowLed;
        if (CurrentPage != _rowLed.Page || !_expanded) _rowScroll = null;
        if (double.IsFinite(width) && count > 0)
        {
            double pager = PagerWidth();
            double room = (width - ClockTextWidth()) / 2 - ClockGap - _header.Side - (pager > 0 ? pager + PagerGap : 0);
            each = PageSwitchFit.Snap(PageSwitchFit.ButtonWidth(count, room, each, SwitchNarrowWidth, padding, gap), pixel, down: true);
            slots = PageSwitchFit.Slots(count, room, each, padding, gap);
            start = PageSwitchFit.Start(count, slots, chosen);
            if (focused >= 0 && led)
            {
                if (_rowScroll is { } scrolled) _rowScroll = PageSwitchFit.Reveal((int)Math.Round(scrolled), slots, focused);
                else start = PageSwitchFit.Reveal(start, slots, focused);
            }
        }
        if (_rowScroll is { } kept) _rowScroll = slots < count ? Math.Clamp(kept, 0, count - slots) : null;
        foreach (var page in PanelPages.Order)
        {
            var button = PageButton(page);
            bool visible = shown.Contains(page);
            button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            button.Width = each;
            if (visible) button.Margin = new Thickness(page == shown[0] ? 0 : gap, 0, 0, 0);
        }
        MarkChosenButton();

        _rowLed = (CurrentPage, focused);
        _rowFit = (shown, slots, start, each, gap);
        PageWindow.Width = PageSwitchFit.Width(slots, each, 0, gap);
        PageWindow.Height = _header.ButtonHeight;
        PageRow.Width = PageSwitchFit.Width(count, each, 0, gap);
        PlacePageRow(led && _expanded && !_preview && PageSwitch.IsVisible && Animates ? Soft.Choose : 0);

        ApplicationPages.Margin = new Thickness(_header.Side + PageSwitchFit.Width(slots, each, padding, gap) + (count <= 1 ? 4 : PagerGap), 0, 0, 0);
        var fit = (count, each);
        bool moved = fit != _switchFit;
        _switchFit = fit;
        if (_capsuleOn is { } on && (moved || !ReferenceEquals(on, PageButton(CurrentPage)))) PlacePageCapsule();
    }
    private (int Count, double Each) _switchFit;
    private (PanelPage Page, int Focused) _rowLed = ((PanelPage)(-1), -1);
    private (List<PanelPage> Shown, int Slots, int Start, double Each, double Gap) _rowFit = ([], 0, 0, SwitchButtonWidth, 1);
    private double? _rowScroll;

    private void PlacePageRow(int milliseconds)
    {
        var (shown, slots, start, each, gap) = _rowFit;
        int count = shown.Count;
        double at = _rowScroll ?? start;
        double shift = -at * (each + gap);
        if ((double)PageRowShift.GetAnimationBaseValue(TranslateTransform.XProperty) != shift)
            Soft.Glide(PageRowShift, TranslateTransform.XProperty, shift, milliseconds > 0, Math.Max(1, milliseconds));
        bool fadeLeft = at > .01, fadeRight = at < count - slots - .01;
        FadePageEdges(fadeLeft, fadeRight, PageSwitchFit.Width(slots, each, 0, gap), each, milliseconds > 0);

        int firstShown = (int)Math.Round(at), notices = shown.IndexOf(PanelPage.Notices);
        bool unseen = notices >= 0 && CurrentPage != PanelPage.Notices && NoticesBadge.Visibility == Visibility.Visible;
        PageEdgeDotLeft.Visibility = unseen && fadeLeft && notices <= firstShown ? Visibility.Visible : Visibility.Collapsed;
        PageEdgeDotRight.Visibility = unseen && fadeRight && notices >= firstShown + slots - 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool ScrollPageRow(int delta)
    {
        var (shown, slots, start, _, _) = _rowFit;
        if (!_expanded || _preview || !PageSwitch.IsVisible || slots <= 0 || slots >= shown.Count || delta == 0) return false;
        _rowScroll = Math.Clamp((_rowScroll ?? start) + delta / 120.0, 0, shown.Count - slots);
        PlacePageRow(Animates ? RowScrollMs : 0);
        _rowSettle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(RowSettleMs), DispatcherPriority.Input, (_, _) => SettlePageRow(), Dispatcher) { IsEnabled = false };
        _rowSettle.Stop(); _rowSettle.Start();
        return true;
    }
    private void SettlePageRow()
    {
        _rowSettle?.Stop();
        if (_rowScroll is not { } at) return;
        _rowScroll = Math.Round(at);
        PlacePageRow(Animates ? Soft.Choose : 0);
    }
    private const int RowScrollMs = 160, RowSettleMs = 180;
    private DispatcherTimer? _rowSettle;
    private bool PageRowSideWheel(int delta) => PageSwitch.IsMouseOver && ScrollPageRow(delta);

    private double PagerWidth()
    {
        if (!IsUsagePage || _details || ApplicationPages.Children.Count == 0) return 0;
        double width = 0;
        foreach (UIElement child in ApplicationPages.Children) { child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); width += child.DesiredSize.Width; }
        return width;
    }

    private void MarkChosenButton()
    {
        foreach (var page in PanelPages.Order)
        {
            var button = PageButton(page);
            if (button.Template is null && !button.ApplyTemplate()) continue;
            var show = page == CurrentPage ? Visibility.Hidden : Visibility.Visible;
            foreach (var part in new[] { "HoverLayer", "PressLayer" })
                if (button.Template?.FindName(part, button) is UIElement layer) layer.Visibility = show;
        }
    }

    private bool _rowHooked;
    private void HookPageRow()
    {
        if (_rowHooked) return;
        _rowHooked = true;
        foreach (var page in PanelPages.Order)
        {
            var button = PageButton(page);
            button.GotKeyboardFocus += (_, _) => FitPageSwitch();
            button.LostKeyboardFocus += (_, _) => FitPageSwitch();
        }
        DpiChanged += (_, _) => FitPageSwitch();
        PageSwitch.MouseWheel += (_, e) => { if (ScrollPageRow(-e.Delta)) e.Handled = true; };
    }

    private LinearGradientBrush? _pageFade;
    private void FadePageEdges(bool left, bool right, double window, double each, bool animate)
    {
        if (!left && !right && _pageFade is null) return;
        if (_pageFade is null)
        {
            _pageFade = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0) };
            for (int i = 0; i < 4; i++) _pageFade.GradientStops.Add(new GradientStop(Colors.Black, i / 3.0));
            PageWindow.OpacityMask = _pageFade;
        }
        _pageFade.EndPoint = new Point(Math.Max(1, window), 0);
        double inner = window > 2 * each ? each / window : .5;
        var stops = _pageFade.GradientStops;
        stops[1].Offset = inner; stops[2].Offset = 1 - inner;
        FadeStop(stops[0], left, animate);
        FadeStop(stops[3], right, animate);
    }
    private static void FadeStop(GradientStop stop, bool faded, bool animate)
    {
        var to = faded ? Color.FromArgb(0, 0, 0, 0) : Colors.Black;
        if ((Color)stop.GetAnimationBaseValue(GradientStop.ColorProperty) == to) return;
        var from = stop.Color;
        stop.BeginAnimation(GradientStop.ColorProperty, null);
        stop.Color = to;
        if (animate && from != to)
            stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(from, to, TimeSpan.FromMilliseconds(Soft.Choose)) { EasingFunction = Soft.Follow, FillBehavior = FillBehavior.Stop });
    }
}
