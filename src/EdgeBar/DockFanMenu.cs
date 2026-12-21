using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Native;

namespace EdgeBar;

internal sealed class DockFanMenu : Window
{
    private const double PillMaxWidth = 236;
    private const double IconGap = 10;
    private const double CanvasPad = 42;

    private readonly double _iconSize;
    private readonly double _rowWidth;
    private readonly bool _animate;
    private readonly bool _curveLeft;
    private readonly double _openStartX;
    private readonly double _openStartY;

    private readonly IReadOnlyList<DockItem> _allItems;
    private readonly PanelLook _look;
    private readonly Action<DockItem, bool?> _onLaunch;
    private readonly Action<DockItem, int> _onInspect;
    private readonly Action _onManage;
    private readonly List<FanRow> _rows = [];
    private readonly IntPtr _previousForeground;

    private int _selectedIndex = -1;
    private bool _closed;
    private bool _launchedOrManaged;

    private sealed class FanRow
    {
        public required Grid Root { get; init; }
        public required Border Pill { get; init; }
        public required TranslateTransform PillShift { get; init; }
        public required ScaleTransform PillScale { get; init; }
        public required FrameworkElement IconHost { get; init; }
        public required TranslateTransform Translate { get; init; }
        public required RotateTransform Rotate { get; init; }
        public required ScaleTransform Scale { get; init; }
        public required double TargetX { get; init; }
        public required double TargetY { get; init; }
        public required double TargetAngle { get; init; }
        public DockItem? Item { get; init; }
        public int ItemIndex { get; init; } = -1;
        public bool IsTip { get; init; }
    }

    public DockFanMenu(
        IReadOnlyList<DockItem> items,
        Rect anchorScreenDip,
        Rect currentViewDip,
        Rect workAreaDip,
        PanelLook look,
        bool animate,
        Action<DockItem, bool?> onLaunch,
        Action<DockItem, int> onInspect,
        Action onManage,
        DockViewMode viewMode = DockViewMode.Grid)
    {
        var spec = DockItems.ViewSpec(viewMode);
        _iconSize = spec.FanIconSize;
        _rowWidth = PillMaxWidth + IconGap + _iconSize;
        _animate = animate;
        _allItems = items;
        _look = look;
        _onLaunch = onLaunch;
        _onInspect = onInspect;
        _onManage = onManage;
        _previousForeground = GetForegroundWindow();

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = true;
        SizeToContent = SizeToContent.Manual;
        PanelLook.Set(this, look);
        TextClarity.SetClearType(this, false);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

        int directCount = Math.Min(items.Count, DockFanLayout.MaxDirectItems);
        int slotCount = directCount + 1;

        double anchorCenterX = anchorScreenDip.Left + anchorScreenDip.Width / 2;
        double estimatedHeight = slotCount * spec.FanStep + _iconSize + CanvasPad * 2;
        bool openDownward = DockFanLayout.ShouldOpenDownward(currentViewDip.Top, currentViewDip.Bottom, workAreaDip.Top, workAreaDip.Bottom, estimatedHeight);
        bool curveLeft = DockFanLayout.ShouldCurveLeft(anchorCenterX, workAreaDip.Left, workAreaDip.Width);
        _curveLeft = curveLeft;

        var slots = DockFanLayout.Arrange(slotCount, openDownward, curveLeft, step: spec.FanStep);
        double minDx = slots.Min(s => s.OffsetX);
        double minDy = slots.Min(s => s.OffsetY);

        double originIconX = (curveLeft ? PillMaxWidth + IconGap - minDx : -minDx) + CanvasPad;
        double originIconY = -minDy + CanvasPad;

        double maxRowRight = slots.Max(s =>
            curveLeft
                ? originIconX + s.OffsetX + _iconSize
                : originIconX + s.OffsetX + _rowWidth);
        double maxRowBottom = slots.Max(s => originIconY + s.OffsetY + _iconSize);

        double canvasWidth = Math.Ceiling(maxRowRight + CanvasPad);
        double canvasHeight = Math.Ceiling(maxRowBottom + CanvasPad);
        Width = canvasWidth;
        Height = canvasHeight;

        double slot0IconCenterX = originIconX + slots[0].OffsetX + _iconSize / 2;
        double slot0TopY = originIconY + slots[0].OffsetY;
        var (winLeft, winTop) = DockFanLayout.PlaceWindow(
            new DipRect(anchorScreenDip.Left, anchorScreenDip.Top, anchorScreenDip.Width, anchorScreenDip.Height),
            new DipRect(currentViewDip.Left, currentViewDip.Top, currentViewDip.Width, currentViewDip.Height),
            new DipRect(workAreaDip.Left, workAreaDip.Top, workAreaDip.Width, workAreaDip.Height),
            canvasWidth,
            canvasHeight,
            slot0IconCenterX,
            slot0TopY,
            _iconSize,
            openDownward,
            gap: 6);
        Left = winLeft;
        Top = winTop;

        var canvas = new Canvas
        {
            Width = canvasWidth,
            Height = canvasHeight,
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            Focusable = true,
            FocusVisualStyle = null
        };
        canvas.MouseLeftButtonDown += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, canvas))
            {
                e.Handled = true;
                CloseSafe();
            }
        };
        canvas.MouseLeave += (_, _) => SetSelected(-1);

        double startRowX = curveLeft ? originIconX - (_rowWidth - _iconSize) : originIconX;
        double startRowY = originIconY;
        _openStartX = startRowX;
        _openStartY = openDownward ? slot0TopY - 26 : slot0TopY + 26;
        var originPivot = new Point(curveLeft ? (_rowWidth - _iconSize / 2) / _rowWidth : (_iconSize / 2) / _rowWidth, 0.5);

        for (int i = 0; i < directCount; i++)
        {
            var slot = slots[i];
            var item = items[i];
            double targetX = startRowX + slot.OffsetX;
            double targetY = startRowY + slot.OffsetY;
            var row = CreateItemRow(item, i, items, curveLeft, originPivot, targetX, targetY, slot.AngleDegrees);
            _rows.Add(row);
        }

        var tipSlot = slots[^1];
        var tipRow = CreateTipRow(
            items.Count,
            curveLeft,
            originPivot,
            startRowX + tipSlot.OffsetX,
            startRowY + tipSlot.OffsetY,
            tipSlot.AngleDegrees);
        _rows.Add(tipRow);

        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            Panel.SetZIndex(row.Root, _rows.Count - i);
            if (animate)
            {
                row.Translate.X = _openStartX;
                row.Translate.Y = _openStartY;
                row.Rotate.Angle = 0;
                row.Scale.ScaleX = 0.68;
                row.Scale.ScaleY = 0.68;
                row.Root.Opacity = 0;
            }
            else
            {
                row.Translate.X = row.TargetX;
                row.Translate.Y = row.TargetY;
                row.Rotate.Angle = row.TargetAngle;
            }
            canvas.Children.Add(row.Root);
        }

        Content = canvas;

        Loaded += (_, _) =>
        {
            Activate();
            Keyboard.Focus(canvas);
            if (animate) PlayFanOpenAnimation();
        };
        PreviewKeyDown += OnMenuPreviewKeyDown;
        Deactivated += (_, _) => CloseSafe();
    }

    private FanRow CreateItemRow(
        DockItem item,
        int index,
        IReadOnlyList<DockItem> allItems,
        bool curveLeft,
        Point pivot,
        double targetX,
        double targetY,
        double targetAngle)
    {
        DockIcons.Prepare(item);
        string hotkey = DockItems.EffectiveHotkey(allItems, index);

        var rowGrid = BuildRowGrid(curveLeft, pivot, out var translate, out var rotate, out var scale);

        var pillContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (hotkey.Length > 0)
        {
            var keyBadge = new Border
            {
                MinWidth = 17,
                Height = 16,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(0, 0, 6, 0),
                CornerRadius = new CornerRadius(_look.Corner(4)),
                Background = UI.Brush(_look.FillSelected),
                BorderBrush = UI.Brush(_look.Outline),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new BrowserLabel
                {
                    Text = hotkey,
                    FontFamily = (FontFamily)Application.Current.FindResource("FontLabel"),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UI.Brush(_look.Primary),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            pillContent.Children.Add(keyBadge);
        }

        var nameText = new BrowserLabel
        {
            Text = item.Name,
            FontFamily = (FontFamily)Application.Current.FindResource("FontPanel"),
            FontSize = 12,
            Foreground = UI.Brush(_look.Primary),
            MaxWidth = hotkey.Length > 0 ? 186 : 210,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        pillContent.Children.Add(nameText);

        var pill = CreatePill(pillContent, curveLeft, new Thickness(8, 4, 10, 4), out var pillShift, out var pillScale);

        var iconContainer = new Grid
        {
            Width = _iconSize,
            Height = _iconSize,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1)
        };
        var iconCard = new Border
        {
            Width = _iconSize,
            Height = _iconSize,
            CornerRadius = new CornerRadius(_look.Corner(Math.Round(_iconSize * 0.25))),
            Background = UI.Brush(_look.Glass("popup")),
            BorderBrush = UI.Brush(_look.Hex("popupBorder")),
            BorderThickness = new Thickness(1),
            ClipToBounds = true
        };

        if (DockIcons.For(item) is { } iconSource)
        {
            bool customImage = DockIcons.IsImageFile(item.IconPath);
            double innerSize = customImage ? _iconSize - 4 : Math.Round(_iconSize * 0.78);
            var img = new Image
            {
                Source = iconSource,
                Width = innerSize,
                Height = innerSize,
                Stretch = customImage ? Stretch.UniformToFill : Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconCard.Child = customImage
                ? new Border { CornerRadius = new CornerRadius(_look.Corner(7)), ClipToBounds = true, Child = img }
                : img;
        }
        else
        {
            iconCard.Child = new Viewbox
            {
                Width = 20,
                Height = 20,
                Child = new Canvas
                {
                    Width = 24,
                    Height = 24,
                    Children =
                    {
                        new Path
                        {
                            Data = Geometry.Parse("M 4,4 H 10 V 10 H 4 Z M 14,4 H 20 V 10 H 14 Z M 4,14 H 10 V 20 H 4 Z M 14,14 H 20 V 20 H 14 Z"),
                            Stroke = UI.Brush(_look.Secondary),
                            StrokeThickness = 1.65,
                            StrokeLineJoin = PenLineJoin.Round
                        }
                    }
                }
            };
        }
        iconContainer.Children.Add(iconCard);

        if (item.RunAsAdmin)
        {
            var shield = CreateShield(13, UI.Brush(_look.Accent));
            shield.HorizontalAlignment = HorizontalAlignment.Right;
            shield.VerticalAlignment = VerticalAlignment.Bottom;
            shield.Margin = new Thickness(0, 0, -2, -2);
            iconContainer.Children.Add(shield);
        }

        PlaceRowColumns(rowGrid, pill, iconContainer, curveLeft);

        var row = new FanRow
        {
            Root = rowGrid,
            Pill = pill,
            PillShift = pillShift,
            PillScale = pillScale,
            IconHost = iconContainer,
            Translate = translate,
            Rotate = rotate,
            Scale = scale,
            TargetX = targetX,
            TargetY = targetY,
            TargetAngle = targetAngle,
            Item = item,
            ItemIndex = index
        };

        AutomationProperties.SetName(rowGrid, hotkey.Length > 0 ? $"[{hotkey}] {item.Name}" : item.Name);
        int rowIndex = _rows.Count;
        rowGrid.MouseEnter += (_, _) => SetSelected(rowIndex);
        rowGrid.MouseLeave += (_, _) => { if (_selectedIndex == rowIndex) SetSelected(-1); };
        rowGrid.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            bool forceAdmin = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            _launchedOrManaged = true;
            CloseSafe();
            _onLaunch(item, forceAdmin ? true : null);
        };
        rowGrid.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            _launchedOrManaged = true;
            CloseSafe();
            _onInspect(item, index);
        };
        return row;
    }

    private FanRow CreateTipRow(
        int totalCount,
        bool curveLeft,
        Point pivot,
        double targetX,
        double targetY,
        double targetAngle)
    {
        var rowGrid = BuildRowGrid(curveLeft, pivot, out var translate, out var rotate, out var scale);

        string tipText = totalCount > DockFanLayout.MaxDirectItems
            ? Loc.S("dockfanmenu.view_all_items", totalCount)
            : Loc.S("dockfanmenu.manage_dock");

        var pillContent = new BrowserLabel
        {
            Text = tipText,
            FontFamily = (FontFamily)Application.Current.FindResource("FontPanel"),
            FontSize = 11.5,
            Foreground = UI.Brush(_look.Secondary),
            VerticalAlignment = VerticalAlignment.Center
        };
        var pill = CreatePill(pillContent, curveLeft, new Thickness(10, 4, 10, 4), out var pillShift, out var pillScale);

        var iconContainer = new Border
        {
            Width = _iconSize,
            Height = _iconSize,
            CornerRadius = new CornerRadius(_iconSize / 2),
            Background = UI.Brush(_look.Glass("popup")),
            BorderBrush = UI.Brush(_look.Hex("popupBorder")),
            BorderThickness = new Thickness(1),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1),
            Child = new Viewbox
            {
                Width = Math.Round(_iconSize * 0.44),
                Height = Math.Round(_iconSize * 0.44),
                Child = new Canvas
                {
                    Width = 24,
                    Height = 24,
                    Children =
                    {
                        new Path
                        {
                            Data = Geometry.Parse("M 7,17 L 17,7 M 9,7 H 17 V 15"),
                            Stroke = UI.Brush(_look.Primary),
                            StrokeThickness = 2,
                            StrokeStartLineCap = PenLineCap.Round,
                            StrokeEndLineCap = PenLineCap.Round,
                            StrokeLineJoin = PenLineJoin.Round
                        }
                    }
                }
            }
        };

        PlaceRowColumns(rowGrid, pill, iconContainer, curveLeft);

        var row = new FanRow
        {
            Root = rowGrid,
            Pill = pill,
            PillShift = pillShift,
            PillScale = pillScale,
            IconHost = iconContainer,
            Translate = translate,
            Rotate = rotate,
            Scale = scale,
            TargetX = targetX,
            TargetY = targetY,
            TargetAngle = targetAngle,
            IsTip = true
        };

        AutomationProperties.SetName(rowGrid, tipText);
        int rowIndex = _rows.Count;
        rowGrid.MouseEnter += (_, _) => SetSelected(rowIndex);
        rowGrid.MouseLeave += (_, _) => { if (_selectedIndex == rowIndex) SetSelected(-1); };
        rowGrid.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _launchedOrManaged = true;
            CloseSafe();
            _onManage();
        };
        return row;
    }

    private Grid BuildRowGrid(
        bool curveLeft,
        Point pivot,
        out TranslateTransform translate,
        out RotateTransform rotate,
        out ScaleTransform scale)
    {
        scale = new ScaleTransform(1, 1);
        rotate = new RotateTransform(0);
        translate = new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(rotate);
        group.Children.Add(translate);

        var rowGrid = new Grid
        {
            Width = _rowWidth,
            Height = _iconSize,
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            RenderTransformOrigin = pivot,
            RenderTransform = group
        };
        if (curveLeft)
        {
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PillMaxWidth) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconGap) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_iconSize) });
        }
        else
        {
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_iconSize) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconGap) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PillMaxWidth) });
        }
        return rowGrid;
    }

    private static void PlaceRowColumns(Grid rowGrid, Border pill, FrameworkElement icon, bool curveLeft)
    {
        Grid.SetColumn(pill, curveLeft ? 0 : 2);
        Grid.SetColumn(icon, curveLeft ? 2 : 0);
        rowGrid.Children.Add(pill);
        rowGrid.Children.Add(icon);
    }

    private Border CreatePill(UIElement content, bool curveLeft, Thickness padding, out TranslateTransform shift, out ScaleTransform scale)
    {
        scale = new ScaleTransform(1, 1);
        shift = new TranslateTransform(0, 0);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(shift);
        return new Border
        {
            Background = UI.Brush(_look.Glass("popup")),
            BorderBrush = UI.Brush(_look.Hex("popupBorder")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(_look.Corner(12)),
            Padding = padding,
            HorizontalAlignment = curveLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(curveLeft ? 1.0 : 0.0, 0.5),
            RenderTransform = group,
            Child = content
        };
    }

    private void PlayFanOpenAnimation()
    {
        var spring = new BackEase { Amplitude = 0.28, EasingMode = EasingMode.EaseOut };
        var fadeEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var begin = TimeSpan.FromMilliseconds(i * 16);
            var dur = TimeSpan.FromMilliseconds(220 + i * 10);

            row.Translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_openStartX, row.TargetX, dur) { BeginTime = begin, EasingFunction = spring });
            row.Translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_openStartY, row.TargetY, dur) { BeginTime = begin, EasingFunction = spring });
            row.Rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, row.TargetAngle, dur) { BeginTime = begin, EasingFunction = spring });
            row.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.68, 1, dur) { BeginTime = begin, EasingFunction = spring });
            row.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.68, 1, dur) { BeginTime = begin, EasingFunction = spring });
            row.Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { BeginTime = begin, EasingFunction = fadeEase });
        }
    }

    private void SetSelected(int index)
    {
        if (_selectedIndex == index) return;
        _selectedIndex = index;
        UpdateFanMagnification();
    }

    private void UpdateFanMagnification()
    {
        IEasingFunction easeUp = new BackEase { Amplitude = 0.22, EasingMode = EasingMode.EaseOut };
        IEasingFunction easeDown = new CubicEase { EasingMode = EasingMode.EaseOut };

        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            int dist = _selectedIndex >= 0 ? Math.Abs(i - _selectedIndex) : int.MaxValue;
            bool active = dist == 0;

            double iconTarget = dist switch { 0 => 1.38, 1 => 1.16, 2 => 1.06, _ => 1.0 };
            double pillScaleTarget = dist switch { 0 => 1.06, 1 => 1.02, _ => 1.0 };
            double pillShiftTarget = dist switch
            {
                0 => _curveLeft ? -8.0 : 8.0,
                1 => _curveLeft ? -3.0 : 3.0,
                _ => 0.0
            };
            int z = dist switch { 0 => 100, 1 => 60, 2 => 40, _ => _rows.Count - i };

            Panel.SetZIndex(row.Root, z);
            row.Pill.BorderBrush = UI.Brush(active ? _look.Accent : _look.Hex("popupBorder"));
            row.Pill.Background = UI.Brush(active ? _look.FillSelected : _look.Glass("popup"));

            if (row.IconHost.RenderTransform is ScaleTransform iconScale)
            {
                if (_animate)
                {
                    bool growing = iconTarget > iconScale.ScaleX;
                    var anim = new DoubleAnimation(iconTarget, TimeSpan.FromMilliseconds(growing ? 140 : 120))
                    {
                        EasingFunction = growing ? easeUp : easeDown
                    };
                    iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim, HandoffBehavior.SnapshotAndReplace);
                    iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim, HandoffBehavior.SnapshotAndReplace);
                }
                else
                {
                    iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    iconScale.ScaleX = iconTarget;
                    iconScale.ScaleY = iconTarget;
                }
            }

            if (_animate)
            {
                bool growing = pillScaleTarget > row.PillScale.ScaleX;
                var dur = TimeSpan.FromMilliseconds(growing ? 140 : 120);
                var ease = growing ? easeUp : easeDown;
                var pillScaleAnim = new DoubleAnimation(pillScaleTarget, dur) { EasingFunction = ease };
                var pillShiftAnim = new DoubleAnimation(pillShiftTarget, dur) { EasingFunction = ease };
                row.PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, pillScaleAnim, HandoffBehavior.SnapshotAndReplace);
                row.PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, pillScaleAnim, HandoffBehavior.SnapshotAndReplace);
                row.PillShift.BeginAnimation(TranslateTransform.XProperty, pillShiftAnim, HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                row.PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                row.PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                row.PillShift.BeginAnimation(TranslateTransform.XProperty, null);
                row.PillScale.ScaleX = pillScaleTarget;
                row.PillScale.ScaleY = pillScaleTarget;
                row.PillShift.X = pillShiftTarget;
            }
        }
    }

    private void OnMenuPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseSafe();
            return;
        }
        if (e.Key is Key.Up or Key.Down && _rows.Count > 0)
        {
            bool visuallyDown = e.Key == Key.Down;
            var ordered = _rows.Select((r, idx) => (r.TargetY, idx)).OrderBy(x => x.TargetY).Select(x => x.idx).ToList();
            int pos = _selectedIndex >= 0 ? ordered.IndexOf(_selectedIndex) : -1;
            int nextPos = pos < 0
                ? (visuallyDown ? 0 : ordered.Count - 1)
                : (pos + (visuallyDown ? 1 : -1) + ordered.Count) % ordered.Count;
            SetSelected(ordered[nextPos]);
            e.Handled = true;
            return;
        }
        if (e.Key is Key.Enter or Key.Space && _selectedIndex >= 0 && _selectedIndex < _rows.Count)
        {
            e.Handled = true;
            var chosen = _rows[_selectedIndex];
            bool forceAdmin = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            _launchedOrManaged = true;
            CloseSafe();
            if (chosen.IsTip) _onManage();
            else if (chosen.Item is { } chosenItem) _onLaunch(chosenItem, forceAdmin ? true : null);
            return;
        }

        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return;
        string? ch = e.Key switch
        {
            >= Key.D0 and <= Key.D9 => ((char)('0' + (e.Key - Key.D0))).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (e.Key - Key.NumPad0))).ToString(),
            >= Key.A and <= Key.Z => ((char)('A' + (e.Key - Key.A))).ToString(),
            _ => null
        };
        if (ch is not null && DockItems.MatchHotkey(_allItems, ch) is { } matched)
        {
            e.Handled = true;
            bool forceAdmin = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            _launchedOrManaged = true;
            CloseSafe();
            _onLaunch(matched, forceAdmin ? true : null);
        }
    }

    internal void CloseSafe()
    {
        if (_closed) return;
        _closed = true;
        IntPtr own = new WindowInteropHelper(this).Handle;
        bool restore = !_launchedOrManaged && own != IntPtr.Zero && GetForegroundWindow() == own
            && _previousForeground != IntPtr.Zero && _previousForeground != own && IsWindow(_previousForeground);
        try { Close(); } catch (InvalidOperationException) { }
        if (restore) SetForegroundWindow(_previousForeground);
    }

    private static Viewbox CreateShield(double size, Brush brush) => new()
    {
        Width = size,
        Height = size,
        Child = new Canvas
        {
            Width = 24,
            Height = 24,
            Children =
            {
                new Path
                {
                    Data = Geometry.Parse("M 12,2.5 L 19.5,5.5 V 11.2 C 19.5,16.1 16.3,20.2 12,21.5 C 7.7,20.2 4.5,16.1 4.5,11.2 V 5.5 Z"),
                    Stroke = brush,
                    Fill = brush,
                    StrokeThickness = 1.5,
                    StrokeLineJoin = PenLineJoin.Round
                },
                new Path
                {
                    Data = Geometry.Parse("M 12,8 V 13 M 9.5,10.5 H 14.5"),
                    Stroke = Brushes.White,
                    StrokeThickness = 1.8,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                }
            }
        }
    };

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
}
