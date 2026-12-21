using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private bool _exceptionsOpen;
    private Border? _exceptionsHost;
    private double _exceptionsReservedHeight;
    private static readonly Dictionary<string, string> AppDescriptions = new(StringComparer.OrdinalIgnoreCase);

    private FrameworkElement ExceptionsRow()
    {
        _exceptionsHost = new Border { Child = ExceptionsContent() };
        _scroll.ScrollChanged -= ExceptionsScrollChanged;
        _scroll.ScrollChanged += ExceptionsScrollChanged;
        return _exceptionsHost;
    }

    private void RefreshExceptions()
    {
        if (_exceptionsHost is null) return;
        _exceptionsReservedHeight = 0;
        _exceptionsHost.Child = ExceptionsContent();
    }

    private void ExceptionsScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_exceptionsReservedHeight <= 0 || _exceptionsHost is not { IsLoaded: true } host) return;
        try
        {
            var top = host.TransformToAncestor(_scroll).Transform(new Point(0, 0)).Y;
            var bottom = top + host.ActualHeight;
            if (bottom < 0 || top > _scroll.ViewportHeight) ClearExceptionsReservation();
        }
        catch (InvalidOperationException) { }
    }

    private void ClearExceptionsReservation()
    {
        if (_exceptionsReservedHeight <= 0 && !_exceptionsOpen) return;
        _exceptionsReservedHeight = 0;
        _exceptionsOpen = false;
        _scroll.ScrollChanged -= ExceptionsScrollChanged;
        RefreshExceptions();
    }

    private FrameworkElement ExceptionsContent()
    {
        string title = Loc.S("settingsfullscreen.app_rules");
        var exceptions = S.FullscreenRules;
        if (exceptions.Count == 0) _exceptionsOpen = false;
        var list = new StackPanel();
        foreach (var exception in exceptions)
        {
            if (list.Children.Count > 0)
                list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            list.Children.Add(ExceptionRow(exception));
        }
        var listHost = SubPanel(list, margin: new Thickness(8, 2, 0, 8), padding: new Thickness(12, 0, 8, 4));
        var space = new Border { Child = listHost, MinHeight = 0 };
        var label = TextLine(title, 13, TextPrimary, FontWeights.SemiBold); label.VerticalAlignment = VerticalAlignment.Center;
        var info = HelpIcon(title, () => Loc.S("settingsfullscreen.chooses_what_the_panel_does_in"), 14);
        info.MouseLeftButtonDown += (_, e) => e.Handled = true;
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new HelpHeading(label, info));
        Button? arrow = null;
        void CaptureHeight()
        {
            if (listHost.Visibility != Visibility.Visible) return;
            if (_exceptionsHost is not { } host || !host.IsAncestorOf(space)) return;
            space.MinHeight = 0;
            space.UpdateLayout();
            if (space.ActualHeight > 0) _exceptionsReservedHeight = space.ActualHeight;
            space.MinHeight = _exceptionsReservedHeight;
        }
        void Show(bool open)
        {
            listHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            space.MinHeight = open ? _exceptionsReservedHeight : 0;
            if (arrow is not null) PointArrow(arrow, open);
            if (open) Dispatcher.BeginInvoke(CaptureHeight, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        void Flip()
        {
            if (_exceptionsOpen) CaptureHeight();
            _exceptionsOpen = !_exceptionsOpen;
            Show(_exceptionsOpen);
        }
        if (exceptions.Count > 0)
        {
            arrow = ChevronButton(Loc.S("settingsfullscreen.show_app_rules"), Flip);
            arrow.Margin = new Thickness(2, 0, 0, 0);
            heading.Children.Add(arrow);
        }
        int n = exceptions.Count;
        var count = TextLine(n == 0 ? Loc.S("common.none_2") : Loc.T($"{n} 个应用", n == 1 ? "1 app" : $"{n} apps"), 12, TextTertiary);
        count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(0, 0, 12, 0);
        var add = AddAppButton(Loc.S("settingsfullscreen.add_an_app_rule"), ExceptionMenu);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(count); controls.Children.Add(add);
        var header = new Grid { MinHeight = 44, Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(heading); Grid.SetColumn(controls, 1); header.Children.Add(controls);
        header.MouseLeftButtonDown += (_, e) => { if (arrow is not null) Flip(); e.Handled = true; };
        Show(_exceptionsOpen && n > 0);
        var row = new StackPanel(); row.Children.Add(header); row.Children.Add(space); return row;
    }

    private FrameworkElement ExceptionRow(FullscreenRule rule)
    {
        string name = AppName(rule.Name, rule.Path);
        string key = ScreenPolicy.Key(rule);
        int At(AppSettings settings) => settings.FullscreenRules.FindIndex(entry => string.Equals(ScreenPolicy.Key(entry), key, StringComparison.OrdinalIgnoreCase));
        var column = new StackPanel();
        var row = new Grid { MinHeight = 40, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (rule.Path.Length > 0) row.ToolTip = rule.Path;
        row.Children.Add(AppIcon(rule.Path));
        var labels = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        labels.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); labels.ColumnDefinitions.Add(new ColumnDefinition());
        var title = TextLine(name, 13, TextPrimary); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis;
        var file = TextLine(FileName(rule.Name, rule.Path), 11.5, TextTertiary);
        file.VerticalAlignment = VerticalAlignment.Center; file.Margin = new Thickness(8, 1, 0, 0); file.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(file, 1);
        labels.Children.Add(title); labels.Children.Add(file);
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        var remove = RemoveButton(name, () => { Change(s => s.FullscreenRules.RemoveAll(entry => string.Equals(ScreenPolicy.Key(entry), key, StringComparison.OrdinalIgnoreCase))); RefreshExceptions(); });
        Grid.SetColumn(remove, 2);
        row.Children.Add(remove);
        column.Children.Add(row);
        var picks = new StackPanel { Margin = new Thickness(26, 0, 0, 8) };
        picks.Children.Add(RulePick(name, Loc.S("settingsfullscreen.maximized"), rule.Maximized,
            choice => Change(s => { var i = At(s); if (i >= 0) s.FullscreenRules[i] = s.FullscreenRules[i] with { Maximized = choice }; })));
        picks.Children.Add(RulePick(name, Loc.S("settingsfullscreen.borderless_full_screen"), rule.Borderless,
            choice => Change(s => { var i = At(s); if (i >= 0) s.FullscreenRules[i] = s.FullscreenRules[i] with { Borderless = choice }; })));
        picks.Children.Add(RulePick(name, Loc.S("settingsfullscreen.exclusive_full_screen"), rule.Exclusive,
            choice => Change(s => { var i = At(s); if (i >= 0) s.FullscreenRules[i] = s.FullscreenRules[i] with { Exclusive = choice }; })));
        column.Children.Add(picks);
        return column;
    }

    private Button RemoveButton(string name, Action remove)
    {
        var button = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Width = 24, Height = 26, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        var cross = Stroke("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, TextSecondary);
        cross.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        button.Content = cross;
        AutomationProperties.SetName(button, Loc.S("common.remove_2") + name);
        button.Click += (_, _) => remove();
        return button;
    }

    private Button AddAppButton(string name, Action<Button> open, string? label = null)
    {
        var add = new Button { Style = (Style)FindResource("SettingsOutlineButton"), VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new BrowserLabel { Text = label ?? Loc.S("common.add_app"), VerticalAlignment = VerticalAlignment.Center });
        var chevron = Chevron(); chevron.Margin = new Thickness(6, 1, 0, -1); content.Children.Add(chevron);
        add.Content = content;
        AutomationProperties.SetName(add, name);
        add.Click += (_, _) => open(add);
        return add;
    }

    private FrameworkElement RulePick(string app, string title, WindowBehavior? selected, Action<WindowBehavior?> changed)
    {
        var options = new UniformGrid { Columns = 4, Width = 428 };
        foreach (var choice in new (WindowBehavior? Value, string Label)[]
        {
            (null, Loc.S("settingsfullscreen.follow")), (WindowBehavior.Normal, BehaviorName(WindowBehavior.Normal)),
            (WindowBehavior.Line, BehaviorName(WindowBehavior.Line)), (WindowBehavior.Hide, BehaviorName(WindowBehavior.Hide))
        })
        {
            var option = new RadioButton { Content = choice.Label, Style = (Style)FindResource("SettingsSegment"), GroupName = "Rule" + app + title, IsChecked = selected == choice.Value };
            AutomationProperties.SetName(option, app + " · " + title + " · " + choice.Label);
            WindowBehavior? picked = choice.Value;
            option.Checked += (_, _) => changed(picked);
            options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options));
    }

    private void ExceptionMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var apps = RunningApps.WithWindows()
            .Where(app => !S.FullscreenRules.Any(exception => ScreenPolicy.Matches(exception, app.Name, app.Path)))
            .Select(app => (App: app, Name: AppName(app.Name, app.Path)))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var (app, name) in apps)
            menu.Items.Add(AppMenuItem(name, FileName(app.Name, app.Path), app.Path, () => AddException(new FullscreenRule(app.Name, app.Path)
                { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal })));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.S("common.no_apps_to_add"), IsEnabled = false });
        AddBrowseItem(menu, Loc.S("settingsfullscreen.choose_an_app_to_exempt"), path => AddException(new FullscreenRule(System.IO.Path.GetFileNameWithoutExtension(path), path)
            { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal }));
        menu.IsOpen = true;
    }

    private ContextMenu AppMenu(Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        menu.Resources["MenuSurface"] = UI.Brush(_palette.Popup);
        menu.Resources["MenuInk"] = menu.Resources["MenuInkHover"] = UI.Brush(_palette.Primary);
        menu.Resources["MenuEdge"] = UI.Brush(_palette.Border);
        menu.Resources["MenuHover"] = UI.Brush(_palette.Dark ? "#25252B" : "#E8E9EF");
        menu.Resources["MenuRule"] = UI.Brush(_palette.Divider);
        return menu;
    }

    private static MenuItem AppMenuItem(string name, string detail, string path, Action add)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(AppIcon(path));
        line.Children.Add(new BrowserLabel { Text = name, VerticalAlignment = VerticalAlignment.Center });
        if (detail.Length > 0 && !string.Equals(detail, name, StringComparison.OrdinalIgnoreCase))
            line.Children.Add(new BrowserLabel { Text = detail, Opacity = .55, FontSize = 11.5, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var item = new MenuItem { Header = line, ToolTip = path.Length > 0 ? path : null };
        AutomationProperties.SetName(item, name);
        item.Click += (_, _) => add();
        return item;
    }

    private void AddException(FullscreenRule rule)
    {
        Change(s => s.FullscreenRules.Add(rule));
        RefreshExceptions();
    }

    private static FrameworkElement AppIcon(string path)
    {
        ProcessIcons.Prepare(path);
        return new Image { Source = ProcessIcons.For(path), Width = 16, Height = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    private static string AppName(string processName, string path)
    {
        if (path.Length == 0) return processName;
        if (AppDescriptions.TryGetValue(path, out var known)) return known.Length > 0 ? known : processName;
        string description = "";
        try
        {
            var text = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(text) && text.Length <= 40) description = text;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { }
        AppDescriptions[path] = description;
        return description.Length > 0 ? description : processName;
    }

    private static string FileName(string processName, string path)
        => path.Length > 0 ? System.IO.Path.GetFileName(path) : ScreenPolicy.NormalizeName(processName) + ".exe";
}
