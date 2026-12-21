using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EdgeBar;

internal enum Handover
{
    None,
    Dissolve,
    Morph,
    Forward, Back
}

internal sealed class PageHandover
{
    private const double Travel = 16, Faint = .3;
    private readonly Grid _layer;
    private readonly List<UIElement> _held = [];
    private Thickness _margin;
    private int _version;
    private Grid? _waiting;

    public PageHandover(Grid layer) { _layer = layer; _layer.IsHitTestVisible = false; }

    public static Thickness Place(FrameworkElement content)
    {
        var slot = LayoutInformation.GetLayoutSlot(content);
        return new Thickness(content.Margin.Left, slot.Top + content.Margin.Top, content.Margin.Right, content.Margin.Bottom);
    }

    public void Hold(Panel content, UIElement? keep = null)
    {
        _held.Clear();
        _margin = Place(content);
        for (int i = content.Children.Count - 1; i >= 0; i--)
        {
            var child = content.Children[i];
            if (child == keep) continue;
            content.Children.RemoveAt(i);
            _held.Add(child);
        }
    }

    public void Release(FrameworkElement content, Handover motion)
    {
        if (_held.Count == 0 || motion == Handover.None || !Soft.At(_layer)) { _held.Clear(); return; }
        var leaving = _held.ToList();
        _held.Clear();
        leaving.Reverse();
        Begin(leaving, _margin, content, motion, content.Opacity, (content.RenderTransform as TranslateTransform)?.X ?? 0);
    }

    public static Image? Capture(FrameworkElement page)
    {
        double width = page.ActualWidth, height = page.ActualHeight;
        if (!page.IsVisible || width < 1 || height < 1 || PresentationSource.FromVisual(page) is null) return null;
        return new Image { Source = Snapshot(page, width, height, VisualTreeHelper.GetDpi(page)), Width = width, Height = height, Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    }

    public static BitmapSource Snapshot(Visual element, double width, double height, DpiScale dpi)
    {
        if (element is DependencyObject owner && UI.GetScale(owner) is var drawn and > 0 and not 1) dpi = new DpiScale(dpi.DpiScaleX * drawn, dpi.DpiScaleY * drawn);
        var picture = new RenderTargetBitmap((int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen()) context.DrawRectangle(Exactly(element, width, height), null, new Rect(0, 0, width, height));
        picture.Render(drawing);
        picture.Freeze();
        return picture;
    }

    public static VisualBrush Exactly(Visual element, double width, double height)
    {
        var offset = VisualTreeHelper.GetOffset(element);
        return new(element) { Viewbox = new Rect(offset.X, offset.Y, width, height), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
    }

    public void Send(FrameworkElement? picture, Thickness place, FrameworkElement content, Handover motion)
    {
        if (picture is null || motion == Handover.None || !Soft.At(_layer)) return;
        Canvas.SetLeft(picture, -picture.Width / 2);
        var stage = new Canvas { Width = 0, Height = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        stage.Children.Add(picture);
        Begin([stage], new Thickness(0, place.Top, 0, 0), content, motion);
        int version = _version;
        content.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_version != version || content.ActualWidth < 1 || content.ActualHeight < 1) return;
            double fit = Math.Min(1, Math.Min(content.ActualWidth / picture.Width, content.ActualHeight / picture.Height));
            if (fit > .995) return;
            var scale = new ScaleTransform();
            picture.RenderTransformOrigin = new Point(.5, 0); picture.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Soft.Fade(1, fit, PageLeave, Soft.Follow));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Soft.Fade(1, fit, PageLeave, Soft.Follow));
        });
    }

    private const int PageLeave = 200;

    private FrameworkElement? _holding;

    private void Begin(List<UIElement> leaving, Thickness margin, FrameworkElement content, Handover motion, double opacity = 1, double x = 0)
    {
        if (motion is Handover.Forward or Handover.Back) Settle(); else Drop();
        int version = ++_version;
        var shift = content.RenderTransform as TranslateTransform;
        if (shift is null || shift.IsFrozen) content.RenderTransform = shift = new TranslateTransform();
        if (motion == Handover.Dissolve)
        {
            _holding = content; content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(Faint, Faint, TimeSpan.Zero));
        }
        else
        {
            var batch = new Grid { Margin = margin, IsHitTestVisible = false, Opacity = opacity, RenderTransform = new TranslateTransform(x, 0) };
            foreach (var child in leaving) batch.Children.Add(child);
            _layer.Children.Add(batch);
            _waiting = batch;
            _holding = content; content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 0, TimeSpan.Zero));
        }
        content.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_version != version) return;
            _holding = null;
            if (motion == Handover.Dissolve) { FadeIn(content, Faint, Soft.Short); return; }
            if (_waiting is not { } batch) return;
            _waiting = null;
            int leave = motion == Handover.Morph ? Soft.Hover : PageLeave;
            var away = Soft.Fade(opacity, 0, leave, Soft.Follow);
            away.Completed += (_, _) => Remove(batch);
            batch.BeginAnimation(UIElement.OpacityProperty, away);
            FadeIn(content, 0, Soft.Short);
            if (motion == Handover.Morph) return;
            double direction = motion == Handover.Back ? -1 : 1;
            batch.RenderTransform.BeginAnimation(TranslateTransform.XProperty, Soft.Fade(x, x - direction * Travel, leave, Soft.Follow));
            shift.BeginAnimation(TranslateTransform.XProperty, Arrival(direction * Travel, 0, Soft.Short));
        });
    }

    public void Drop()
    {
        Settle();
        EndLeave();
    }

    private void Settle()
    {
        if (_holding is { } held)
        {
            held.BeginAnimation(UIElement.OpacityProperty, null);
            _holding = null;
        }
        if (_waiting is { } waiting) { Remove(waiting); _waiting = null; }
    }

    private void Remove(Grid batch)
    {
        batch.Children.Clear();
        _layer.Children.Remove(batch);
    }

    private void EndLeave()
    {
        _version++;
        _waiting = null;
        foreach (var batch in _layer.Children.OfType<Grid>().ToList()) batch.Children.Clear();
        _layer.Children.Clear();
    }

    public static void Arrive(UIElement element, Handover motion)
    {
        if (motion is not (Handover.Forward or Handover.Back) || element.Visibility != Visibility.Visible) return;
        HoldThenArrive(element, 0, Soft.Choose);
    }

    public static void Brighten(UIElement element) => HoldThenArrive(element, Faint, Soft.Short);

    private static void HoldThenArrive(UIElement element, double from, int milliseconds)
    {
        if (!Soft.At(element)) return;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, from, TimeSpan.Zero));
        element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FadeIn(element, from, milliseconds));
    }

    private static void FadeIn(UIElement element, double from, int milliseconds)
    {
        var animation = Arrival(from, 1, milliseconds);
        animation.Completed += (_, _) => BrowserLabel.RefreshAfterFade(element);
        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private static DoubleAnimation Arrival(double from, double to, int milliseconds)
    {
        var animation = Soft.Fade(from, to, milliseconds, Soft.Follow);
        animation.FillBehavior = FillBehavior.Stop;
        return animation;
    }

    public static void Glide(UIElement element, DependencyProperty property, double to, bool animate, int milliseconds = Soft.Choose)
    {
        double from = (double)element.GetValue(property);
        element.BeginAnimation(property, null);
        element.SetValue(property, to);
        if (!animate || !double.IsFinite(from) || Math.Abs(from - to) < .5) return;
        element.BeginAnimation(property, Arrival(from, to, milliseconds));
    }
}
