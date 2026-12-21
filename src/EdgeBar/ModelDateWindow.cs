using System.Windows;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed class ModelDateWindow : Window
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TitledWindowPeer(this);
    internal ModelDatePicker Picker { get; }
    internal event Action<UsageDateRange>? Applied;
    internal event Action? Cancelled;
    internal UsageDateRange? SelectedRange => Picker.SelectedRange;

    internal ModelDateWindow(UsageDateRange range, PanelLook? look = null)
    {
        look ??= PanelTheme.Main;
        PanelLook.Set(this, look); look.PublishTo(Resources, onlyOwn: true);
        Title = Loc.S("modeldatewindow.by_date"); Width = 246; WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true;
        FontFamily = UI.PanelFont;
        Picker = new ModelDatePicker(range, look.Current) { VerticalAlignment = VerticalAlignment.Top };
        Picker.Applied += selected => { Applied?.Invoke(selected); Close(); };
        Picker.Cancelled += () => { Cancelled?.Invoke(); Close(); };
        Content = Picker;
        Picker.Background = UI.Brush(look.Glass("popup"));
        look.GlassText(this);
        Height = Picker.FullHeight(Width);
    }

    internal void ChooseDate(DateTime date) => Picker.ChooseDate(date);
    internal void ApplySelection() => Picker.ApplySelection();
}
