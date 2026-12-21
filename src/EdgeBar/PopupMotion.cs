using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

internal static class PopupMotion
{
    private static readonly ConditionalWeakTable<object, Placed> Places = new();
    private sealed class Placed { public Popup? Ghost; public Image? Picture; public Window? Window; public DispatcherTimer? Refresh; public Action? Unhook; public Image? Leaving; public Action? StopLeaving; }

    public static void Attach(Popup popup)
    {
        if (Places.TryGetValue(popup, out _)) return;
        var placed = new Placed();
        Places.Add(popup, placed);
        popup.Opened += (_, _) =>
        {
            if (placed.Leaving is { } leaving && placed.StopLeaving is { } stop)
            {
                double opacity = leaving.Opacity, y = leaving.RenderTransform is TranslateTransform shift ? shift.Y : 0;
                placed.Leaving = null; placed.StopLeaving = null;
                leaving.Opacity = opacity; leaving.BeginAnimation(UIElement.OpacityProperty, null);
                Soft.Enter(popup.Child, opacity, y);
                popup.Dispatcher.BeginInvoke(DispatcherPriority.Background, stop);
            }
            else Soft.Enter(popup.Child);
            Prepare(placed, () => popup.IsOpen ? popup.Child : null, () => Anchor(popup));
        };
        popup.Closed += (_, _) => Leave(popup.Child as FrameworkElement, placed);
    }

    private static UIElement? Anchor(Popup popup) => popup.PlacementTarget ?? popup.Parent as UIElement ?? popup.TemplatedParent as UIElement;

    public static void Attach(ComboBox combo)
    {
        void Hook() { if (combo.Template?.FindName("PART_Popup", combo) is Popup popup) Attach(popup); }
        if (combo.IsLoaded) Hook(); else combo.Loaded += (_, _) => Hook();
    }

    public static void Attach(ContextMenu menu, Func<UIElement?> chrome) => menu.Opened += (_, _) => Soft.Enter(chrome());

    private static void Prepare(Placed placed, Func<UIElement?> content, Func<UIElement?> anchor)
    {
        Close(placed);
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (placed.Ghost is not null || content() is not FrameworkElement element || anchor() is not { } source || Window.GetWindow(source) is not { } window || !Soft.At(window)) return;
            var root = VisualTreeHelper.GetParent(element) as Visual ?? element;
            if (PresentationSource.FromVisual(root) is not HwndSource real || PresentationSource.FromVisual(window) is null) return;
            var offset = root == element ? new Vector() : VisualTreeHelper.GetOffset(element);
            var picture = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
            placed.Picture = picture; placed.Window = window;
            var ghost = placed.Ghost = OpenGhost(window, root.PointToScreen(new Point(offset.X, offset.Y)), picture);
            if (PresentationSource.FromVisual(picture) is HwndSource own) Native.WindowsHost.PlaceBelow(own.Handle, real.Handle);
            var schedule = new PopupPicture();
            var settled = TimeSpan.FromMilliseconds(PopupPicture.SettleMilliseconds(Soft.Hover));
            var refresh = placed.Refresh = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(Soft.Short + 80) };
            bool queued = false;
            object? over = null;
            refresh.Tick += (_, _) =>
            {
                refresh.Stop();
                bool missed = schedule.Enter();
                if (placed.Ghost == ghost && element.IsVisible) Take(element, picture);
                if (missed) { refresh.Interval = settled; refresh.Start(); }
            };
            refresh.Start();
            void Changed()
            {
                if (placed.Ghost != ghost || !schedule.Changed()) return;
                if (!queued)
                {
                    queued = true;
                    element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { queued = false; if (placed.Ghost == ghost && element.IsVisible) Take(element, picture); });
                }
                refresh.Stop(); refresh.Interval = settled; refresh.Start();
            }
            MouseEventHandler moved = (_, _) => { if (!ReferenceEquals(Mouse.DirectlyOver, over)) { over = Mouse.DirectlyOver; Changed(); } };
            MouseEventHandler left = (_, _) => { over = null; Changed(); };
            MouseButtonEventHandler button = (_, _) => Changed();
            KeyEventHandler key = (_, _) => Changed();
            ScrollChangedEventHandler scrolled = (_, _) => Changed();
            element.PreviewMouseMove += moved; element.MouseLeave += left;
            element.PreviewMouseDown += button; element.PreviewMouseUp += button;
            element.PreviewKeyDown += key; element.PreviewKeyUp += key;
            element.AddHandler(ScrollViewer.ScrollChangedEvent, scrolled);
            placed.Unhook = () =>
            {
                element.PreviewMouseMove -= moved; element.MouseLeave -= left;
                element.PreviewMouseDown -= button; element.PreviewMouseUp -= button;
                element.PreviewKeyDown -= key; element.PreviewKeyUp -= key;
                element.RemoveHandler(ScrollViewer.ScrollChangedEvent, scrolled);
            };
        });
    }

    internal static Popup OpenGhost(Window window, Point screen, UIElement picture)
    {
        var ghost = new Popup { PlacementTarget = window, Placement = PlacementMode.Absolute,
            AllowsTransparency = true, StaysOpen = true, IsHitTestVisible = false, Focusable = false, Child = picture, IsOpen = true };
        if (PresentationSource.FromVisual(picture)?.CompositionTarget is { } target)
        {
            var at = target.TransformFromDevice.Transform(screen);
            ghost.HorizontalOffset = at.X;
            ghost.VerticalOffset = at.Y;
        }
        else ghost.IsOpen = false;
        return ghost;
    }

    private static void Take(FrameworkElement content, Image image)
    {
        double width = content.ActualWidth, height = content.ActualHeight;
        if (width < 1 || height < 1 || PresentationSource.FromVisual(image) is null) return;
        image.Width = width; image.Height = height; image.Source = PageHandover.Snapshot(content, width, height, VisualTreeHelper.GetDpi(image));
    }

    public static void AfterClose(Action change) => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, change);

    private static void Close(Placed placed)
    {
        placed.Refresh?.Stop(); placed.Unhook?.Invoke();
        if (placed.Ghost is { } ghost) ghost.IsOpen = false;
        placed.Ghost = null; placed.Picture = null; placed.Window = null; placed.Refresh = null; placed.Unhook = null;
    }

    private static void Leave(FrameworkElement? content, Placed placed)
    {
        var ghost = placed.Ghost; var image = placed.Picture; var window = placed.Window;
        placed.Refresh?.Stop(); placed.Unhook?.Invoke();
        placed.Ghost = null; placed.Picture = null; placed.Window = null; placed.Refresh = null; placed.Unhook = null;
        if (ghost is null || image is null) return;
        if (!Soft.At(window) || content is null || window is not { IsVisible: true } || PresentationSource.FromVisual(image) is null) { ghost.IsOpen = false; return; }
        if (image.Source is null) Take(content, image);
        if (image.Source is null) { ghost.IsOpen = false; return; }
        DependencyPropertyChangedEventHandler hidden = (_, _) => ghost.IsOpen = false;
        window.IsVisibleChanged += hidden;
        void Gone()
        {
            window.IsVisibleChanged -= hidden; ghost.IsOpen = false;
            if (ReferenceEquals(placed.Leaving, image)) { placed.Leaving = null; placed.StopLeaving = null; }
        }
        placed.Leaving = image; placed.StopLeaving = Gone;
        Soft.Leave(image, Gone);
    }
}
