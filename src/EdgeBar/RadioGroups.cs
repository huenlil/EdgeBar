using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EdgeBar;

internal static class RadioGroups
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(RadioGroups), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    static RadioGroups()
    {
        EventManager.RegisterClassHandler(typeof(RadioButton), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((sender, _) => TabStops((RadioButton)sender)));
        EventManager.RegisterClassHandler(typeof(RadioButton), ToggleButton.CheckedEvent, new RoutedEventHandler((sender, _) => TabStops((RadioButton)sender)));
        EventManager.RegisterClassHandler(typeof(RadioButton), ToggleButton.UncheckedEvent, new RoutedEventHandler((sender, _) => TabStops((RadioButton)sender)));
        EventManager.RegisterClassHandler(typeof(RadioButton), UIElement.PreviewKeyDownEvent, new KeyEventHandler(Arrow));
    }
    public static void Use() { }

    private static List<RadioButton> Group(RadioButton radio) => VisualTreeHelper.GetParent(radio) is Panel panel
        ? [.. panel.Children.OfType<RadioButton>().Where(option => option.GroupName == radio.GroupName)] : [radio];

    private static void TabStops(RadioButton radio)
    {
        if (!(bool)radio.GetValue(EnabledProperty)) return;
        var group = Group(radio);
        var chosen = group.FirstOrDefault(option => option.IsChecked == true) ?? group[0];
        foreach (var option in group) KeyboardNavigation.SetIsTabStop(option, ReferenceEquals(option, chosen));
    }

    private static void Arrow(object sender, KeyEventArgs e)
    {
        var radio = (RadioButton)sender;
        int step = e.Key is Key.Left or Key.Up ? -1 : e.Key is Key.Right or Key.Down ? 1 : 0;
        if (step == 0 || e.Handled || !ReferenceEquals(e.OriginalSource, radio) || Keyboard.Modifiers != ModifierKeys.None || !(bool)radio.GetValue(EnabledProperty)) return;
        var open = Group(radio).Where(option => option.IsEnabled && option.IsVisible).ToList();
        int at = open.IndexOf(radio);
        if (at < 0 || open.Count < 2) return;
        var next = open[(at + step + open.Count) % open.Count];
        next.Focus(); e.Handled = true;
    }
}
