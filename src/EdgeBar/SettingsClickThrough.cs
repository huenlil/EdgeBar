using System.Windows;
using System.Windows.Controls;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private CheckBox? _clickThroughBox;

    private FrameworkElement ClickThroughRows()
    {
        var clickable = SubToggle(Loc.S("settingsclickthrough.expanded_panel_takes_clicks"), S.ClickThroughPanel, value => Change(s => s.ClickThroughPanel = value, PanelRefresh.ClickThrough),
            help: Loc.S("settingsclickthrough.when_on_the_expanded_panel_takes"));
        var keyboard = SubToggle(Loc.S("settingsclickthrough.panel_takes_keyboard_input"), S.ClickThroughKeyboard, value => Change(s => s.ClickThroughKeyboard = value, PanelRefresh.ClickThrough),
            help: Loc.S("settingsclickthrough.an_assistive_option_that_works_like"));
        var subStack = new StackPanel();
        subStack.Children.Add(clickable);
        subStack.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
        subStack.Children.Add(keyboard);
        var more = SubPanel(subStack, margin: new Thickness(8, 2, 0, 8), padding: new Thickness(12, 0, 8, 0));
        more.Visibility = S.ClickThrough ? Visibility.Visible : Visibility.Collapsed;
        var main = Toggle(Loc.S("settingsclickthrough.mouse_pass_through"), S.ClickThrough, value =>
        {
            if (S.ClickThrough != value) Change(s => { s.ClickThrough = value; s.ClickThroughByRule = false; }, PanelRefresh.ClickThrough);
            more.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }, help: Loc.S("settingsclickthrough.when_on_the_pointer_passing_over"));
        _clickThroughBox = ((Panel)main).Children.OfType<CheckBox>().FirstOrDefault();
        var group = new StackPanel();
        group.Children.Add(main); group.Children.Add(more);
        return group;
    }

    internal void ClickThroughChanged()
    {
        if (_clickThroughBox is { IsLoaded: true } box && box.IsChecked != S.ClickThrough) box.IsChecked = S.ClickThrough;
    }
}
