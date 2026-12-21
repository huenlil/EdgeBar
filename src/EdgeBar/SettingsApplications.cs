using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private Border AppNameField(AppEntry? entry)
    {
        var input = new TextBox { Style = (Style)FindResource("SettingsNumber"), TextAlignment = TextAlignment.Left,
            FontSize = 12.5, MaxLength = 64, VerticalAlignment = VerticalAlignment.Center, IsEnabled = entry is not null };
        AutomationProperties.SetAutomationId(input, "display-name-" + entry?.InstanceId.ToString("N"));
        string help = Loc.S("settingsapplications.the_name_shown_on_the_panel");
        AutomationProperties.SetHelpText(input, help);
        var field = new Border { Child = input, Height = 34, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Background = UI.Brush(_palette.Input),
            BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1) };
        bool showingDefault = false;
        void Refresh()
        {
            var current = entry is null ? null : S.Entry(entry.InstanceId);
            showingDefault = !input.IsKeyboardFocused && string.IsNullOrWhiteSpace(current?.DisplayName);
            input.Text = input.IsKeyboardFocused ? current?.DisplayName ?? "" : current?.Name ?? "";
            input.Foreground = UI.Brush(showingDefault ? TextTertiary : TextPrimary);
            AutomationProperties.SetName(input, Loc.S("settingsapplications.display_name") + (current?.Name ?? Loc.S("settingsapplications.unconfigured_app")));
        }
        void Commit()
        {
            if (entry is not null && S.Entry(entry.InstanceId) is { } current)
            {
                var value = showingDefault ? "" : input.Text.Trim();
                if (value != current.DisplayName) Change(s => s.Entry(entry.InstanceId)!.DisplayName = value);
            }
            Refresh();
        }
        FieldFocus(field, input, () => UI.Brush(_palette.InputBorder));
        input.GotKeyboardFocus += (_, _) => Refresh();
        input.LostKeyboardFocus += (_, _) => Commit();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Refresh(); e.Handled = true; }
        };
        field.MouseLeftButtonDown += (_, e) => { input.Focus(); e.Handled = true; };
        Refresh();
        return field;
    }

    private const double AppRowHeight = 69;
    private AppDrag? _appDrag;
    private readonly Dictionary<Border, long> _appRowMotionVersions = [];
    private long _appRowMotionVersion;
    private sealed class AppDrag(Panel list, double height, Action<Panel> reordered, Border[] rows, Border row, Border handle, double grabOffset)
    {
        public Panel List { get; } = list;
        public double Height { get; } = height;
        public Action<Panel> Reordered { get; } = reordered;
        public Border[] Rows { get; } = rows;
        public Border Row { get; } = row;
        public Border Handle { get; } = handle;
        public double GrabOffset { get; } = grabOffset;
        public int From { get; } = Array.IndexOf(rows, row);
        public int Target { get; set; } = Array.IndexOf(rows, row);
    }

    private static TranslateTransform RowTransform(Border row) => (TranslateTransform)row.RenderTransform;
    private void SetRowOffset(Border row, double offset)
    {
        _appRowMotionVersions[row] = ++_appRowMotionVersion;
        var transform = RowTransform(row);
        transform.BeginAnimation(TranslateTransform.YProperty, null);
        transform.Y = offset;
    }

    private void AnimateRow(Border row, double target, Action? completed = null, bool animate = true)
    {
        var transform = RowTransform(row);
        double start = transform.Y;
        if (!animate || !Soft.Enabled || Math.Abs(start - target) < .1)
        {
            SetRowOffset(row, target);
            completed?.Invoke();
            return;
        }
        SetRowOffset(row, start);
        long version = _appRowMotionVersions[row];
        var motion = new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(Soft.Choose))
        {
            EasingFunction = Soft.Out
        };
        motion.Completed += (_, _) =>
        {
            if (_appRowMotionVersions.GetValueOrDefault(row) != version) return;
            SetRowOffset(row, target); completed?.Invoke();
        };
        transform.BeginAnimation(TranslateTransform.YProperty, motion);
    }

    private static void ResetDragAppearance(Border row)
    {
        row.Background = Brushes.Transparent;
        Panel.SetZIndex(row, 0);
    }

    private void AttachDrag(Border handle, string name) => AttachDrag(handle, name, () => _appRows, AppRowHeight, rows =>
    {
        var order = rows.Children.OfType<Border>().Where(b => b.Tag is AppEntry).Select(b => ((AppEntry)b.Tag).InstanceId).ToArray();
        Change(s => s.Apps = order.Select(id => s.Entry(id)!).ToList());
    }, CollapseSourceRows);

    private sealed class GripHandle : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Thumb, () => AutomationProperties.GetName(this));
    }

    private void AttachDrag(Border handle, string name, Func<Panel?> list, double height, Action<Panel> reordered, Action? starting = null)
    {
        AutomationProperties.SetName(handle, Loc.S("settingsapplications.drag_or_press_alt_up_down", name));
        handle.Focusable = true; KeyboardNavigation.SetIsTabStop(handle, false); handle.FocusVisualStyle = null;
        Border? RowForHandle(Panel rows) => rows.Children.OfType<Border>().FirstOrDefault(row => row.Tag is not null && row.IsAncestorOf(handle));
        void Move(int delta)
        {
            if (_appDrag is not null || list() is not { } rows || RowForHandle(rows) is not { } row) return;
            var items = rows.Children.OfType<Border>().Where(b => b.Tag is not null).ToArray();
            int from = Array.IndexOf(items, row), to = from + delta;
            if (from < 0) return;
            if (to < 0 || to >= items.Length) { Announce(to < 0 ? Loc.S("settingsapplications.already_first") : Loc.S("settingsapplications.already_last")); return; }
            starting?.Invoke();
            RowFocus.Keep(row, handle);
            var other = items[to];
            rows.Children.Remove(row);
            rows.Children.Insert(rows.Children.IndexOf(other) + (delta > 0 ? 1 : 0), row);
            UpdateDividers(rows);
            SetRowOffset(row, -delta * height); AnimateRow(row, 0);
            SetRowOffset(other, delta * height); AnimateRow(other, 0);
            reordered(rows);
            Announce(Loc.S("settingsapplications.moved_to_position_of", to + 1, items.Length));
        }
        void Announce(string text)
        {
            if (Keyboard.FocusedElement is not UIElement focused) focused = handle;
            (UIElementAutomationPeer.FromElement(focused) ?? UIElementAutomationPeer.CreatePeerForElement(focused))?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, text, "EdgeBar.Reorder");
        }
        bool listening = false;
        handle.Loaded += (_, _) =>
        {
            if (listening || handle.Parent is not Grid line) return;
            listening = true;
            line.PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System || e.SystemKey is not (Key.Up or Key.Down)) return;
                Move(e.SystemKey == Key.Up ? -1 : 1); e.Handled = true;
            };
        };
        handle.MouseLeftButtonDown += (_, e) =>
        {
            if (list() is not { } rows || RowForHandle(rows) is not { } row) return;
            handle.Focus();
            StartAppDrag(rows, height, reordered, starting, row, handle, e.GetPosition(rows).Y);
            e.Handled = true;
        };
        handle.MouseMove += (_, e) =>
        {
            if (_appDrag?.Handle != handle || !handle.IsMouseCaptured) return;
            UpdateAppDrag(e.GetPosition(_appDrag.List).Y);
        };
        handle.MouseLeftButtonUp += (_, e) =>
        {
            if (_appDrag?.Handle != handle) return;
            EndAppDrag(true); e.Handled = true;
        };
        handle.LostMouseCapture += (_, _) => { if (_appDrag?.Handle == handle) EndAppDrag(false); };
    }

    private void StartAppDrag(Panel list, double height, Action<Panel> reordered, Action? starting, Border row, Border handle, double pointerY)
    {
        EndAppDrag(false, false);
        starting?.Invoke();
        var rows = list.Children.OfType<Border>().Where(b => b.Tag is not null).ToArray();
        foreach (var item in rows) ResetDragAppearance(item);
        int from = Array.IndexOf(rows, row);
        if (from < 0) return;
        _appDrag = new AppDrag(list, height, reordered, rows, row, handle, pointerY - from * height - RowTransform(row).Y);
        SetRowOffset(row, RowTransform(row).Y);
        row.Background = UI.Brush(Inset); row.CornerRadius = new CornerRadius(6); Panel.SetZIndex(row, 2);
        if (!handle.CaptureMouse()) EndAppDrag(false, false);
    }

    internal void UpdateAppDrag(double pointerY)
    {
        if (_appDrag is not { } drag) return;
        double top = Math.Clamp(pointerY - drag.GrabOffset, 0, (drag.Rows.Length - 1) * drag.Height);
        SetRowOffset(drag.Row, top - drag.From * drag.Height);
        int target = Math.Clamp((int)Math.Floor(top / drag.Height + .5), 0, drag.Rows.Length - 1);
        if (target == drag.Target) return;
        drag.Target = target;
        for (int i = 0; i < drag.Rows.Length; i++)
        {
            if (i == drag.From) continue;
            int slot = i;
            if (i > drag.From && i <= target) slot--;
            else if (i < drag.From && i >= target) slot++;
            AnimateRow(drag.Rows[i], (slot - i) * drag.Height);
        }
    }

    internal void EndAppDrag(bool commit, bool animate = true)
    {
        if (_appDrag is not { } drag) return;
        _appDrag = null;
        if (drag.Handle.IsMouseCaptured) drag.Handle.ReleaseMouseCapture();
        var list = drag.List;
        var positions = drag.Rows.Select((row, i) => (row, y: i * drag.Height + RowTransform(row).Y)).ToArray();
        bool changed = commit && drag.From != drag.Target;
        if (changed)
        {
            list.Children.Remove(drag.Row);
            list.Children.Insert(drag.Target, drag.Row);
            UpdateDividers(list);
        }
        foreach (var (row, y) in positions)
        {
            SetRowOffset(row, y - list.Children.IndexOf(row) * drag.Height);
            AnimateRow(row, 0, () => { if (_appDrag?.Row != row) ResetDragAppearance(row); }, animate);
        }
        if (changed) drag.Reordered(list);
    }
}
