using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdgeBar;

public partial class MainWindow
{
    private const int DaylightFadeMs = 1600, ThemeFadeMs = 320, LeaveMs = 120;
    private Image? _themeFade, _materialFade;

    private void InitializeThemeFade()
    {
        void MainChanging(bool daylight) { if (_ownLook is null) BeginThemeFade(daylight); }
        PanelTheme.Main.Changing += MainChanging;
        Closed += (_, _) => { PanelTheme.Main.Changing -= MainChanging; if (_ownLook is not null) _ownLook.Changing -= BeginThemeFade; };
        IsVisibleChanged += (_, _) => { if (!IsVisible) EndThemeFade(); };
        Island.SizeChanged += (_, _) => EndThemeFade(quickly: true);
    }

    private void BeginThemeFade(bool daylight)
    {
        _themeFade = null; _materialFade = null;
        if (Island.SurfaceOpacity < 1 || Settings.SeeThrough) return;
        if (!IsVisible || !Animates || _preview || Island.ActualWidth < 1 || Island.ActualHeight < 1 || PresentationSource.FromVisual(Island) is null) return;
        if (Island.Child is not Panel content) return;
        RowLayerBack(Math.Max(ThemeFadeMs, DaylightFadeMs));
        double width = Island.ActualWidth, height = Island.ActualHeight;
        var material = new IslandBorder
        {
            Width = width, Height = height, CornerRadius = Island.CornerRadius, ShoulderRadius = Island.ShoulderRadius, MaterialOpacity = Island.MaterialOpacity, SurfaceOpacity = Island.SurfaceOpacity, RimOpacity = Island.RimOpacity, TopRimOpacity = Island.TopRimOpacity,
            Background = new SolidColorBrush(_surface.Color) { Opacity = _surface.Opacity }
        };
        Look.Dress(material, dpiScale: VisualTreeHelper.GetDpi(Island).DpiScaleX);
        _materialFade = Fade(Picture(material, width, height), daylight ? DaylightFadeMs : ThemeFadeMs);
        content.Children.Insert(0, _materialFade);
        _themeFade = Fade(Picture(new System.Windows.Shapes.Rectangle { Width = width, Height = height, Fill = new VisualBrush(Island) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top } },
            width, height), ThemeFadeMs);
        var at = Island.TranslatePoint(new Point(), HoverZone);
        _themeFade.Margin = new Thickness(at.X, at.Y, 0, 0);
        Panel.SetZIndex(_themeFade, int.MaxValue);
        HoverZone.Children.Add(_themeFade);
    }

    private BitmapSource Picture(FrameworkElement element, double width, double height)
    {
        var dpi = VisualTreeHelper.GetDpi(Island);
        VisualTreeHelper.SetRootDpi(element, dpi);
        element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, height));
        var picture = new RenderTargetBitmap((int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        picture.Render(element);
        picture.Freeze();
        return picture;
    }

    private Image Fade(BitmapSource picture, int milliseconds)
    {
        var image = new Image
        {
            Source = picture, Width = picture.Width, Height = picture.Height, Stretch = Stretch.Fill, IsHitTestVisible = false, Tag = "fade",
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        var fade = Soft.Fade(1, 0, milliseconds, Soft.InOut);
        fade.Completed += (_, _) => Remove(image);
        image.BeginAnimation(OpacityProperty, fade);
        return image;
    }

    private void EndThemeFade(bool quickly = false)
    {
        foreach (var image in Fading())
        {
            if (!quickly || !Animates) { Remove(image); continue; }
            if (image.Tag is "leaving") continue;
            image.Tag = "leaving";
            var leave = Soft.Fade(image.Opacity, 0, LeaveMs, Soft.Out);
            leave.Completed += (_, _) => Remove(image);
            image.BeginAnimation(OpacityProperty, leave);
        }
    }

    private List<Image> Fading()
    {
        var pictures = new List<Image>();
        if (Island.Child is Panel content) pictures.AddRange(content.Children.OfType<Image>().Where(image => image.Tag is "fade" or "leaving"));
        pictures.AddRange(HoverZone.Children.OfType<Image>().Where(image => image.Tag is "fade" or "leaving"));
        return pictures;
    }

    private void Remove(Image image)
    {
        if (ReferenceEquals(image, _themeFade)) _themeFade = null;
        if (ReferenceEquals(image, _materialFade)) _materialFade = null;
        image.BeginAnimation(OpacityProperty, null);
        (image.Parent as Panel)?.Children.Remove(image);
    }
}
