using System.Windows;
using System.Windows.Controls;

namespace EdgeBar;

internal sealed class ShelfRowList : ItemsControl
{
    private readonly Func<object, int, FrameworkElement> _build;
    private readonly Action<object, FrameworkElement>? _release;
    public ScrollViewer Viewer { get; }

    public ShelfRowList(Func<object, FrameworkElement> build, Action<object, FrameworkElement>? release = null, bool across = false)
        : this((item, _) => build(item), release, across) { }

    public ShelfRowList(Func<object, int, FrameworkElement> build, Action<object, FrameworkElement>? release = null, bool across = false)
    {
        _build = build; _release = release;
        var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        if (across) panel.SetValue(VirtualizingStackPanel.OrientationProperty, Orientation.Horizontal);
        ItemsPanel = new ItemsPanelTemplate(panel);
        var viewer = new FrameworkElementFactory(typeof(ScrollViewer), "PART_Scroll");
        viewer.SetValue(ScrollViewer.CanContentScrollProperty, true);
        viewer.SetValue(FocusableProperty, false);
        viewer.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, across ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        viewer.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, across ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled);
        if (across) viewer.SetValue(ScrollViewer.PanningModeProperty, PanningMode.HorizontalOnly);
        viewer.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        Template = new ControlTemplate(typeof(ShelfRowList)) { VisualTree = viewer };
        Focusable = false;
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Standard);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLengthUnit(this, VirtualizationCacheLengthUnit.Item);
        VirtualizingPanel.SetCacheLength(this, new VirtualizationCacheLength(4, 4));
        ApplyTemplate();
        Viewer = (ScrollViewer)Template.FindName("PART_Scroll", this);
    }

    protected override bool IsItemItsOwnContainerOverride(object item) => false;
    protected override DependencyObject GetContainerForItemOverride() => new ContentPresenter();
    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is ContentPresenter presenter)
        {
            int index = ItemContainerGenerator.IndexFromContainer(element);
            presenter.Content = _build(item, index);
        }
    }
    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is not ContentPresenter presenter) return;
        if (presenter.Content is FrameworkElement row) _release?.Invoke(item, row);
        presenter.Content = null;
    }
}
