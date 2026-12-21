using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal abstract class ControlDialog : Window
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TitledWindowPeer(this);
    protected readonly SettingsPalette Palette;
    protected readonly StackPanel Body = new();

    protected ControlDialog(SettingsTheme theme, string title)
    {
        Palette = new SettingsPalette(SettingsPalette.IsDark(theme));
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/EdgeBar;component/SettingsResources.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/EdgeBar;component/ControlDialogResources.xaml", UriKind.Relative) });
        Palette.Apply(Resources); Style = (Style)FindResource(typeof(Window));
        Title = title; Width = 480; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen; ShowInTaskbar = false;
        FontFamily = UI.PanelFont; Background = UI.Brush(Palette.Surface); Foreground = UI.Brush(Palette.Primary);
        Native.SettingsChrome.Apply(this); ResizeMode = ResizeMode.NoResize;
        SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(this, Palette.Dark);
        KeyboardNavigation.SetTabNavigation(Body, KeyboardNavigationMode.Cycle);
        Body.Children.Add(Text(Title, 20, Palette.Primary, true, 28));
    }

    protected static TextBlock Text(string value, double size, string color, bool bold = false, double lineHeight = 20)
    {
        var text = UI.Line(value, size, color); text.TextWrapping = TextWrapping.Wrap; text.LineHeight = lineHeight;
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        if (bold) text.FontWeight = FontWeights.SemiBold;
        return text;
    }

    protected TextBlock Add(string value, double top, double size = 13, string? color = null, bool bold = false, Panel? into = null)
    {
        var text = Text(value, size, color ?? Palette.Secondary, bold, bold ? 20 : 21); text.Margin = new Thickness(0, top, 0, 0);
        (into ?? Body).Children.Add(text); return text;
    }

    protected StackPanel AddNotice(string heading, bool warning = false)
    {
        var notice = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new System.Windows.Shapes.Path { Width = warning ? 16 : 15, Height = warning ? 16 : 15, Stretch = warning ? Stretch.None : Stretch.Uniform,
            Data = Geometry.Parse(warning ? "M8,1.8 L14.6,13.6 H1.4 Z M8,6.2 V9.4 M8,11.5 V11.6"
                : "M8,1.5 L13.5,3.6 V7.4 C13.5,10.7 11.2,13.3 8,14.5 C4.8,13.3 2.5,10.7 2.5,7.4 V3.6 Z M5.6,8 L7.4,9.8 L10.6,6.4"),
            Stroke = UI.Brush(Palette.Secondary), StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(Text(heading, 13.5, Palette.Primary, true)); notice.Children.Add(head);
        Body.Children.Add(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 13), Margin = new Thickness(0, 20, 0, 0),
            Background = UI.Brush(Palette.Inset), BorderBrush = UI.Brush(Palette.RowDivider), BorderThickness = new Thickness(1), Child = notice });
        return notice;
    }

    protected void Finish(string confirm)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        var cancel = new Button { Content = Loc.S("common.cancel"), Style = (Style)FindResource("ControlDialogButton"), IsCancel = true, Margin = new Thickness(0, 0, 10, 0) };
        var enable = new Button { Content = confirm, Style = (Style)FindResource("ControlDialogPrimaryButton") };
        AutomationProperties.SetName(cancel, Loc.S("common.cancel")); AutomationProperties.SetName(enable, confirm);
        cancel.Click += (_, _) => DialogResult = false; enable.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(cancel); buttons.Children.Add(enable); Body.Children.Add(buttons);
        Content = new Border { Background = UI.Brush(Palette.Surface), Padding = new Thickness(28, 24, 28, 24), Child = Body };
        Loaded += (_, _) => cancel.Focus();
    }
}
