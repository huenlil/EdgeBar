using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;
using Microsoft.Win32;

namespace EdgeBar;

public partial class MainWindow
{
    private const string DockDragFormat = "EdgeBar.DockItemId";

    private bool _dockDropping;
    private bool _dockDropOpened;
    private bool _dockEditing;
    private PanelPage? _dockDropReturn;
    private DispatcherTimer? _dockDropLeave;
    private ContextMenu? _dockMenu;
    private DockFanMenu? _dockFan;
    private FrameworkElement? _compactDock;
    private PointerPressObserver? _dockMenuPress;
    private bool _dockMenuHoldingKeys;
    private string _dockRenderKey = "";
    private string? _dockStatusMessage;
    private Guid? _renamingDockItemId;
    private Guid? _capturingDockHotkeyId;
    private Point _dockDragStart;
    private Guid? _dockDragItemId;

    internal bool DockHolds => _dockDropping || _dockEditing || _dockMenu is { IsOpen: true } || _dockFan is { IsVisible: true } || _capturingDockHotkeyId is not null || _renamingDockItemId is not null;

    private void InitializeDock()
    {
        HoverZone.AllowDrop = true;
        HoverZone.PreviewDragEnter += DockDragEnter;
        HoverZone.PreviewDragOver += DockDragOver;
        HoverZone.PreviewDragLeave += DockDragLeave;
        HoverZone.PreviewDrop += DockDrop;

        _dockDropLeave = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(140)
        };
        _dockDropLeave.Tick += (_, _) =>
        {
            _dockDropLeave.Stop();
            EndDockDrop(dropped: false);
        };

        DockContent.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!_expanded || CurrentPage != PanelPage.Dock || _dockEditing || _renamingDockItemId is not null) return;
            if (e.OriginalSource is DependencyObject source && FindAncestor<Button>(source) is not null) return;
            FocusDockForKeyboard();
        };
        DockContent.MouseRightButtonUp += (_, e) =>
        {
            if (!_expanded || CurrentPage != PanelPage.Dock || _dockEditing || _renamingDockItemId is not null) return;
            if (e.OriginalSource is DependencyObject source && (FindAncestor<Button>(source) is not null || OfferTextMenu(e))) return;
            e.Handled = true;
            OpenDockBlankContextMenu();
        };
        Closed += (_, _) => CloseDockMenu();
    }

    private void FocusDockForKeyboard()
    {
        if (!_expanded || CurrentPage != PanelPage.Dock) return;
        if (!PanelKeys.Holding && PanelTakesKeyboard) PanelKeys.Take();
        Keyboard.Focus(DockContent);
    }

    private void DockDragEnter(object sender, DragEventArgs e)
    {
        if (IsIconHidden || !CanAcceptExternalDockDrop(e)) return;
        _dockDropLeave?.Stop();
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        if (_dockDropping) return;

        _dockDropping = true;
        _dockDropOpened = !_expanded;
        _dockDropReturn = _expanded && CurrentPage != PanelPage.Dock ? CurrentPage : null;

        if (!_expanded)
        {
            _page = PanelPage.Dock;
            SetExpanded(true);
        }
        else if (CurrentPage != PanelPage.Dock)
        {
            SelectPage(PanelPage.Dock, remember: false);
        }
        else
        {
            _dockRenderKey = "";
            RenderDockPage();
        }
    }

    private void DockDragOver(object sender, DragEventArgs e)
    {
        if (IsIconHidden || !CanAcceptExternalDockDrop(e)) return;
        _dockDropLeave?.Stop();
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void DockDragLeave(object sender, DragEventArgs e)
    {
        if (!_dockDropping) return;
        _dockDropLeave?.Stop();
        _dockDropLeave?.Start();
    }

    private void DockDrop(object sender, DragEventArgs e)
    {
        _dockDropLeave?.Stop();
        if (IsIconHidden || !CanAcceptExternalDockDrop(e)) return;
        e.Handled = true;

        var paths = (e.Data.GetData(DataFormats.FileDrop) as string[]) ?? [];
        AddDockPaths(paths);
        EndDockDrop(dropped: true);
    }

    private bool CanAcceptExternalDockDrop(DragEventArgs e)
    {
        if (!Settings.DockPage || e.Data.GetDataPresent(DockDragFormat)) return false;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return false;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return false;
#if ENABLE_CLIPBOARD
        if (_draggingOut || _dropping && CurrentPage != PanelPage.Dock) return false;
#endif
        return true;
    }

    private void EndDockDrop(bool dropped)
    {
        _dockDropLeave?.Stop();
        if (!_dockDropping) return;
        _dockDropping = false;

        if (!dropped)
        {
            if (_dockDropOpened)
            {
                _dockDropOpened = false;
                _dockDropReturn = null;
                if (!_pointerInside) SetExpanded(false);
                return;
            }
            if (_dockDropReturn is { } back)
            {
                _dockDropReturn = null;
                SelectPage(back, remember: false);
                return;
            }
        }
        _dockDropOpened = false;
        _dockDropReturn = null;
        _dockRenderKey = "";
        if (CurrentPage == PanelPage.Dock && _expanded) RenderDockPage();
    }

    private void AddDockPaths(IEnumerable<string> paths)
    {
        var list = Settings.DockItems.Select(i => i.Copy()).ToList();
        int added = 0;
        foreach (var path in paths)
        {
            if (DockLauncher.FromDroppedPath(path) is not { } candidate) continue;
            DockIcons.Prepare(candidate);
            if (DockItems.TryAdd(list, candidate)) added++;
        }

        if (added > 0)
        {
            _dockStatusMessage = null;
            CommitDockItems(list);
        }
        else if (Settings.DockItems.Count >= DockItems.MaxItems)
        {
            _dockStatusMessage = Loc.S("mainwindow_dock.limit_reached_max_items", DockItems.MaxItems);
            _dockRenderKey = "";
            if (_expanded && CurrentPage == PanelPage.Dock) RenderDockPage();
        }
    }

    private void CommitDockItems(List<DockItem> next)
    {
        Settings.DockItems = DockItems.Normalize(next);
        _app.PanelSettingsEdited(this);
        _app.QueueSave();
        _dockRenderKey = "";
        if (_expanded)
        {
            RenderPageSwitch();
            if (CurrentPage == PanelPage.Dock) RenderDockPage();
        }
    }

    private bool ReleaseDockPage()
    {
        bool had = DockContent.Children.Count > 0;
        CloseDockMenu();
        _renamingDockItemId = null;
        _capturingDockHotkeyId = null;
        _dockStatusMessage = null;
        _dockDragItemId = null;
        _dockRenderKey = "";
        DockContent.Children.Clear();
        return had;
    }

    private void RenderDockPage()
    {
        if (!_expanded && !_preview) return;
        RefreshStatus();
        ShowPageContent(PanelPage.Dock);

        double w = ContentCanvas.Width, h = ContentCanvas.Height;
        var header = PanelHeader.ForPanel(h);
        ApplyPageHeader(header);
        ModelToolbar.Visibility = Visibility.Collapsed;
        ApplicationPages.Visibility = Visibility.Collapsed;
        ClockLabel.Visibility = Visibility.Visible;

        var items = Settings.DockItems;
        string itemsSig = string.Join("|", items.Select((it, idx) => $"{it.Id}:{it.Name}:{it.Path}:{it.IconPath}:{it.RunAsAdmin}:{DockItems.EffectiveHotkey(items, idx)}"));
        string key = $"{w}|{h}|{Settings.DockView}|{_dockDropping}|{_renamingDockItemId}|{_capturingDockHotkeyId}|{_dockStatusMessage}|{itemsSig}|{Look.Generation}|{Loc.Language}";
        if (_dockRenderKey == key && DockContent.Children.Count > 0) return;
        _dockRenderKey = key;

        foreach (var item in items) DockIcons.Prepare(item);
        DockContent.Children.Clear();
        DockContent.Margin = new Thickness(header.Side, 4, header.Side, 12);

        var body = new Grid();
        if (!string.IsNullOrEmpty(_dockStatusMessage))
        {
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var errorBar = new BrowserLabel
            {
                Text = _dockStatusMessage,
                FontFamily = (FontFamily)FindResource("FontPanel"),
                FontSize = 11.5,
                Foreground = UI.Brush(Look.Hex("danger")),
                Margin = new Thickness(0, 0, 0, 6),
                Cursor = Cursors.Hand,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            errorBar.MouseLeftButtonUp += (_, _) =>
            {
                _dockStatusMessage = null;
                _dockRenderKey = "";
                RenderDockPage();
            };
            body.Children.Add(errorBar);
        }

        var contentHost = new Grid();
        if (body.RowDefinitions.Count > 1) Grid.SetRow(contentHost, 1);

        if (_dockDropping)
        {
            contentHost.Children.Add(BuildDockDropOverlay());
        }
        else if (items.Count == 0)
        {
            contentHost.Children.Add(BuildDockEmptyState());
        }
        else
        {
            var spec = DockItems.ViewSpec(Settings.DockView);
            bool isList = Settings.DockView == DockViewMode.List;
            bool isBig = Settings.DockView == DockViewMode.BigIcon;
            Panel listHost;
            if (isList)
            {
                listHost = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Margin = new Thickness(4, 6, 4, 6),
                    Background = Brushes.Transparent,
                    ClipToBounds = false
                };
            }
            else
            {
                listHost = new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(8, 12, 8, 8),
                    Background = Brushes.Transparent,
                    ClipToBounds = false
                };
            }

            var magnify = new DockMagnifyController(listHost, spec, isList, isBig, () => Animates);
            for (int i = 0; i < items.Count; i++)
            {
                listHost.Children.Add(isList
                    ? BuildDockListRow(items[i], i, items, spec, magnify)
                    : BuildDockTile(items[i], i, items, spec, magnify));
            }

            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                PanningMode = PanningMode.VerticalOnly,
                ClipToBounds = true,
                Content = listHost
            };
            contentHost.Children.Add(scroller);
        }

        if (_renamingDockItemId is { } renameId && items.FirstOrDefault(x => x.Id == renameId) is { } renamingItem)
            contentHost.Children.Add(BuildDockRenameOverlay(renamingItem));
        else if (_capturingDockHotkeyId is { } capId && items.FirstOrDefault(x => x.Id == capId) is { } capItem)
            contentHost.Children.Add(BuildDockHotkeyOverlay(capItem));

        body.Children.Add(contentHost);
        DockContent.Children.Add(body);
    }

    private Border BuildDockDropOverlay()
    {
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        label.Children.Add(new BrowserLabel
        {
            Text = Loc.S("mainwindow_dock.drop_app_or_folder_to_add"),
            FontFamily = (FontFamily)FindResource("FontPanel"),
            FontSize = 13,
            Foreground = UI.Brush(Look.Primary),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        label.Children.Add(new BrowserLabel
        {
            Text = Loc.S("mainwindow_dock.supports_exe_lnk_shortcuts_scripts_or"),
            FontFamily = (FontFamily)FindResource("FontPanel"),
            FontSize = 11,
            Foreground = UI.Brush(Look.Tertiary),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        });

        return new Border
        {
            CornerRadius = new CornerRadius(Look.Corner(10)),
            BorderBrush = UI.Brush(Look.Accent),
            BorderThickness = new Thickness(1.5),
            Background = UI.Brush(Look.Fill),
            Child = label
        };
    }

    private StackPanel BuildDockEmptyState()
    {
        var empty = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var icon = new Viewbox
        {
            Width = 26,
            Height = 26,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Canvas
            {
                Width = 24,
                Height = 24,
                Children =
                {
                    new Path
                    {
                        Data = Geometry.Parse("M 4,4 H 10 V 10 H 4 Z M 14,4 H 20 V 10 H 14 Z M 4,14 H 10 V 20 H 4 Z M 14,14 H 20 V 20 H 14 Z"),
                        Stroke = UI.Brush(Look.Secondary),
                        StrokeThickness = 1.65,
                        StrokeLineJoin = PenLineJoin.Round
                    }
                }
            }
        };
        empty.Children.Add(icon);
        empty.Children.Add(new BrowserLabel
        {
            Text = Loc.S("mainwindow_dock.drag_any_app_or_shortcut_onto"),
            FontFamily = (FontFamily)FindResource("FontPanel"),
            FontSize = 12.5,
            Foreground = UI.Brush(Look.Secondary),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0)
        });

        var pick = new Button
        {
            Style = (Style)FindResource("PanelSourceButton"),
            Width = double.NaN,
            Padding = new Thickness(12, 0, 12, 0),
            Height = 26,
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Content = new BrowserLabel
            {
                Text = Loc.S("mainwindow_dock.browse_programs"),
                FontFamily = (FontFamily)FindResource("FontPanel"),
                FontSize = 11.5
            }
        };
        pick.Click += (_, _) => PickDockProgram();
        empty.Children.Add(pick);
        return empty;
    }

    private Border BuildDockTile(DockItem item, int index, IReadOnlyList<DockItem> all, DockViewSpec spec, DockMagnifyController magnify)
    {
        string hotkey = DockItems.EffectiveHotkey(all, index);
        bool big = Settings.DockView == DockViewMode.BigIcon;

        var tileScale = new ScaleTransform(1, 1);
        var tileShift = new TranslateTransform(0, 0);
        var tileGroup = new TransformGroup();
        tileGroup.Children.Add(tileScale);
        tileGroup.Children.Add(tileShift);

        var tile = new Border
        {
            Width = spec.TileWidth,
            Height = spec.TileHeight,
            Margin = new Thickness(0, 0, big ? 8 : 6, big ? 8 : 6),
            Padding = new Thickness(6, big ? 6 : 5, 6, big ? 6 : 5),
            CornerRadius = new CornerRadius(Look.Corner(big ? 11 : 9)),
            Background = UI.Brush(Look.Fill),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            AllowDrop = true,
            RenderTransformOrigin = new Point(0.5, 0.85),
            RenderTransform = tileGroup
        };
        AutomationProperties.SetName(tile, hotkey.Length > 0 ? $"[{hotkey}] {item.Name}" : item.Name);

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topRow = new Grid();
        if (hotkey.Length > 0)
            topRow.Children.Add(BuildDockHotkeyBadge(hotkey, HorizontalAlignment.Left, VerticalAlignment.Top));

        if (item.RunAsAdmin)
        {
            var shield = CreateAdminShield(12, UI.Brush(Look.Accent));
            shield.HorizontalAlignment = HorizontalAlignment.Right;
            shield.VerticalAlignment = VerticalAlignment.Top;
            shield.ToolTip = Loc.S("mainwindow_dock.runs_as_administrator_by_default");
            topRow.Children.Add(shield);
        }
        layout.Children.Add(topRow);

        var iconScale = new ScaleTransform(1, 1);
        FrameworkElement iconVisual = DockIcons.For(item) is { } iconSource
            ? CreateDockTileIcon(iconSource, spec.IconSize, DockIcons.IsImageFile(item.IconPath))
            : FallbackDockGlyph(spec.IconSize - 4);
        iconVisual.HorizontalAlignment = HorizontalAlignment.Center;
        iconVisual.VerticalAlignment = VerticalAlignment.Center;
        iconVisual.RenderTransformOrigin = new Point(0.5, 0.5);
        iconVisual.RenderTransform = iconScale;
        Grid.SetRow(iconVisual, 1);
        layout.Children.Add(iconVisual);

        var label = new BrowserLabel
        {
            Text = item.Name,
            FontFamily = (FontFamily)FindResource("FontPanel"),
            FontSize = spec.FontSize,
            Foreground = UI.Brush(Look.Primary),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetRow(label, 2);
        layout.Children.Add(label);

        tile.Child = layout;
        magnify.Register(tile, tileScale, tileShift, iconScale);
        AttachDockItemInteractions(tile, item, index, magnify);
        return tile;
    }

    private Border BuildDockListRow(DockItem item, int index, IReadOnlyList<DockItem> all, DockViewSpec spec, DockMagnifyController magnify)
    {
        string hotkey = DockItems.EffectiveHotkey(all, index);

        var rowScale = new ScaleTransform(1, 1);
        var rowShift = new TranslateTransform(0, 0);
        var row = new Border
        {
            Height = spec.TileHeight,
            Margin = new Thickness(0, 0, 0, 4),
            Padding = new Thickness(8, 4, 10, 4),
            CornerRadius = new CornerRadius(Look.Corner(8)),
            Background = UI.Brush(Look.Fill),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            AllowDrop = true,
            RenderTransform = rowShift
        };
        AutomationProperties.SetName(row, hotkey.Length > 0 ? $"[{hotkey}] {item.Name}" : item.Name);

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconScale = new ScaleTransform(1, 1);
        FrameworkElement iconVisual = DockIcons.For(item) is { } iconSource
            ? CreateDockTileIcon(iconSource, spec.IconSize, DockIcons.IsImageFile(item.IconPath))
            : FallbackDockGlyph(spec.IconSize - 2);
        iconVisual.VerticalAlignment = VerticalAlignment.Center;
        iconVisual.RenderTransformOrigin = new Point(0.5, 0.5);
        iconVisual.RenderTransform = iconScale;
        layout.Children.Add(iconVisual);

        var label = new BrowserLabel
        {
            Text = item.Name,
            FontFamily = (FontFamily)FindResource("FontPanel"),
            FontSize = spec.FontSize,
            Foreground = UI.Brush(Look.Primary),
            Margin = new Thickness(9, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(label, 1);
        layout.Children.Add(label);

        var rightMeta = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (item.RunAsAdmin)
        {
            var shield = CreateAdminShield(12, UI.Brush(Look.Accent));
            shield.VerticalAlignment = VerticalAlignment.Center;
            shield.Margin = new Thickness(0, 0, hotkey.Length > 0 ? 6 : 0, 0);
            shield.ToolTip = Loc.S("mainwindow_dock.runs_as_administrator_by_default");
            rightMeta.Children.Add(shield);
        }
        if (hotkey.Length > 0)
            rightMeta.Children.Add(BuildDockHotkeyBadge(hotkey, HorizontalAlignment.Right, VerticalAlignment.Center));
        Grid.SetColumn(rightMeta, 2);
        layout.Children.Add(rightMeta);

        row.Child = layout;
        magnify.Register(row, rowScale, rowShift, iconScale);
        AttachDockItemInteractions(row, item, index, magnify);
        return row;
    }

    private Border BuildDockHotkeyBadge(string hotkey, HorizontalAlignment horizontal, VerticalAlignment vertical) => new()
    {
        MinWidth = 16,
        Height = 15,
        Padding = new Thickness(4, 0, 4, 0),
        CornerRadius = new CornerRadius(Look.Corner(4)),
        Background = UI.Brush(Look.FillSelected),
        BorderBrush = UI.Brush(Look.Outline),
        BorderThickness = new Thickness(1),
        HorizontalAlignment = horizontal,
        VerticalAlignment = vertical,
        Child = new BrowserLabel
        {
            Text = hotkey,
            FontFamily = (FontFamily)FindResource("FontLabel"),
            FontSize = 9.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UI.Brush(Look.Primary),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        }
    };

    private void AttachDockItemInteractions(Border surface, DockItem item, int index, DockMagnifyController magnify)
    {
        bool hovered = false;
        bool draggingOver = false;
        surface.MouseEnter += (_, _) =>
        {
            hovered = true;
            surface.Background = UI.Brush(Look.Hex("hover"));
            if (!draggingOver) surface.BorderBrush = UI.Brush(Look.Outline);
        };
        surface.MouseLeave += (_, _) =>
        {
            hovered = false;
            surface.Background = UI.Brush(Look.Fill);
            if (!draggingOver) surface.BorderBrush = Brushes.Transparent;
            magnify.SetPressed(surface, false);
        };

        bool pressedOnSurface = false;
        surface.MouseLeftButtonDown += (_, e) =>
        {
            pressedOnSurface = true;
            _dockDragStart = e.GetPosition(surface);
            _dockDragItemId = item.Id;
            magnify.SetPressed(surface, true);
        };
        surface.MouseMove += (_, e) =>
        {
            if (!pressedOnSurface || e.LeftButton != MouseButtonState.Pressed || _dockDragItemId != item.Id) return;
            var pos = e.GetPosition(surface);
            if (Math.Abs(pos.X - _dockDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(pos.Y - _dockDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            pressedOnSurface = false;
            magnify.SetPressed(surface, false);
            _dockEditing = true;
            try
            {
                DragDrop.DoDragDrop(surface, new DataObject(DockDragFormat, item.Id), DragDropEffects.Move);
            }
            finally
            {
                _dockEditing = false;
                _dockDragItemId = null;
            }
        };
        surface.MouseLeftButtonUp += (_, e) =>
        {
            magnify.SetPressed(surface, false);
            if (!pressedOnSurface) return;
            pressedOnSurface = false;
            _dockDragItemId = null;
            e.Handled = true;
            bool forceAdmin = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            LaunchDockItem(item, forceAdmin ? true : null, collapseAfter: true);
        };
        surface.MouseRightButtonUp += (_, e) =>
        {
            pressedOnSurface = false;
            magnify.SetPressed(surface, false);
            _dockDragItemId = null;
            e.Handled = true;
            OpenDockItemContextMenu(surface, item, index);
        };

        surface.DragEnter += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DockDragFormat)) return;
            draggingOver = true;
            surface.BorderBrush = UI.Brush(Look.Accent);
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        };
        surface.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DockDragFormat)) return;
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        };
        surface.DragLeave += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DockDragFormat)) return;
            draggingOver = false;
            surface.BorderBrush = hovered ? UI.Brush(Look.Outline) : Brushes.Transparent;
        };
        surface.Drop += (_, e) =>
        {
            draggingOver = false;
            surface.BorderBrush = hovered ? UI.Brush(Look.Outline) : Brushes.Transparent;
            if (!e.Data.GetDataPresent(DockDragFormat)) return;
            e.Handled = true;
            if (e.Data.GetData(DockDragFormat) is Guid draggedId && draggedId != item.Id)
            {
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (DockItems.Move(next, draggedId, index)) CommitDockItems(next);
            }
        };
    }

    private sealed class DockMagnifyController
    {
        private sealed class Entry
        {
            public required Border Surface { get; init; }
            public required ScaleTransform TileScale { get; init; }
            public required TranslateTransform TileShift { get; init; }
            public required ScaleTransform IconScale { get; init; }
            public double CurrentScale = 1.0;
            public double TargetScale = 1.0;
            public double CurrentPress = 1.0;
            public double TargetPress = 1.0;
            public int LastZ;
        }

        private readonly Panel _host;
        private readonly DockViewSpec _spec;
        private readonly bool _isList;
        private readonly bool _isBig;
        private readonly Func<bool> _animates;
        private readonly List<Entry> _entries = [];
        private bool _hooked;
        private long _lastTicks;

        public DockMagnifyController(Panel host, DockViewSpec spec, bool isList, bool isBig, Func<bool> animates)
        {
            _host = host;
            _spec = spec;
            _isList = isList;
            _isBig = isBig;
            _animates = animates;

            host.MouseMove += OnMouseMove;
            host.MouseLeave += OnMouseLeave;
            host.Unloaded += (_, _) => Unhook();
        }

        public void Register(Border surface, ScaleTransform tileScale, TranslateTransform tileShift, ScaleTransform iconScale)
        {
            _entries.Add(new Entry
            {
                Surface = surface,
                TileScale = tileScale,
                TileShift = tileShift,
                IconScale = iconScale
            });
        }

        public void SetPressed(Border surface, bool pressed)
        {
            var entry = _entries.FirstOrDefault(e => ReferenceEquals(e.Surface, surface));
            if (entry is null) return;
            entry.TargetPress = pressed ? (_isList ? 0.92 : 0.94) : 1.0;
            if (!_animates())
            {
                entry.CurrentPress = entry.TargetPress;
                Apply(entry);
                return;
            }
            Hook();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_entries.Count == 0) return;
            var cursor = e.GetPosition(_host);
            double radius = _isList ? _spec.TileHeight * 2.2 : _spec.TileWidth * 1.65;
            double peak = _isList ? 1.32 : (_isBig ? 1.22 : 1.28);

            foreach (var entry in _entries)
            {
                Vector offset = VisualTreeHelper.GetOffset(entry.Surface);
                double cx = offset.X + entry.Surface.ActualWidth * 0.5;
                double cy = offset.Y + entry.Surface.ActualHeight * 0.5;
                double dist = _isList
                    ? Math.Abs(cursor.Y - cy)
                    : Math.Sqrt((cursor.X - cx) * (cursor.X - cx) + (cursor.Y - cy) * (cursor.Y - cy));
                entry.TargetScale = DockFanLayout.MagnifyScale(dist, radius, peak);
            }

            if (!_animates())
            {
                foreach (var entry in _entries)
                {
                    entry.CurrentScale = entry.TargetScale;
                    entry.CurrentPress = entry.TargetPress;
                    Apply(entry);
                }
                return;
            }
            Hook();
        }

        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            foreach (var entry in _entries)
            {
                entry.TargetScale = 1.0;
                entry.TargetPress = 1.0;
            }
            if (!_animates())
            {
                foreach (var entry in _entries)
                {
                    entry.CurrentScale = 1.0;
                    entry.CurrentPress = 1.0;
                    Apply(entry);
                }
                return;
            }
            Hook();
        }

        private void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            _lastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnRendering;
        }

        private void Unhook()
        {
            if (!_hooked) return;
            _hooked = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double dt = Math.Clamp((now - _lastTicks) / (double)System.Diagnostics.Stopwatch.Frequency, 0.001, 0.05);
            _lastTicks = now;

            double alpha = 1.0 - Math.Exp(-dt * 20.0);
            bool moving = false;

            foreach (var entry in _entries)
            {
                double nextScale = entry.CurrentScale + (entry.TargetScale - entry.CurrentScale) * alpha;
                double nextPress = entry.CurrentPress + (entry.TargetPress - entry.CurrentPress) * alpha;
                if (Math.Abs(entry.TargetScale - nextScale) < 0.002) nextScale = entry.TargetScale;
                else moving = true;
                if (Math.Abs(entry.TargetPress - nextPress) < 0.002) nextPress = entry.TargetPress;
                else moving = true;

                if (nextScale != entry.CurrentScale || nextPress != entry.CurrentPress)
                {
                    entry.CurrentScale = nextScale;
                    entry.CurrentPress = nextPress;
                    Apply(entry);
                }
            }

            if (!moving) Unhook();
        }

        private void Apply(Entry entry)
        {
            double s = entry.CurrentScale;
            double p = entry.CurrentPress;
            if (_isList)
            {
                entry.IconScale.ScaleX = s * p;
                entry.IconScale.ScaleY = s * p;
                entry.TileShift.X = (s - 1.0) * 14.0;
            }
            else
            {
                entry.TileScale.ScaleX = s * p;
                entry.TileScale.ScaleY = s * p;
                entry.TileShift.Y = -(s - 1.0) * (_isBig ? 30.0 : 26.0);
                double iconExtra = 1.0 + (s - 1.0) * 0.45;
                entry.IconScale.ScaleX = iconExtra;
                entry.IconScale.ScaleY = iconExtra;
                int z = s > 1.01 ? (int)Math.Round(s * 100) : 0;
                if (z != entry.LastZ)
                {
                    entry.LastZ = z;
                    Panel.SetZIndex(entry.Surface, z);
                }
            }
        }
    }

    private Border BuildDockRenameOverlay(DockItem item)
    {
        var box = new TextBox
        {
            Text = item.Name,
            FontFamily = (FontFamily)FindResource("FontPanel"),
            FontSize = 12.5,
            Foreground = UI.Brush(Look.Primary),
            Background = UI.Brush(Look.Fill),
            BorderBrush = UI.Brush(Look.Accent),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5),
            MinWidth = 180,
            VerticalContentAlignment = VerticalAlignment.Center
        };

        void Commit()
        {
            string trimmed = box.Text.Trim();
            _renamingDockItemId = null;
            _dockEditing = false;
            if (trimmed.Length > 0)
            {
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (next.FirstOrDefault(x => x.Id == item.Id) is { } found)
                {
                    found.Name = trimmed;
                    CommitDockItems(next);
                    return;
                }
            }
            _dockRenderKey = "";
            RenderDockPage();
        }

        void Cancel()
        {
            _renamingDockItemId = null;
            _dockEditing = false;
            _dockRenderKey = "";
            RenderDockPage();
        }

        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Cancel(); e.Handled = true; }
        };

        var ok = new Button
        {
            Style = (Style)FindResource("PanelSourceButton"),
            Width = double.NaN,
            Padding = new Thickness(10, 0, 10, 0),
            Height = 26,
            Margin = new Thickness(6, 0, 0, 0),
            Content = new BrowserLabel { Text = Loc.S("mainwindow_dock.ok"), FontFamily = (FontFamily)FindResource("FontPanel"), FontSize = 11.5 }
        };
        ok.Click += (_, _) => Commit();

        var cancel = new Button
        {
            Style = (Style)FindResource("PanelSourceButton"),
            Width = double.NaN,
            Padding = new Thickness(8, 0, 8, 0),
            Height = 26,
            Margin = new Thickness(4, 0, 0, 0),
            Content = new BrowserLabel { Text = Loc.S("mainwindow_dock.cancel"), FontFamily = (FontFamily)FindResource("FontPanel"), FontSize = 11.5 }
        };
        cancel.Click += (_, _) => Cancel();

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(box);
        row.Children.Add(ok);
        row.Children.Add(cancel);

        var card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(14),
            CornerRadius = new CornerRadius(Look.Corner(10)),
            Background = UI.Brush(Look.Hex("popup")),
            BorderBrush = UI.Brush(Look.Hex("popupBorder")),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Children =
                {
                    new BrowserLabel
                    {
                        Text = Loc.S("mainwindow_dock.rename_dock_item"),
                        FontFamily = (FontFamily)FindResource("FontPanel"),
                        FontSize = 12,
                        Foreground = UI.Brush(Look.Secondary),
                        Margin = new Thickness(0, 0, 0, 8)
                    },
                    row
                }
            }
        };

        var backdrop = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)),
            CornerRadius = new CornerRadius(Look.Corner(8)),
            Child = card
        };

        card.Loaded += (_, _) =>
        {
            if (!PanelKeys.Holding) PanelKeys.Take();
            Keyboard.Focus(box);
            box.SelectAll();
        };
        return backdrop;
    }

    private Border BuildDockHotkeyOverlay(DockItem item)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };

        void Finish(string? newHotkey, bool apply)
        {
            _capturingDockHotkeyId = null;
            _dockEditing = false;
            if (apply)
            {
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (next.FirstOrDefault(x => x.Id == item.Id) is { } found)
                {
                    found.Hotkey = newHotkey ?? "";
                    CommitDockItems(next);
                    FocusDockForKeyboard();
                    return;
                }
            }
            _dockRenderKey = "";
            RenderDockPage();
            FocusDockForKeyboard();
        }

        var autoBtn = new Button
        {
            Style = (Style)FindResource("PanelSourceButton"),
            Width = double.NaN,
            Padding = new Thickness(10, 0, 10, 0),
            Height = 24,
            Margin = new Thickness(0, 0, 4, 0),
            Content = new BrowserLabel { Text = Loc.S("mainwindow_dock.auto_1_9"), FontFamily = (FontFamily)FindResource("FontPanel"), FontSize = 11 }
        };
        autoBtn.Click += (_, _) => Finish("", apply: true);

        var clearBtn = new Button
        {
            Style = (Style)FindResource("PanelSourceButton"),
            Width = double.NaN,
            Padding = new Thickness(10, 0, 10, 0),
            Height = 24,
            Margin = new Thickness(0, 0, 4, 0),
            Content = new BrowserLabel { Text = Loc.S("mainwindow_dock.disable"), FontFamily = (FontFamily)FindResource("FontPanel"), FontSize = 11 }
        };
        clearBtn.Click += (_, _) => Finish(DockItems.DisabledHotkey, apply: true);

        var cancelBtn = new Button
        {
            Style = (Style)FindResource("PanelSourceButton"),
            Width = double.NaN,
            Padding = new Thickness(10, 0, 10, 0),
            Height = 24,
            Content = new BrowserLabel { Text = Loc.S("mainwindow_dock.cancel"), FontFamily = (FontFamily)FindResource("FontPanel"), FontSize = 11 }
        };
        cancelBtn.Click += (_, _) => Finish(null, apply: false);

        row.Children.Add(autoBtn);
        row.Children.Add(clearBtn);
        row.Children.Add(cancelBtn);

        var card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(Look.Corner(10)),
            Background = UI.Brush(Look.Hex("popup")),
            BorderBrush = UI.Brush(Look.Hex("popupBorder")),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Children =
                {
                    new BrowserLabel
                    {
                        Text = Loc.S("mainwindow_dock.set_hotkey_for", item.Name),
                        FontFamily = (FontFamily)FindResource("FontPanel"),
                        FontSize = 12.5,
                        Foreground = UI.Brush(Look.Primary),
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    new BrowserLabel
                    {
                        Text = Loc.S("mainwindow_dock.press_0_9_or_a_z"),
                        FontFamily = (FontFamily)FindResource("FontPanel"),
                        FontSize = 11,
                        Foreground = UI.Brush(Look.Secondary),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 6, 0, 0)
                    },
                    row
                }
            }
        };

        card.Loaded += (_, _) =>
        {
            if (!PanelKeys.Holding) PanelKeys.Take();
            Keyboard.Focus(DockContent);
        };

        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)),
            CornerRadius = new CornerRadius(Look.Corner(8)),
            Child = card
        };
    }

    private void PickDockProgram()
    {
        _dockEditing = true;
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = Loc.S("mainwindow_dock.select_programs_or_shortcuts_for_dock"),
                Filter = Loc.S("mainwindow_dock.programs_shortcuts_exe_lnk_bat_cmd"),
                Multiselect = true,
                DereferenceLinks = false
            };
            if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
                AddDockPaths(dialog.FileNames);
        }
        finally
        {
            _dockEditing = false;
            PointerChanged(_pointerInside);
        }
    }

    private void LaunchDockItem(DockItem item, bool? forceAdmin, bool collapseAfter)
    {
        var (ok, error) = DockLauncher.Launch(item, forceAdmin);
        if (!ok)
        {
            _dockStatusMessage = Loc.S("mainwindow_dock.text") + (error ?? item.Name);
            _dockRenderKey = "";
            if (_expanded && CurrentPage == PanelPage.Dock) RenderDockPage();
            return;
        }

        _dockStatusMessage = null;
        if (collapseAfter) SetExpanded(false, keyboard: PanelKeys.Holding);
    }

    private void OpenDockItemContextMenu(FrameworkElement anchor, DockItem item, int index)
    {
        CloseDockMenu();
        CloseSourceMenu();

        var menu = new ContextMenu
        {
            Style = (Style)FindResource("MediaSourceMenu"),
            Width = double.NaN,
            MinWidth = 216,
            MaxWidth = 300
        };
        menu.SetValue(SuppressToolTipsProperty, true);

        MenuItem ActionItem(string label, Action onClick, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Style = (Style)FindResource("DockMenuItem"),
                IsEnabled = enabled,
                Header = new BrowserLabel
                {
                    Text = label,
                    FontFamily = (FontFamily)FindResource("FontPanel"),
                    FontSize = 12,
                    Foreground = UI.Brush(Look.Primary),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            mi.Click += (_, _) =>
            {
                CloseDockMenu();
                onClick();
            };
            return mi;
        }

        menu.Items.Add(ActionItem(Loc.S("mainwindow_dock.launch"), () => LaunchDockItem(item, forceAdmin: null, collapseAfter: true)));

        if (!System.IO.Directory.Exists(item.Path))
        {
            menu.Items.Add(ActionItem(Loc.S("mainwindow_dock.run_as_administrator"),
                () => LaunchDockItem(item, forceAdmin: true, collapseAfter: true)));

            var defaultAdmin = new MenuItem
            {
                Style = (Style)FindResource("MediaSourceMenuItem"),
                Tag = "single",
                IsCheckable = true,
                IsChecked = item.RunAsAdmin,
                Header = new BrowserLabel
                {
                    Text = Loc.S("mainwindow_dock.default_run_as_administrator"),
                    FontFamily = (FontFamily)FindResource("FontPanel"),
                    FontSize = 12,
                    Foreground = UI.Brush(Look.Primary),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            defaultAdmin.Click += (_, _) =>
            {
                CloseDockMenu();
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (next.FirstOrDefault(x => x.Id == item.Id) is { } found)
                {
                    found.RunAsAdmin = !item.RunAsAdmin;
                    CommitDockItems(next);
                }
            };
            menu.Items.Add(defaultAdmin);
        }

        menu.Items.Add(new Separator { Style = (Style)FindResource("MediaSourceMenuSeparator") });

        string currentKey = DockItems.EffectiveHotkey(Settings.DockItems, index);
        string keyText = currentKey.Length > 0
            ? Loc.S("mainwindow_dock.set_shortcut_key_2", currentKey)
            : Loc.S("mainwindow_dock.set_shortcut_key");
        menu.Items.Add(ActionItem(keyText, () =>
        {
            _renamingDockItemId = null;
            _capturingDockHotkeyId = item.Id;
            _dockEditing = true;
            _dockRenderKey = "";
            RenderDockPage();
        }));

        menu.Items.Add(ActionItem(Loc.S("mainwindow_dock.open_file_location"), () =>
        {
            CloseDockMenu();
            DockLauncher.OpenLocation(item);
        }));

        menu.Items.Add(ActionItem(Loc.S("mainwindow_dock.rename"), () =>
        {
            _capturingDockHotkeyId = null;
            _renamingDockItemId = item.Id;
            _dockEditing = true;
            _dockRenderKey = "";
            RenderDockPage();
        }));

        menu.Items.Add(ActionItem(Loc.S("mainwindow_dock.change_icon"), () => PickDockItemIcon(item)));
        bool hasCustomIcon = !string.IsNullOrWhiteSpace(item.IconPath)
            && !string.Equals(item.IconPath.Trim(), item.Path.Trim(), StringComparison.OrdinalIgnoreCase);
        if (hasCustomIcon)
            menu.Items.Add(ActionItem(Loc.S("mainwindow_dock.reset_icon"), () => ResetDockItemIcon(item)));

        if (Settings.DockItems.Count > 1)
        {
            menu.Items.Add(new Separator { Style = (Style)FindResource("MediaSourceMenuSeparator") });
            menu.Items.Add(ActionItem(Loc.S("mainwindow_dock.move_earlier"), () =>
            {
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (DockItems.Move(next, item.Id, index - 1)) CommitDockItems(next);
            }, enabled: index > 0));
            menu.Items.Add(ActionItem(Loc.S("mainwindow_dock.move_later"), () =>
            {
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (DockItems.Move(next, item.Id, index + 1)) CommitDockItems(next);
            }, enabled: index < Settings.DockItems.Count - 1));
        }

        menu.Items.Add(new Separator { Style = (Style)FindResource("MediaSourceMenuSeparator") });
        var remove = new MenuItem
        {
            Style = (Style)FindResource("DockMenuItem"),
            Header = new BrowserLabel
            {
                Text = Loc.S("mainwindow_dock.remove_from_dock"),
                FontFamily = (FontFamily)FindResource("FontPanel"),
                FontSize = 12,
                Foreground = UI.Brush(Look.Hex("danger")),
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        remove.Click += (_, _) =>
        {
            CloseDockMenu();
            var next = Settings.DockItems.Select(x => x.Copy()).ToList();
            if (DockItems.Remove(next, item.Id)) CommitDockItems(next);
        };
        menu.Items.Add(remove);

        ShowDockMenu(anchor, menu, fromHotkey: false);
    }

    private void DockAdd_Click(object sender, RoutedEventArgs e) => PickDockProgram();

    private void DockView_Click(object sender, RoutedEventArgs e)
    {
        DockViewMode next = Settings.DockView switch
        {
            DockViewMode.Grid => DockViewMode.List,
            DockViewMode.List => DockViewMode.BigIcon,
            _ => DockViewMode.Grid
        };
        SetDockViewMode(next);
    }

    private void DockView_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenDockViewContextMenu(DockViewButton);
    }

    private void SetDockViewMode(DockViewMode mode)
    {
        if (Settings.DockView == mode) return;
        Settings.DockView = mode;
        _app.PanelSettingsEdited(this);
        _app.QueueSave();
        _dockRenderKey = "";
        UpdateDockViewButton();
        if (_expanded && CurrentPage == PanelPage.Dock) RenderDockPage();
    }

    private void UpdateDockViewButton()
    {
        string pathData = Settings.DockView switch
        {
            DockViewMode.List => "M 4,7 H 6 M 9,7 H 20 M 4,12 H 6 M 9,12 H 20 M 4,17 H 6 M 9,17 H 20",
            DockViewMode.BigIcon => "M 5,4 H 19 V 16 H 5 Z M 9,8 H 15 V 12 H 9 Z M 7,19.5 H 17",
            _ => "M 3.5,3.5 H 7.5 V 7.5 H 3.5 Z M 10,3.5 H 14 V 7.5 H 10 Z M 16.5,3.5 H 20.5 V 7.5 H 16.5 Z M 3.5,10 H 7.5 V 14 H 3.5 Z M 10,10 H 14 V 14 H 10 Z M 16.5,10 H 20.5 V 14 H 16.5 Z M 3.5,16.5 H 7.5 V 20.5 H 3.5 Z M 10,16.5 H 14 V 20.5 H 10 Z M 16.5,16.5 H 20.5 V 20.5 H 16.5 Z"
        };
        DockViewGlyph.Data = Geometry.Parse(pathData);
        string name = DockViewModeLabel(Settings.DockView);
        string tip = Loc.S("mainwindow_dock.view_mode", name);
        DockViewButton.ToolTip = tip;
        AutomationProperties.SetName(DockViewButton, tip);
    }

    internal static string DockViewModeLabel(DockViewMode mode) => mode switch
    {
        DockViewMode.List => Loc.S("mainwindow_dock.list"),
        DockViewMode.BigIcon => Loc.S("mainwindow_dock.large_icons"),
        _ => Loc.S("mainwindow_dock.grid")
    };

    private MenuItem BuildDockMenuAction(string label, Action onClick, bool? selected = null)
    {
        FrameworkElement header;
        if (selected is bool isSelected)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (isSelected)
            {
                var check = new BrowserLabel
                {
                    Text = "✓",
                    FontFamily = (FontFamily)FindResource("FontPanel"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UI.Brush(Look.Accent),
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(check);
            }
            var text = new BrowserLabel
            {
                Text = label,
                FontFamily = (FontFamily)FindResource("FontPanel"),
                FontSize = 12,
                Foreground = UI.Brush(isSelected ? Look.Accent : Look.Primary),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            header = row;
        }
        else
        {
            header = new BrowserLabel
            {
                Text = label,
                FontFamily = (FontFamily)FindResource("FontPanel"),
                FontSize = 12,
                Foreground = UI.Brush(Look.Primary),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        var mi = new MenuItem
        {
            Style = (Style)FindResource("DockMenuItem"),
            Header = header
        };
        mi.Click += (_, _) =>
        {
            CloseDockMenu();
            onClick();
        };
        return mi;
    }

    private void AppendDockViewMenuItems(ContextMenu menu)
    {
        foreach (DockViewMode mode in new[] { DockViewMode.Grid, DockViewMode.List, DockViewMode.BigIcon })
        {
            DockViewMode target = mode;
            menu.Items.Add(BuildDockMenuAction(DockViewModeLabel(target), () => SetDockViewMode(target), selected: Settings.DockView == target));
        }
    }

    private void OpenDockViewContextMenu(FrameworkElement anchor)
    {
        CloseDockMenu();
        CloseSourceMenu();

        var menu = new ContextMenu
        {
            Style = (Style)FindResource("MediaSourceMenu"),
            Width = double.NaN,
            MinWidth = 150,
            MaxWidth = 220
        };
        menu.SetValue(SuppressToolTipsProperty, true);
        AppendDockViewMenuItems(menu);
        ShowDockMenu(anchor, menu, fromHotkey: false);
    }

    private void PickDockItemIcon(DockItem item)
    {
        _dockEditing = true;
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = Loc.S("mainwindow_dock.choose_icon_for", item.Name),
                Filter = Loc.S("mainwindow_dock.images_icons_png_jpg_jpeg_ico"),
                Multiselect = false,
                DereferenceLinks = true
            };
            if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FileName))
            {
                string iconPath = dialog.FileName.Trim();
                DockIcons.Invalidate(item.IconPath);
                DockIcons.Invalidate(iconPath);
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (next.FirstOrDefault(x => x.Id == item.Id) is { } found)
                {
                    found.IconPath = iconPath;
                    DockIcons.Prepare(found);
                    CommitDockItems(next);
                }
            }
        }
        finally
        {
            _dockEditing = false;
            PointerChanged(_pointerInside);
        }
    }

    private void ResetDockItemIcon(DockItem item)
    {
        DockIcons.Invalidate(item.IconPath);
        var next = Settings.DockItems.Select(x => x.Copy()).ToList();
        if (next.FirstOrDefault(x => x.Id == item.Id) is { } found)
        {
            found.IconPath = "";
            DockIcons.Prepare(found);
            CommitDockItems(next);
        }
    }

    private void OpenDockBlankContextMenu()
    {
        CloseDockMenu();
        CloseSourceMenu();

        var menu = new ContextMenu
        {
            Style = (Style)FindResource("MediaSourceMenu"),
            Width = double.NaN,
            MinWidth = 180,
            MaxWidth = 260
        };
        menu.SetValue(SuppressToolTipsProperty, true);

        menu.Items.Add(BuildDockMenuAction(Loc.S("mainwindow_dock.add_app"), PickDockProgram));
        if (Settings.DockItems.Count > 0)
            menu.Items.Add(BuildDockMenuAction(Loc.S("mainwindow_dock.open_fan_quick_menu"), () => OpenDockQuickMenu(DockPageButton, fromHotkey: false)));

        menu.Items.Add(new Separator { Style = (Style)FindResource("MediaSourceMenuSeparator") });
        AppendDockViewMenuItems(menu);

        ShowDockMenu(DockContent, menu, fromHotkey: false);
    }

    private FrameworkElement? CompactDockBadge(double scale)
    {
        if (!Settings.ShowsDock(EffectiveStyle))
        {
            _compactDock = null;
            return null;
        }
        double size = 14 * scale;
        var stroke = UI.Brush(_dockFan is { IsVisible: true } ? Look.Accent : Look.Secondary);
        var path = new Path
        {
            Data = Geometry.Parse("M 4,4 H 10 V 10 H 4 Z M 14,4 H 20 V 10 H 14 Z M 4,14 H 10 V 20 H 4 Z M 14,14 H 20 V 20 H 14 Z"),
            Stroke = stroke,
            StrokeThickness = 1.7,
            StrokeLineJoin = PenLineJoin.Round
        };
        var badge = new Border
        {
            Width = 18 * scale,
            Height = 16 * scale,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = new Viewbox
            {
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Canvas
                {
                    Width = 24,
                    Height = 24,
                    Children = { path }
                }
            }
        };
        AutomationProperties.SetName(badge, "Dock");
        badge.MouseEnter += (_, _) => path.Stroke = UI.Brush(Look.Primary);
        badge.MouseLeave += (_, _) => path.Stroke = UI.Brush(_dockFan is { IsVisible: true } ? Look.Accent : Look.Secondary);
        _compactDock = badge;
        return badge;
    }

    private bool PointerOnDock() => PointerOnPart(_compactDock);

    internal void ToggleDockQuickMenuFromHotkey()
    {
        if (_dockFan is { IsVisible: true } || _dockMenu is { IsOpen: true })
        {
            CloseDockMenu();
            return;
        }

        FrameworkElement anchor = _expanded
            ? DockPageButton
            : (_compactDock is { IsVisible: true } ? _compactDock : Island);
        OpenDockQuickMenu(anchor, fromHotkey: true);
    }

    private void OpenDockQuickMenu(FrameworkElement anchor, bool fromHotkey)
    {
        CloseDockMenu();
        CloseSourceMenu();

        var viewDip = AnchorScreenDip(Island);
        var anchorDip = AnchorScreenDip(anchor);
        var workDip = new Rect(
            _monitorOriginPx.X / _pixelsPerDip + _screenWork.X,
            _monitorOriginPx.Y / _pixelsPerDip + _screenWork.Y,
            _screenWork.Width,
            _screenWork.Height);

        var fan = new DockFanMenu(
            Settings.DockItems,
            anchorDip,
            viewDip,
            workDip,
            Look,
            Animates,
            onLaunch: (item, forceAdmin) => LaunchDockItem(item, forceAdmin, collapseAfter: _expanded),
            onInspect: (item, index) =>
            {
                if (!_expanded) SetExpanded(true, keyboard: false);
                if (CurrentPage != PanelPage.Dock) SelectPage(PanelPage.Dock, remember: false);
                Dispatcher.BeginInvoke(() => OpenDockItemContextMenu(DockContent, item, index));
            },
            onManage: () =>
            {
                if (!_expanded) OpenFromHotkey(PanelPage.Dock, byKey: false);
                else SelectPage(PanelPage.Dock);
            },
            viewMode: Settings.DockView);

        fan.Closed += (_, _) =>
        {
            if (ReferenceEquals(_dockFan, fan)) _dockFan = null;
            if (_app.Exiting) return;
            if (_expanded)
            {
                RenderPageSwitch();
                _pointerInside = ScreenBounds(Island).Contains(WindowsHost.Cursor());
                if (!_pointerInside && !_preview && !DockHolds)
                {
                    _leave.Interval = TimeSpan.FromMilliseconds(Math.Max(250, Settings.CloseDelay));
                    _leave.Start();
                }
            }
            else RenderCompact();
        };

        _dockFan = fan;
        fan.Show();
        if (_expanded) RenderPageSwitch();
        else RenderCompact();
    }

    private Rect AnchorScreenDip(FrameworkElement anchor)
    {
        var pxRect = ScreenBounds(anchor);
        if (pxRect.IsEmpty) pxRect = ScreenBounds(Island);
        if (pxRect.IsEmpty) return new Rect(MonitorBoundsDip.X + MonitorBoundsDip.Width / 2 - 14, MonitorBoundsDip.Y + 4, 28, 28);

        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var tl = transform.Transform(pxRect.TopLeft);
        var br = transform.Transform(pxRect.BottomRight);
        return new Rect(tl, br);
    }

    private void ShowDockMenu(FrameworkElement anchor, ContextMenu menu, bool fromHotkey)
    {
        _dockMenu = menu;
        if (fromHotkey || !_expanded)
        {
            if (!PanelKeys.Holding && PanelTakesKeyboard)
            {
                PanelKeys.Take();
                _dockMenuHoldingKeys = true;
            }
        }

        PopupMotion.Attach(menu, () => menu.Template?.FindName("Chrome", menu) as UIElement);
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.VerticalOffset = 6;
        UI.Scale(menu, _scale);

        menu.Opened += (_, _) =>
        {
            if (!ReferenceEquals(_dockMenu, menu)) { menu.IsOpen = false; return; }
            _hover.Stop();
            _leave.Stop();
            menu.UpdateLayout();
            double menuW = menu.ActualWidth > 0 ? menu.ActualWidth : 228;
            if (ReferenceEquals(anchor, Island))
                menu.HorizontalOffset = Math.Max(0, (anchor.ActualWidth - menuW) / 2);
            else if (!SystemParameters.MenuDropAlignment)
                menu.HorizontalOffset = anchor.ActualWidth - menuW;
            if (_expanded) RenderPageSwitch();
            _dockMenuPress?.Dispose();
            _dockMenuPress = new PointerPressObserver(Dispatcher, point =>
            {
                if (_app.Exiting || !ReferenceEquals(_dockMenu, menu) || !menu.IsOpen) return;
                if (!ScreenBounds(menu).Contains(point) && !ScreenBounds(anchor).Contains(point))
                    CloseDockMenu();
            });
            Keyboard.Focus(menu);
        };

        menu.Closed += (_, _) =>
        {
            _dockMenuPress?.Dispose();
            _dockMenuPress = null;
            if (!ReferenceEquals(_dockMenu, menu)) return;
            _dockMenu = null;
            if (_dockMenuHoldingKeys)
            {
                _dockMenuHoldingKeys = false;
                if (!_expanded || CurrentPage != PanelPage.Dock) ReleaseKeyboard(giveBack: true);
            }
            if (_expanded && !_app.Exiting)
            {
                RenderPageSwitch();
                _pointerInside = ScreenBounds(Island).Contains(WindowsHost.Cursor());
                if (!_pointerInside && !_preview && !DockHolds)
                {
                    _leave.Interval = TimeSpan.FromMilliseconds(Math.Max(250, Settings.CloseDelay));
                    _leave.Start();
                }
            }
        };

        menu.IsOpen = true;
    }

    private void CloseDockMenu()
    {
        _dockMenuPress?.Dispose();
        _dockMenuPress = null;
        if (_dockMenu is { IsOpen: true } open) open.IsOpen = false;
        if (_dockFan is { } fan)
        {
            _dockFan = null;
            fan.CloseSafe();
        }
    }

    private bool HandleDockKeyDown(KeyEventArgs e)
    {
        if (!_expanded || CurrentPage != PanelPage.Dock || _dockMenu?.IsOpen == true || _renamingDockItemId is not null)
            return false;

        if (_capturingDockHotkeyId is { } capId)
        {
            if (e.Key == Key.Escape)
            {
                _capturingDockHotkeyId = null;
                _dockEditing = false;
                _dockRenderKey = "";
                RenderDockPage();
                e.Handled = true;
                return true;
            }
            if (e.Key is Key.Back or Key.Delete)
            {
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (next.FirstOrDefault(x => x.Id == capId) is { } found)
                {
                    found.Hotkey = "";
                    _capturingDockHotkeyId = null;
                    _dockEditing = false;
                    CommitDockItems(next);
                    FocusDockForKeyboard();
                }
                e.Handled = true;
                return true;
            }
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0
                && KeyToSingleHotkeyChar(e.Key) is { } keyChar)
            {
                var next = Settings.DockItems.Select(x => x.Copy()).ToList();
                if (next.FirstOrDefault(x => x.Id == capId) is { } found)
                {
                    foreach (var other in next)
                    {
                        if (other.Id != found.Id && DockItems.NormalizeHotkey(other.Hotkey) == keyChar)
                            other.Hotkey = "";
                    }
                    found.Hotkey = keyChar;
                    _capturingDockHotkeyId = null;
                    _dockEditing = false;
                    CommitDockItems(next);
                    FocusDockForKeyboard();
                }
                e.Handled = true;
                return true;
            }
            return true;
        }

        if (_dockEditing) return false;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return false;

        if (KeyToSingleHotkeyChar(e.Key) is { } launchChar
            && DockItems.MatchHotkey(Settings.DockItems, launchChar) is { } target)
        {
            bool forceAdmin = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            LaunchDockItem(target, forceAdmin ? true : null, collapseAfter: true);
            e.Handled = true;
            return true;
        }
        return false;
    }

    private static string? KeyToSingleHotkeyChar(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
        >= Key.A and <= Key.Z => ((char)('A' + (key - Key.A))).ToString(),
        _ => null
    };

    private FrameworkElement CreateDockTileIcon(ImageSource source, double size, bool customImage = false)
    {
        var image = new Image
        {
            Source = source,
            Width = size,
            Height = size,
            Stretch = customImage ? Stretch.UniformToFill : Stretch.Uniform
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        if (!customImage) return image;
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Look.Corner(7)),
            ClipToBounds = true,
            Child = image
        };
    }

    private Viewbox FallbackDockGlyph(double size) => new()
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
                    Data = Geometry.Parse("M 4,4 H 10 V 10 H 4 Z M 14,4 H 20 V 10 H 14 Z M 4,14 H 10 V 20 H 4 Z M 14,14 H 20 V 20 H 14 Z"),
                    Stroke = UI.Brush(Look.Secondary),
                    StrokeThickness = 1.65,
                    StrokeLineJoin = PenLineJoin.Round
                }
            }
        }
    };

    private static Viewbox CreateAdminShield(double size, Brush brush) => new()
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

    private static T? FindAncestor<T>(DependencyObject current) where T : DependencyObject
    {
        var node = current;
        while (node is not null)
        {
            if (node is T hit) return hit;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }
}
