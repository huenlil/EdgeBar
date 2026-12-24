using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private const double SketchGap = 6;

    private static string ExpandedName(ExpandedItem item) => item switch
    {
        ExpandedItem.Gpu => "GPU", ExpandedItem.Memory => Loc.S("common.memory"), ExpandedItem.Download => Loc.S("common.download"), ExpandedItem.Upload => Loc.S("common.upload"),
        ExpandedItem.Frames => Loc.S("common.frame_rate"), ExpandedItem.Storage => Loc.S("common.drives"), ExpandedItem.Power => Loc.S("settingsmonitorexpanded.power_and_battery"),
        ExpandedItem.Processes => Loc.S("monitorprocesses.process_list"), _ => "CPU"
    };

    private static string ExpandedHelp(ExpandedItem item) => item switch
    {
        ExpandedItem.Cpu => Loc.S("settingsmonitorexpanded.total_cpu_usage_with_an_option"),
        ExpandedItem.Gpu => Loc.S("settingsmonitorexpanded.the_gpu_s_usage_and_each"),
        ExpandedItem.Memory => Loc.S("settingsmonitorexpanded.memory_in_use_and_the_commit"),
        ExpandedItem.Download => Loc.S("settingsmonitorexpanded.the_download_rate"),
        ExpandedItem.Upload => Loc.S("settingsmonitorexpanded.the_upload_rate"),
        ExpandedItem.Frames => Loc.S("settingsmonitorexpanded.the_frame_rate_of_the_program"),
        ExpandedItem.Storage => Loc.S("settingsmonitorexpanded.usb_external_network_and_optical_drives"),
        ExpandedItem.Power => Loc.S("settingsmonitorexpanded.system_power_and_this_pc_s"),
        _ => Loc.S("settingsmonitorexpanded.lists_the_apps_using_the_most")
    };

    private static MonitorRole[] ExpandedRoles(ExpandedItem item) => item switch
    {
        ExpandedItem.Cpu => [MonitorRole.Cpu, MonitorRole.Efficiency], ExpandedItem.Gpu => [MonitorRole.Gpu], ExpandedItem.Memory => [MonitorRole.Memory],
        ExpandedItem.Download => [MonitorRole.Download], ExpandedItem.Upload => [MonitorRole.Upload], ExpandedItem.Frames => [MonitorRole.Frames],
        ExpandedItem.Storage => [MonitorRole.Storage], ExpandedItem.Power => [MonitorRole.Power, MonitorRole.Battery], _ => []
    };

    private static ExpandedReading ExpandedOf(AppSettings settings, ExpandedItem item) => settings.ExpandedReadings.First(reading => reading.Item == item);

    private void EditExpanded(Action<List<ExpandedReading>> edit)
        => Resize(s => { var list = ExpandedMonitor.Normalize(s.ExpandedReadings); edit(list); s.ExpandedReadings = list; }, PanelPage.Monitor);

    private Action? _refreshExpanded;

    private (FrameworkElement Chips, FrameworkElement Sketch) ExpandedOptions()
    {
        bool syncing = false;
        var refresh = new List<Action>();
        void Refresh() { syncing = true; try { foreach (var update in refresh) update(); RefreshMonitorSets(); } finally { syncing = false; } }
        _refreshExpanded = Refresh;
        void Edit(Action<List<ExpandedReading>> edit) { if (syncing) return; EditExpanded(edit); Refresh(); }

        var cells = new UniformGrid { Columns = 5, Margin = new Thickness(0, 8, -8, 4) };
        foreach (var item in ExpandedMonitor.Order) cells.Children.Add(ExpandedChip(item, refresh, Edit));
        var heat = PickChip(Loc.S("settingsmonitorexpanded.temperatures"), [],
            Loc.S("settingsmonitorexpanded.the_cpu_s_the_gpu_s"),
            refresh);
        heat.Checked += (_, _) => { if (!syncing) Resize(s => s.MonitorTemperatures = true, PanelPage.Monitor); };
        heat.Unchecked += (_, _) => { if (!syncing) Resize(s => s.MonitorTemperatures = false, PanelPage.Monitor); };
        refresh.Add(() => heat.IsChecked = S.MonitorTemperatures);
        var gridOptions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var title = SettingLabel(Loc.S("settingsmonitorexpanded.what_the_page_shows"), null);
        title.Margin = new Thickness(0, 12, 0, 0);
        var switches = new StackPanel();
        switches.Children.Add(title);
        switches.Children.Add(cells);
        switches.Children.Add(gridOptions);

        var order = ExpandedSketch(refresh);
        var editor = ExpandedGridEditor(refresh);
        var layout = new StackPanel();
        switches.Children.Insert(0, MusicChoice(Loc.S("settingsmonitorexpanded.layout_mode"), S.ExpandedCustomCards,
            [(false, Loc.S("settingsmonitorexpanded.reorder_only")), (true, Loc.S("settingsmonitorexpanded.grid_layout"))],
            value => { Resize(s => s.ExpandedCustomCards = value, PanelPage.Monitor); Refresh(); FrameAccessChanged?.Invoke(); }, keepPreview: true));
        var setsDivider = new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(0, 12, 0, 12) };
        switches.Children.Insert(0, setsDivider);
        switches.Children.Insert(0, MonitorCustomSetsRow(MonitorPresetScope.Expanded));
        layout.Children.Add(order);
        layout.Children.Add(editor);
        refresh.Add(() =>
        {
            cells.Visibility = order.Visibility = S.ExpandedCustomCards ? Visibility.Collapsed : Visibility.Visible;
            title.Visibility = cells.Visibility;
            editor.Visibility = S.ExpandedCustomCards ? Visibility.Visible : Visibility.Collapsed;
            var holder = S.ExpandedCustomCards ? (Panel)gridOptions : cells;
            if (heat.Parent != holder)
            {
                (heat.Parent as Panel)?.Children.Remove(heat);
                holder.Children.Add(heat);
            }
        });
        Refresh();
        return (KeepPreview(switches), layout);
    }

    private ToggleButton PickChip(string name, MonitorRole[] roles, string help, List<Action> refresh)
    {
        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        var fills = Enumerable.Range(0, Math.Max(1, roles.Length)).Select(channel =>
            new Ellipse { Width = 8, Height = 8, Margin = new Thickness(channel == 0 ? 0 : 3, 0, 0, 0) }).ToArray();
        foreach (var fill in fills) dots.Children.Add(fill);
        var content = new MarkedLine(dots, new BrowserLabel { Text = name, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis }, 7);
        refresh.Add(() =>
        {
            var colors = MonitorThemeColors.For(S);
            for (int channel = 0; channel < fills.Length; channel++) fills[channel].Fill = UI.Brush(roles.Length > 0 ? RoleColor(colors, roles[channel]) : TextTertiary);
        });
        var chip = new ToggleButton { Style = (Style)FindResource("SettingsPickChip"), Content = content, Margin = new Thickness(0, 0, 8, 8), ToolTip = help };
        AutomationProperties.SetName(chip, Loc.S("settingsmonitorexpanded.show_when_expanded") + name); AutomationProperties.SetHelpText(chip, help);
        return chip;
    }

    private ToggleButton ExpandedChip(ExpandedItem item, List<Action> refresh, Action<Action<List<ExpandedReading>>> edit)
    {
        var chip = PickChip(ExpandedName(item), ExpandedRoles(item), ExpandedHelp(item), refresh);
        chip.Checked += (_, _) =>
        {
            bool was = ExpandedOf(S, item).Visible;
            edit(list => list.First(reading => reading.Item == item).Visible = true);
            if (item == ExpandedItem.Frames && !was) AskFrameAccess();
        };
        chip.Unchecked += (_, _) => { edit(list => list.First(reading => reading.Item == item).Visible = false); if (item == ExpandedItem.Frames) FrameAccessChanged?.Invoke(); };
        refresh.Add(() => chip.IsChecked = ExpandedOf(S, item).Visible);
        return chip;
    }

    private static string BlockName(IReadOnlyList<ExpandedItem> block, IReadOnlyList<ExpandedReading> readings)
        => string.Join(" + ", readings.Where(reading => reading.Visible && ExpandedMonitor.BlockOf(reading.Item) == block).Select(reading => ExpandedName(reading.Item)));

    private static double BlockHeight(IReadOnlyList<ExpandedItem> block) => block[0] switch { ExpandedItem.Cpu => 64, ExpandedItem.Memory => 52, _ => 32 };

    private static TextBlock SketchText(string name)
    {
        var text = new BrowserLabel { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "SettingsAccentText");
        return text;
    }
    private static Border SketchRow(FrameworkElement child)
    {
        var row = new Border { CornerRadius = new CornerRadius(5), Height = 30, Child = child, Background = Brushes.Transparent };
        row.SetResourceReference(Border.BackgroundProperty, "SettingsAccentTintStrong");
        return row;
    }

    private Grid SketchPair(FrameworkElement first, FrameworkElement second, Action swap, bool vertical = false, Action<MouseEventArgs, Action?>? escape = null,
        Action<FrameworkElement, Action<MouseEventArgs>>? starters = null)
    {
        var pair = new Grid { Background = Brushes.Transparent };
        Point pressed = default;
        pair.PreviewMouseLeftButtonDown += (_, e) => pressed = e.GetPosition(pair);
        if (vertical)
        {
            pair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); pair.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SketchGap) });
            pair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(second, 2);
        }
        else
        {
            pair.ColumnDefinitions.Add(new ColumnDefinition()); pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SketchGap) }); pair.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(second, 2);
        }
        pair.Children.Add(first); pair.Children.Add(second);
        var axis = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        var moves = new Dictionary<FrameworkElement, TranslateTransform> { [first] = new(), [second] = new() };
        first.RenderTransform = moves[first]; second.RenderTransform = moves[second];
        double Along(MouseEventArgs e) { var at = e.GetPosition(pair); return vertical ? at.Y : at.X; }
        double Size(FrameworkElement part) => vertical ? part.ActualHeight : part.ActualWidth;
        double Offset(FrameworkElement part) => (double)moves[part].GetValue(axis);
        void Place(FrameworkElement part, double offset) { moves[part].BeginAnimation(axis, null); moves[part].SetValue(axis, offset); }
        void Slide(FrameworkElement part, double to, Action? done = null)
        {
            double from = Offset(part);
            if (!Soft.Enabled || Math.Abs(from - to) < .1) { Place(part, to); done?.Invoke(); return; }
            var motion = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(Soft.Choose)) { EasingFunction = Soft.Out };
            if (done is not null) motion.Completed += (_, _) => done();
            moves[part].BeginAnimation(axis, motion);
        }
        bool settling = false;
        void Drag(FrameworkElement part, FrameworkElement other, int direction)
        {
            part.Cursor = Cursors.SizeAll;
            double start = double.NaN;
            Point down = default;
            bool past = false;
            double Reach() => Size(other) + SketchGap;
            void Stop(bool swapped)
            {
                if (double.IsNaN(start)) return;
                start = double.NaN;
                if (part.IsMouseCaptured) part.ReleaseMouseCapture();
                if (swapped)
                {
                    settling = true;
                    Slide(part, direction * Reach(), swap);
                    return;
                }
                Slide(part, 0, () => Panel.SetZIndex(part, 0)); Slide(other, 0);
            }
            void Begin(MouseEventArgs e)
            {
                if (settling) return;
                Place(part, Offset(part)); Place(other, Offset(other));
                down = pressed; start = (vertical ? down.Y : down.X) - Offset(part); past = false; Panel.SetZIndex(part, 2);
                if (!part.CaptureMouse()) { start = double.NaN; Panel.SetZIndex(part, 0); return; }
                if (e is not MouseButtonEventArgs) Follow(e);
            }
            starters?.Invoke(part, Begin);
            part.MouseLeftButtonDown += (_, e) => { e.Handled = true; Begin(e); };
            void Follow(MouseEventArgs e)
            {
                var at = e.GetPosition(pair);
                bool leaves = vertical ? at.Y < -8 || at.Y > pair.ActualHeight + 8
                    : Math.Abs(at.Y - down.Y) > 6 && Math.Abs(at.Y - down.Y) > Math.Abs(at.X - down.X);
                if (escape is not null && leaves)
                {
                    start = double.NaN;
                    Action? pending = null;
                    if (vertical && past) { settling = true; pending = swap; }
                    else { Slide(part, 0, () => Panel.SetZIndex(part, 0)); Slide(other, 0); }
                    past = false;
                    escape(e, pending);
                    return;
                }
                double moved = Along(e) - start;
                Place(part, direction > 0 ? Math.Clamp(moved, 0, Reach()) : Math.Clamp(moved, -Reach(), 0));
                bool now = Math.Abs(Offset(part)) > Reach() / 2;
                if (now != past) { past = now; Slide(other, now ? -direction * (Size(part) + SketchGap) : 0); }
            }
            part.MouseMove += (_, e) =>
            {
                if (double.IsNaN(start) || !part.IsMouseCaptured) return;
                Follow(e);
                e.Handled = true;
            };
            part.MouseLeftButtonUp += (_, e) => { if (!double.IsNaN(start)) { e.Handled = true; Stop(past); } };
            part.LostMouseCapture += (_, e) => { if (e.OriginalSource == part) Stop(false); };
        }
        Drag(first, second, 1); Drag(second, first, -1);
        return pair;
    }

    private FrameworkElement MetricsInside(IReadOnlyList<ExpandedReading> readings, Action<ExpandedItem> swap, SketchGrip grip)
    {
        var shown = readings.Where(reading => reading.Visible && ExpandedMonitor.BlockOf(reading.Item)[0] == ExpandedItem.Memory).Select(reading => reading.Item).ToList();
        var rates = shown.Where(item => item != ExpandedItem.Memory).ToList();
        Action<MouseEventArgs>? row = null;
        FrameworkElement network = rates.Count == 1 ? SketchRow(SketchText(ExpandedName(rates[0])))
            : SketchPair(SketchRow(SketchText(ExpandedName(rates[0]))), SketchRow(SketchText(ExpandedName(rates[1]))), () => swap(ExpandedItem.Download),
                escape: (e, _) => { if (row is not null) row(e); else grip.Start?.Invoke(e, null); });
        if (!shown.Contains(ExpandedItem.Memory)) return network;
        var memory = SketchRow(SketchText(ExpandedName(ExpandedItem.Memory)));
        void Starters(FrameworkElement part, Action<MouseEventArgs> begin) { if (part == network) row = begin; }
        return shown[0] == ExpandedItem.Memory
            ? SketchPair(memory, network, () => swap(ExpandedItem.Memory), vertical: true, escape: (e, pending) => grip.Start?.Invoke(e, pending), starters: Starters)
            : SketchPair(network, memory, () => swap(ExpandedItem.Memory), vertical: true, escape: (e, pending) => grip.Start?.Invoke(e, pending), starters: Starters);
    }

    private FrameworkElement ExpandedSketch(List<Action> refresh)
    {
        var host = new Border { CornerRadius = new CornerRadius(8), Background = UI.Brush(Inset), Padding = new Thickness(8, 8, 8, 8 - SketchGap), Margin = new Thickness(0, 8, 0, 12) };
        string built = "";
        Button? restore = null;
        void Restorable() { if (restore is null) return; bool moved = !ExpandedMonitor.IsDefaultOrder(S.ExpandedReadings); restore.IsEnabled = moved; restore.Opacity = moved ? 1 : .4; }
        restore = ActionButton(Loc.S("settingsmonitorexpanded.restore_the_default_order"), () => { Change(s => s.ExpandedReadings = ExpandedMonitor.InDefaultOrder(s.ExpandedReadings)); Build(); Restorable(); });
        restore.Style = (Style)FindResource("SettingsLink"); restore.VerticalAlignment = VerticalAlignment.Center;
        refresh.Add(Restorable);
        void Build()
        {
            var readings = ExpandedMonitor.Normalize(S.ExpandedReadings);
            var blocks = ExpandedMonitor.BlocksIn(readings).Where(block => block[0] != ExpandedItem.Processes && BlockName(block, readings).Length > 0).ToList();
            string NameOf(IReadOnlyList<ExpandedItem> block) => BlockName(block, readings);
            bool processes = ExpandedOf(S, ExpandedItem.Processes).Visible;
            string Key(IEnumerable<IReadOnlyList<ExpandedItem>> list) =>
                string.Join("|", list.Select(NameOf)) + $"|{processes}|{Loc.Language}";
            string key = Key(blocks);
            if (key == built) return;
            built = key;
            var grid = new Grid();
            if (blocks.Count == 0 && !processes)
            {
                var none = TextLine(Loc.S("settingsmonitorexpanded.nothing_is_chosen_the_expanded_page"), 12, TextTertiary);
                none.HorizontalAlignment = HorizontalAlignment.Center; none.VerticalAlignment = VerticalAlignment.Center;
                grid.Height = 64; grid.Margin = new Thickness(0, 0, 0, SketchGap); grid.Children.Add(none);
                host.Child = grid;
                return;
            }
            var stack = new StackPanel();
            void Swap(ExpandedItem item) { Change(s => s.ExpandedReadings = ExpandedMonitor.Swap(s.ExpandedReadings, item)); Build(); Restorable(); }
            foreach (var block in blocks)
            {
                var grip = new SketchGrip();
                var inside = block[0] == ExpandedItem.Memory && NameOf(block).Contains('+') ? MetricsInside(readings, Swap, grip) : null;
                stack.Children.Add(SketchBlock(block, NameOf(block), inside, grip, stack, order =>
                {
                    built = Key(order.Select(ExpandedMonitor.BlockOf));
                    Change(s => s.ExpandedReadings = ExpandedMonitor.Arrange(s.ExpandedReadings, order));
                    Restorable();
                }));
            }
            if (blocks.Count > 0) { grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.Children.Add(stack); }
            if (processes)
            {
                var list = new Grid { Margin = new Thickness(blocks.Count > 0 ? 8 : 0, 0, 0, SketchGap), ToolTip = ExpandedHelp(ExpandedItem.Processes) };
                if (blocks.Count == 0) list.Height = 64;
                var outline = new Rectangle { RadiusX = 6, RadiusY = 6, StrokeThickness = 1, StrokeDashArray = [4, 3], Stroke = UI.Brush(TextTertiary) };
                var name = TextLine(ExpandedName(ExpandedItem.Processes), 12.5, TextSecondary);
                name.HorizontalAlignment = HorizontalAlignment.Center; name.VerticalAlignment = VerticalAlignment.Center;
                list.Children.Add(outline); list.Children.Add(name);
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = blocks.Count > 0 ? new GridLength(Loc.IsEnglish ? 140 : 120) : new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(list, grid.ColumnDefinitions.Count - 1); grid.Children.Add(list);
            }
            host.Child = grid;
        }
        refresh.Add(Build);

        var title = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        title.ColumnDefinitions.Add(new ColumnDefinition()); title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        title.Children.Add(SettingLabel(Loc.S("settingsmonitorexpanded.order_on_the_page"), null));
        Grid.SetColumn(restore, 1); title.Children.Add(restore);
        var panel = new StackPanel();
        panel.Children.Add(title); panel.Children.Add(host);
        return KeepPreview(panel);
    }

    private sealed class SketchGrip { public Action<MouseEventArgs, Action?>? Start; }

    private Border SketchBlock(IReadOnlyList<ExpandedItem> block, string name, FrameworkElement? inside, SketchGrip? grip, StackPanel stack, Action<List<ExpandedItem>> moved)
    {
        var label = new BrowserLabel { Text = name, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "SettingsAccentText");
        var view = new GripHandle
        {
            Height = inside is null ? BlockHeight(block) : double.NaN, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(inside is null ? 0 : 5),
            Margin = new Thickness(0, 0, 0, SketchGap), Child = inside ?? label, Tag = block[0], Cursor = Cursors.SizeAll, Focusable = true,
            FocusVisualStyle = (Style)FindResource("SettingsFocus"), RenderTransform = new TranslateTransform()
        };
        view.SetResourceReference(Border.BackgroundProperty, "SettingsAccentTint");
        view.SetResourceReference(Border.BorderBrushProperty, "SettingsAccentText");
        AutomationProperties.SetName(view, Loc.S("settingsmonitorexpanded.drag_or_press_alt_up_down", name));
        List<ExpandedItem> Order() => [.. stack.Children.OfType<Border>().Select(child => (ExpandedItem)child.Tag)];

        Border[] blocks = []; double[] tops = [], heights = [];
        Action? pending = null;
        int from = -1, target = -1; double grab = 0;
        void Measure()
        {
            blocks = [.. stack.Children.OfType<Border>()];
            heights = [.. blocks.Select(child => child.ActualHeight)];
            tops = new double[blocks.Length];
            for (int i = 1; i < blocks.Length; i++) tops[i] = tops[i - 1] + heights[i - 1] + SketchGap;
        }
        void Arrange(int to)
        {
            var others = blocks.Where((_, i) => i != from).ToList();
            others.Insert(to, blocks[from]);
            double y = 0;
            foreach (var other in others)
            {
                int i = Array.IndexOf(blocks, other);
                if (i != from) AnimateRow(other, y - tops[i]);
                y += heights[i] + SketchGap;
            }
        }
        void End(bool commit)
        {
            if (from < 0) return;
            int start = from, end = target; from = -1;
            var after = pending; pending = null;
            if (view.IsMouseCaptured) view.ReleaseMouseCapture();
            if (commit && end != start)
            {
                double shown = tops[start] + RowTransform(view).Y;
                var others = blocks.Where((_, i) => i != start).ToList();
                stack.Children.Remove(view); stack.Children.Insert(end, view);
                double settled = others.Take(end).Sum(other => heights[Array.IndexOf(blocks, other)] + SketchGap);
                foreach (var other in others) SetRowOffset(other, 0);
                SetRowOffset(view, shown - settled);
                moved(Order());
                AnimateRow(view, 0, () => { Panel.SetZIndex(view, 0); after?.Invoke(); });
                return;
            }
            foreach (var other in blocks) AnimateRow(other, 0);
            Panel.SetZIndex(view, 0);
            after?.Invoke();
        }
        double press = 0;
        view.PreviewMouseLeftButtonDown += (_, e) => press = e.GetPosition(stack).Y;
        void Begin(MouseEventArgs e)
        {
            Measure();
            from = target = Array.IndexOf(blocks, view);
            if (from < 0 || blocks.Length < 2) { from = -1; return; }
            grab = press - tops[from] - RowTransform(view).Y;
            view.Focus(); Panel.SetZIndex(view, 2);
            if (!view.CaptureMouse()) { from = -1; Panel.SetZIndex(view, 0); }
        }
        if (grip is not null) grip.Start = (e, change) => { Begin(e); if (from >= 0) pending = change; else change?.Invoke(); Follow(e); };
        view.MouseLeftButtonDown += (_, e) => { Begin(e); e.Handled = true; };
        void Follow(MouseEventArgs e)
        {
            if (from < 0 || !view.IsMouseCaptured) return;
            double top = Math.Clamp(e.GetPosition(stack).Y - grab, 0, tops[^1] + heights[^1] - heights[from]);
            SetRowOffset(view, top - tops[from]);
            int to = Enumerable.Range(0, blocks.Length).Count(i => i < from ? top >= tops[i] + heights[i] / 2 : i > from && top + heights[from] > tops[i] + heights[i] / 2);
            if (to != target) { target = to; Arrange(to); }
        }
        view.MouseMove += (_, e) => Follow(e);
        view.MouseLeftButtonUp += (_, e) => { if (from >= 0) { End(true); e.Handled = true; } };
        view.LostMouseCapture += (_, e) => { if (e.OriginalSource == view) End(false); };
        view.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System || e.SystemKey is not (Key.Up or Key.Down)) return;
            e.Handled = true;
            int at = stack.Children.IndexOf(view), to = at + (e.SystemKey == Key.Up ? -1 : 1);
            if (to < 0 || to >= stack.Children.Count) return;
            stack.Children.Remove(view); stack.Children.Insert(to, view);
            view.Focus();
            moved(Order());
        };
        return view;
    }
}
