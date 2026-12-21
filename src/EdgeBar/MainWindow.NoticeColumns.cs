using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private double? _listShareDrag;
    private double _listShareGrab;
    private bool _listShareWatching;
    private (Border Grip, Action<bool> Show)? _listDivider;

    private double ListShare => _listShareDrag ?? Settings.NoticeListShare;

    private double NoticeListWidth(double total) => Math.Max(ListMinimum, Math.Min(total - FocusMinimum, total * ListShare / 100));

    private void AddNoticeColumns()
    {
        NoticesContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - ListShare, GridUnitType.Star), MinWidth = FocusMinimum });
        NoticesContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ListShare, GridUnitType.Star), MinWidth = ListMinimum });
    }

    private const double ListPadding = 14;

    private Border NoticeListDivider()
    {
        var line = new Border { Width = 2, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(DividerGrip / 2, 0, 0, 0), IsHitTestVisible = false };
        var grip = new Border
        {
            Width = DividerGrip, Margin = new Thickness(-(ListPadding + 1 + DividerGrip / 2), 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent, Cursor = Cursors.SizeWE, Child = line
        };
        AutomationProperties.SetName(grip, Loc.S("common.column_widths"));
        void Show(bool lit) => line.Background = _listShareDrag is not null ? UI.Brush(Look.Hex("accent")) : lit ? UI.Brush(Look.Hex("track")) : null;
        _listDivider = (grip, Show);
        grip.MouseEnter += (_, _) => Show(true);
        grip.MouseLeave += (_, _) => { if (_listShareDrag is null) Show(false); };
        grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2) { _listShareDrag = null; SaveListShare(NoticeColumns.DefaultShare); return; }
            WatchListShareDrag();
            _listShareGrab = e.GetPosition(grip).X - DividerGrip / 2;
            _listShareDrag = Settings.NoticeListShare;
            Show(true);
            NoticesContent.CaptureMouse();
        };
        return grip;
    }

    private void WatchListShareDrag()
    {
        if (_listShareWatching) return;
        _listShareWatching = true;
        NoticesContent.MouseMove += (_, e) =>
        {
            if (_listShareDrag is null || !NoticesContent.IsMouseCaptured) return;
            e.Handled = true;
            double total = NoticesContent.ActualWidth;
            if (total <= 0 || NoticesContent.ColumnDefinitions.Count != 2) return;
            double list = total - (e.GetPosition(NoticesContent).X - _listShareGrab);
            list = Math.Clamp(list, ListMinimum, Math.Max(ListMinimum, total - FocusMinimum));
            double share = NoticeColumns.Clamp(list / total * 100);
            if (Math.Abs(share - _listShareDrag.Value) < .05) return;
            _listShareDrag = share;
            NoticesContent.ColumnDefinitions[0].Width = new GridLength(100 - share, GridUnitType.Star);
            NoticesContent.ColumnDefinitions[1].Width = new GridLength(share, GridUnitType.Star);
        };
        NoticesContent.MouseLeftButtonUp += (_, e) =>
        {
            if (_listShareDrag is null) return;
            e.Handled = true;
            NoticesContent.ReleaseMouseCapture();
        };
        NoticesContent.LostMouseCapture += (_, _) =>
        {
            if (_listShareDrag is not { } share) return;
            _listShareDrag = null;
            if (_listDivider is { } divider) divider.Show(divider.Grip.IsMouseOver);
            SaveListShare(share);
            if (_expanded && !_pointerInside && !ShelfHolds) PointerChanged(false);
        };
    }

    private void SaveListShare(double share)
    {
        share = NoticeColumns.Clamp(share);
        if (Math.Abs(share - Settings.NoticeListShare) < .05)
        {
            if (NoticesContent.ColumnDefinitions.Count == 2)
            {
                NoticesContent.ColumnDefinitions[0].Width = new GridLength(100 - share, GridUnitType.Star);
                NoticesContent.ColumnDefinitions[1].Width = new GridLength(share, GridUnitType.Star);
            }
            return;
        }
        _noticeResizeSaved = _noticeForm is null && _searchTerms.Count == 0;
        try { _app.UpdateSettingsFor(Profile, SettingsWith(s => s.NoticeListShare = share)); }
        finally { _noticeResizeSaved = false; }
    }
}
