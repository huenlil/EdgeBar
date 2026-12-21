using System.Globalization;
using System.Windows;
using EdgeBar.Core;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private FrameworkElement SettingLabel(string title, Func<string>? help = null)
    {
        var label = TextLine(title, 13, TextPrimary, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        if (help is null) return label;
        return new HelpHeading(label, HelpIcon(title, help, 14)) { InkCentred = true, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    }

    private FrameworkElement SubSettingLabel(string title, Func<string>? help = null)
    {
        var label = TextLine(title, 12.5, _palette.SubItemText, FontWeights.Normal);
        label.SetResourceReference(TextBlock.ForegroundProperty, "SettingsSubItemText");
        label.VerticalAlignment = VerticalAlignment.Center;
        if (help is null) return label;
        return new HelpHeading(label, HelpIcon(title, help, 14)) { InkCentred = true, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    }

    private Border SubPanel(FrameworkElement child, Thickness? margin = null, Thickness? padding = null)
    {
        string accent = _palette.GroupColor(GroupKindForPage(_page));
        return new Border
        {
            Background = UI.Brush(_palette.SubPanelBg),
            BorderBrush = _palette.Tinted(accent, _palette.Dark ? 0.6 : 0.5),
            BorderThickness = new Thickness(2.5, 0, 0, 0),
            CornerRadius = new CornerRadius(0, 6, 6, 0),
            Margin = margin ?? new Thickness(8, 2, 0, 8),
            Padding = padding ?? new Thickness(12, 4, 12, 6),
            Child = child,
        };
    }

    private FrameworkElement SubToggle(string title, bool value, Action<bool> changed, bool enabled = true, string? help = null, bool keepPreview = false)
    {
        var label = TextLine(title, 12.5, _palette.SubItemText, FontWeights.Normal);
        label.SetResourceReference(TextBlock.ForegroundProperty, "SettingsSubItemText");
        var toggle = new CheckBox { Content = label, Style = (Style)FindResource("SettingsToggle"), IsChecked = value, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        if (keepPreview) KeepPreview(toggle);
        AutomationProperties.SetName(toggle, title); toggle.Checked += (_, _) => changed(true); toggle.Unchecked += (_, _) => changed(false);
        if (help is not null)
        {
            toggle.Content = null; toggle.Padding = new Thickness(0);
            var row = new Grid { MinHeight = 40, Margin = new Thickness(0) };
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            labels.Children.Add(SubSettingLabel(title, () => help));
            row.Children.Add(labels);
            toggle.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(toggle, 1); row.Children.Add(toggle);
            return row;
        }
        return new Border { Child = toggle, Padding = new Thickness(0), Height = 40 };
    }

    private FrameworkElement HelpIcon(string title, Func<string> help, double size)
    {
        var icon = Stroke("M 7,1 A 6,6 0 1 1 6.99,1 M 7,6.5 V 10 M 7,4 V 4.1", 14, 14, TextTertiary);
        if (size != 14) icon.LayoutTransform = new ScaleTransform(size / 14, size / 14);
        var info = new HelpMark
        {
            Width = size + 8, Height = 24, Margin = new Thickness(3, 0, 0, 0), Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center, Focusable = true, Cursor = Cursors.Help,
            Child = icon, FocusVisualStyle = (Style)FindResource("SettingsHelpFocus")
        };
        AttachSettingHelp(info, title, help);
        return info;
    }

    private sealed class HelpMark : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Button, () => AutomationProperties.GetName(this),
            () => { if (ToolTip is ToolTip tip) tip.IsOpen = !tip.IsOpen; });
    }

    private static void AttachSettingHelp(FrameworkElement info, string title, Func<string> help)
    {
        var description = new BrowserLabel { TextWrapping = TextWrapping.Wrap, MaxWidth = 320 };
        var tooltip = new ToolTip { Content = description, PlacementTarget = info, Placement = PlacementMode.Bottom, HorizontalOffset = -4, VerticalOffset = 4 };
        if (Fonts.IsPlain) tooltip.FontFamily = Fonts.Panel;
        info.ToolTip = tooltip;
        ToolTipService.SetInitialShowDelay(info, 0);
        ToolTipService.SetBetweenShowDelay(info, 0);
        void UpdateHelp()
        {
            description.Text = help();
            AutomationProperties.SetHelpText(info, description.Text);
        }
        UpdateHelp();
        AutomationProperties.SetName(info, Loc.S("settingscontrols.about", title));
        info.ToolTipOpening += (_, _) => UpdateHelp();
        info.MouseEnter += (_, _) => { UpdateHelp(); tooltip.IsOpen = true; };
        info.MouseLeave += (_, _) => tooltip.IsOpen = false;
        info.GotKeyboardFocus += (_, _) => { UpdateHelp(); tooltip.IsOpen = true; };
        info.LostKeyboardFocus += (_, _) => tooltip.IsOpen = false;
        info.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { tooltip.IsOpen = false; e.Handled = true; } };
        info.Unloaded += (_, _) => tooltip.IsOpen = false;
    }

    private void FieldFocus(Border frame, UIElement input, Func<Brush> rest) =>
        input.IsKeyboardFocusWithinChanged += (_, _) => frame.BorderBrush = input.IsKeyboardFocusWithin ? UI.Brush(_palette.Accent) : rest();

    private readonly Dictionary<string, (double X, DateTime Pressed)> _segmentPresses = [];

    private Border SegmentBorder(FrameworkElement content, bool onCard = false)
    {
        var options = ((Panel)content).Children.OfType<RadioButton>().ToList();
        string group = options.FirstOrDefault()?.GroupName ?? "";
        var move = new TranslateTransform();
        var highlight = new Border { CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false, RenderTransform = move, Visibility = Visibility.Hidden };
        highlight.SetResourceReference(Border.BackgroundProperty, "SettingsFillSelected");
        highlight.BorderThickness = new Thickness(1); highlight.SetResourceReference(Border.BorderBrushProperty, "SettingsInputBorder");
        var host = new Grid(); host.Children.Add(highlight); host.Children.Add(content);
        void Slide(double from, double to)
        {
            if (!Soft.Enabled || Math.Abs(from - to) < 0.5) { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to; return; }
            var slide = new System.Windows.Media.Animation.DoubleAnimation(from, to, TimeSpan.FromMilliseconds(200))
            { EasingFunction = Soft.Out };
            slide.Completed += (_, _) => { if (move.X == to) { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to; } };
            move.BeginAnimation(TranslateTransform.XProperty, slide);
        }
        void Place(bool changed)
        {
            var chosen = options.FirstOrDefault(o => o.IsChecked == true);
            if (chosen is null || chosen.ActualWidth <= 0 || !host.IsAncestorOf(chosen)) { highlight.Visibility = Visibility.Hidden; return; }
            var at = chosen.TranslatePoint(new Point(), host);
            highlight.Width = chosen.ActualWidth; highlight.Height = chosen.ActualHeight; highlight.Margin = new Thickness(0, at.Y, 0, 0);
            double from = move.X;
            bool animate = changed && highlight.Visibility == Visibility.Visible;
            if (!changed && _segmentPresses.TryGetValue(group, out var press) && DateTime.Now - press.Pressed < TimeSpan.FromMilliseconds(800))
            { from = press.X; animate = true; _segmentPresses.Remove(group); }
            if (animate) Slide(from, at.X); else { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = at.X; }
            highlight.Visibility = Visibility.Visible;
        }
        foreach (var option in options)
        {
            option.PreviewMouseLeftButtonDown += (_, _) => { if (highlight.Visibility == Visibility.Visible) _segmentPresses[group] = (move.X, DateTime.Now); };
            option.Checked += (_, _) => Place(true);
        }
        host.Loaded += (_, _) => { if (highlight.Visibility != Visibility.Visible) Place(false); };
        host.SizeChanged += (_, _) => { if (move.HasAnimatedProperties) return; Place(false); };
        return new Border { Child = host, Background = UI.Brush(onCard ? _palette.InsetTrack : Inset), CornerRadius = new CornerRadius(7), Padding = new Thickness(3), Margin = new Thickness(0, 4, 0, 4) };
    }

    private (Slider Slider, Border Number) NumericControls(string title, double value, double min, double max, double tick, string unit, Action<double> changed, double[]? steps = null)
        => NumericControls(title, value, min, max, tick, unit, changed, steps, out _);

    private (Slider Slider, Border Number) NumericControls(string title, double value, double min, double max, double tick, string unit, Action<double> changed, double[]? steps, out TextBox input)
    {
        double Position(double number) => steps is null ? Math.Clamp(Math.Round(number),min,max) : Array.IndexOf(steps,steps.MinBy(step=>Math.Abs(step-number)));
        double Number(double position) => steps is null ? position : steps[(int)Math.Round(position)];
        string Shown(double position) => Number(position).ToString(steps is null ? "0" : "0.#",CultureInfo.InvariantCulture);
        if(steps is not null){min=0;max=steps.Length-1;tick=1;}
        var slider = new Slider { Style=(Style)FindResource("SettingsSlider"),Minimum=min,Maximum=max,Value=Position(value),
            SmallChange=tick,LargeChange=tick*2,TickFrequency=tick,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center };
        var box = new TextBox { Style=(Style)FindResource("SettingsNumber"),Width=40,Text=Shown(slider.Value),VerticalAlignment=VerticalAlignment.Center };
        input = box;
        AutomationProperties.SetName(slider,title); AutomationProperties.SetName(box,Loc.S("settingscollapsedsize.value", title));
        var units=TextLine(unit,10,TextTertiary);units.Margin=new Thickness(4,0,6,0);units.VerticalAlignment=VerticalAlignment.Center;
        var minus=new RepeatButton { Style=(Style)FindResource("SettingsStepper"),Content="−" };
        var plus=new RepeatButton { Style=(Style)FindResource("SettingsStepper"),Content="+" };
        AutomationProperties.SetName(minus,Loc.S("settingscollapsedsize.decrease", title));AutomationProperties.SetName(plus,Loc.S("settingscollapsedsize.increase", title));
        var chip=NumberBox.Create(box,units,minus,plus,UI.Brush(Divider),UI.Brush(_palette.Input),UI.Brush(_palette.InputBorder));
        FieldFocus(chip, box, () => UI.Brush(_palette.InputBorder));
        void Move(double position)
        {
            var next=Math.Clamp(Math.Round(position),min,max);
            if(Math.Abs(slider.Value-next)<.01) { box.Text=Shown(next);return; }
            slider.Value=next;
        }
        slider.ValueChanged+=(_,_)=>{box.Text=Shown(slider.Value);changed(Number(slider.Value));};
        void Commit()
        {
            if(double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)&&double.IsFinite(number))Move(Position(number));
            box.Text=Shown(slider.Value);
        }
        minus.Click+=(_,_)=>Move(slider.Value-tick);plus.Click+=(_,_)=>Move(slider.Value+tick);
        box.LostKeyboardFocus+=(_,_)=>Commit();
        box.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Commit();e.Handled=true;}if(e.Key==Key.Escape){box.Text=Shown(slider.Value);e.Handled=true;}};
        return(slider,chip);
    }
    private FrameworkElement Dimension(string title, double value, double min, double max, Action<double> changed)
        => Dimension(title, value, min, max, changed, out _);

    private FrameworkElement Dimension(string title, double value, double min, double max, Action<double> changed, out Action<double> display)
    {
        var panel=new StackPanel();
        bool updating = false;
        var controls = NumericControls(title, value, min, max, 10, "DIP", v => { if (!updating) changed(v); });
        display = v =>
        {
            updating = true;
            try { controls.Slider.Value = v; }
            finally { updating = false; }
        };
        KeepPreview(controls.Slider); KeepPreview(controls.Number);
        var head=new DockPanel();DockPanel.SetDock(controls.Number,Dock.Right);head.Children.Add(controls.Number);
        var label=TextLine(title,12.5,_palette.SubItemText,FontWeights.Normal);label.SetResourceReference(TextBlock.ForegroundProperty,"SettingsSubItemText");label.VerticalAlignment=VerticalAlignment.Center;head.Children.Add(label);panel.Children.Add(head);
        controls.Slider.Margin=new Thickness(0,24,0,6);panel.Children.Add(controls.Slider);
        var scale=new DockPanel();var last=TextLine(max.ToString("0"),10,TextTertiary);DockPanel.SetDock(last,Dock.Right);scale.Children.Add(last);scale.Children.Add(TextLine(min.ToString("0"),10,TextTertiary));panel.Children.Add(scale);
        return panel;
    }

    private bool Confirm(string title, string message, string action, bool danger = true, FrameworkElement? subject = null)
    {
        var dialog = new Window { Title = title, Owner = this, Width = 400, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary), ResizeMode = ResizeMode.NoResize };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/EdgeBar;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog);
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
        bool confirmed = false;
        dialog.Content = ConfirmFrame(dialog, title, message, action, danger, subject, chosen => { confirmed = chosen; dialog.Close(); }, out var cancel);
        dialog.Loaded += (_, _) => cancel.Focus();
        dialog.ShowModal();
        return confirmed;
    }

    private Border ConfirmFrame(FrameworkElement styles, string title, string message, string action, bool danger, FrameworkElement? subject, Action<bool> done, out Button cancel)
    {
        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        var heading = TextLine(title, 16, TextPrimary, FontWeights.SemiBold); heading.Margin = new Thickness(0, 0, 0, 10); panel.Children.Add(heading);
        if (subject is not null) { subject.Margin = new Thickness(0, 4, 0, 14); panel.Children.Add(subject); }
        var text = TextLine(message, 12.5, TextSecondary); text.TextWrapping = TextWrapping.Wrap; panel.Children.Add(text);
        cancel = ActionButton(Loc.S("common.cancel"), () => done(false)); cancel.Style = (Style)styles.FindResource("SettingsOutlineButton"); cancel.IsCancel = true;
        var confirm = ActionButton(action, () => done(true)); confirm.Style = (Style)styles.FindResource(danger ? "SettingsDangerButton" : "SettingsPrimaryButton");
        foreach (var button in new[] { cancel, confirm }) { button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6); }
        confirm.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(cancel); buttons.Children.Add(confirm); panel.Children.Add(buttons);
        var frame = new Border { BorderThickness = new Thickness(1), Child = panel };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface");
        return frame;
    }
}

internal static class NavAccent
{
    public static readonly DependencyProperty BrushProperty = DependencyProperty.RegisterAttached(
        "Brush", typeof(Brush), typeof(NavAccent), new PropertyMetadata(null));

    public static Brush? GetBrush(DependencyObject element) => (Brush?)element.GetValue(BrushProperty);
    public static void SetBrush(DependencyObject element, Brush? value) => element.SetValue(BrushProperty, value);
}

internal sealed class DropDownButton : System.Windows.Controls.Button
{
    public Func<string> Value { get; init; } = () => "";
    public System.Windows.Controls.Primitives.Popup? Menu
    {
        get => _menu;
        set
        {
            _menu = value;
            if (value is null) return;
            value.Opened += (_, _) => Changed(ExpandCollapseState.Collapsed, ExpandCollapseState.Expanded);
            value.Closed += (_, _) => Changed(ExpandCollapseState.Expanded, ExpandCollapseState.Collapsed);
        }
    }
    private System.Windows.Controls.Primitives.Popup? _menu;
    private void Changed(ExpandCollapseState from, ExpandCollapseState to) =>
        (UIElementAutomationPeer.FromElement(this) as Peer)?.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, from, to);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(DropDownButton owner) : ButtonAutomationPeer(owner), IExpandCollapseProvider, IValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;
        protected override string GetClassNameCore() => nameof(DropDownButton);
        public override object GetPattern(PatternInterface pattern) =>
            pattern is PatternInterface.ExpandCollapse or PatternInterface.Value ? this : base.GetPattern(pattern);
        public ExpandCollapseState ExpandCollapseState => owner._menu?.IsOpen == true ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
        public void Expand() { if (owner._menu?.IsOpen != true) ((IInvokeProvider)this).Invoke(); }
        public void Collapse() { if (owner._menu is { IsOpen: true } menu) menu.IsOpen = false; }
        public string Value => owner.Value();
        public bool IsReadOnly => true;
        public void SetValue(string value) => throw new InvalidOperationException();
    }
}
