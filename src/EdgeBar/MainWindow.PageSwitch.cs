using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private void PlacePageCapsule()
    {
        var button = PageButton(CurrentPage);
        _capsuleOn = button;
        if (!CapsuleReady(button))
        {
            if (!_capsulePending) { _capsulePending = true; LayoutRetry.WhenReady(this, () => CapsuleReady(PageButton(CurrentPage)), () => { _capsulePending = false; PlacePageCapsule(); }); }
            return;
        }
        double x = button.TranslatePoint(new Point(), (UIElement)PageCapsule.Parent).X, width = button.ActualWidth, height = button.Height;
        bool canGlide = _expanded && !_preview && PageSwitch.IsVisible && Animates;
        PageCapsule.Height = height;
        if (!PageCapsuleShift.HasAnimatedProperties && !PageCapsuleStretch.HasAnimatedProperties &&
            PageCapsule.Width == width && PageCapsuleShift.X == x) return;
        bool glide = canGlide && PageCapsule.Width > 0 && Math.Abs(PageCapsuleShift.X - x) > .5;
        double was = PageCapsule.Width * PageCapsuleStretch.ScaleX;
        PageCapsule.Width = width;
        PageCapsuleStretch.BeginAnimation(ScaleTransform.ScaleXProperty, null); PageCapsuleStretch.ScaleX = 1;
        if (glide && StretchGlide.From(was, width) is { } stretchFrom)
            PageCapsuleStretch.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(stretchFrom, 1, TimeSpan.FromMilliseconds(Soft.Choose))
            { EasingFunction = Soft.Follow, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
        double from = PageCapsuleShift.X;
        PageCapsuleShift.BeginAnimation(TranslateTransform.XProperty, null);
        PageCapsuleShift.X = x;
        if (glide) PageCapsuleShift.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(from, x, TimeSpan.FromMilliseconds(Soft.Choose))
        { EasingFunction = Soft.Follow, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
    }
    private bool _capsulePending;
    private static bool CapsuleReady(Button button)
        => LayoutRetry.Laid(button) && (VisualTreeHelper.GetParent(button) is not UIElement row || row.IsMeasureValid && row.IsArrangeValid);
    private Button? _capsuleOn;
    private void FitPageButtons(PanelHeader header)
    {
        foreach (var button in new[] { AIUsageButton, MonitorPageButton, MusicPageButton, ShelfPageButton, WeatherPageButton, DevicesPageButton, NoticesPageButton, AgendaPageButton, DockPageButton }) button.Height = header.ButtonHeight;
        PageCapsule.Height = header.ButtonHeight;
    }
    private void OrderPageButtons()
    {
        if (AIUsageButton.Parent is not Panel buttons) return;
        var order = Settings.PageOrder.Select(PageButton).ToList();
        if (!buttons.Children.Cast<UIElement>().SequenceEqual(order))
        {
            buttons.Children.Clear();
            foreach (var button in order) buttons.Children.Add(button);
        }
    }

    private Button PageButton(PanelPage page) => page switch { PanelPage.Music => MusicPageButton, PanelPage.Monitor => MonitorPageButton, PanelPage.Clipboard => ShelfPageButton, PanelPage.Weather => WeatherPageButton, PanelPage.Devices => DevicesPageButton, PanelPage.Notices => NoticesPageButton, PanelPage.Agenda => AgendaPageButton, PanelPage.Dock => DockPageButton, _ => AIUsageButton };
}
