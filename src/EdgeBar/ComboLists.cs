using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EdgeBar;

internal static class ComboLists
{
    public static readonly DependencyProperty SteadyProperty = DependencyProperty.RegisterAttached(
        "Steady", typeof(bool), typeof(ComboLists), new PropertyMetadata(false, (element, e) =>
        {
            if (element is not ComboBoxItem item) return;
            item.RequestBringIntoView -= Keep;
            if ((bool)e.NewValue) item.RequestBringIntoView += Keep;
        }));
    public static bool GetSteady(DependencyObject element) => (bool)element.GetValue(SteadyProperty);
    public static void SetSteady(DependencyObject element, bool value) => element.SetValue(SteadyProperty, value);

    private static void Keep(object sender, RequestBringIntoViewEventArgs e)
    {
        if (ReferenceEquals(e.TargetObject, sender) && ((ComboBoxItem)sender).IsMouseOver && InputManager.Current.MostRecentInputDevice is MouseDevice)
            e.Handled = true;
    }
}
