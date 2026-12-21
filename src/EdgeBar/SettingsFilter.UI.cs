using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private string _filterText = "";
    private bool _showingFilterResults;
    private bool _syncingFilterBox;
    private string? _pendingHighlightText;
    private TextBox? _filterBox;
    private TextBlock? _filterPlaceholder;
    private Button? _filterClearButton;
    private FrameworkElement? _activeFilterBanner;
    private static HashSet<int>? _allowedPageSet;
    private static HashSet<int> AllowedPageSet => _allowedPageSet ??= [.. PageOrder];

    internal static int PageFor(PanelPage page) => page switch
    {
        PanelPage.Usage => 3,
        PanelPage.Music => 5,
        PanelPage.Monitor => MonitorSettingsPage,
#if ENABLE_CLIPBOARD
        PanelPage.Clipboard => ShelfLayoutSettingsPage,
#else
        PanelPage.Clipboard => 2,
#endif
        PanelPage.Weather => WeatherSettingsPage,
        PanelPage.Devices => DevicesSettingsPage,
        PanelPage.Notices => NoticesSettingsPage,
        PanelPage.Agenda => AgendaSettingsPage,
        PanelPage.Dock => 2,
        _ => 0,
    };

    private static bool IsGroupStart(int page)
        => page is 0 or 3 or 5 or 7 or MonitorSettingsPage or ShelfLayoutSettingsPage or DevicesSettingsPage or NoticesSettingsPage or AgendaSettingsPage;

    private static string GroupNameFor(int page) => page switch
    {
        0 => Loc.S("settingsfilter_ui.basics"),
        3 => Loc.S("common.ai_usage"),
        MonitorSettingsPage => Loc.S("common.system_monitor"),
        ShelfLayoutSettingsPage => Loc.S("settingsfilter_ui.shelf"),
        DevicesSettingsPage => Loc.S("common.device_batteries"),
        NoticesSettingsPage => Loc.S("common.notices"),
        AgendaSettingsPage => Loc.S("common.planner"),
        5 => Loc.S("common.music"),
        _ => Loc.S("settingsfilter_ui.about"),
    };

    private static SettingsGroupKind GroupKindForPage(int page)
    {
        int groupStart = 0;
        foreach (int p in PageOrder)
        {
            if (IsGroupStart(p)) groupStart = p;
            if (p == page) break;
        }
        return groupStart switch
        {
            0 => SettingsGroupKind.Basics,
            3 => SettingsGroupKind.Usage,
            5 => SettingsGroupKind.Music,
            MonitorSettingsPage => SettingsGroupKind.Monitor,
            ShelfLayoutSettingsPage => SettingsGroupKind.Shelf,
            DevicesSettingsPage => SettingsGroupKind.Devices,
            NoticesSettingsPage => SettingsGroupKind.Notices,
            AgendaSettingsPage => SettingsGroupKind.Agenda,
            _ => SettingsGroupKind.About,
        };
    }

    private FrameworkElement BuildNavGroupHeader(int groupStartPage, bool isFirst, double topGap)
    {
        string color = _palette.GroupColor(GroupKindForPage(groupStartPage));
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(10, isFirst ? 2 : topGap, 0, 6),
        };
        header.Children.Add(new Border
        {
            Width = 3,
            Height = 12,
            CornerRadius = new CornerRadius(1.5),
            Background = UI.Brush(color),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
        });
        var label = TextLine(GroupNameFor(groupStartPage), 11.5, color, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(label);
        return header;
    }

    private Button BuildNavPageButton(int page, bool selected, Action onClick)
    {
        string color = _palette.GroupColor(GroupKindForPage(page));
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = NavigationIcon(page, color);
        if (!selected) icon.Opacity = 0.72;
        var label = TextLine(
            page == 7 ? "EdgeBar" : _pages[page],
            12.5,
            selected ? TextPrimary : TextSecondary,
            selected ? FontWeights.SemiBold : FontWeights.Normal);
        var line = new MarkedLine(icon, label, 10) { Margin = new Thickness(6, 0, 0, 0) };
        row.Children.Add(line);
        if (page == 7) { _updateBadge = UpdateBadge(); row.Children.Add(_updateBadge); }
        var button = new Button
        {
            Style = (Style)FindResource("SettingsNav"),
            Content = row,
            Margin = new Thickness(0, 0, 0, 4),
            Tag = selected ? "Selected" : null,
        };
        NavAccent.SetBrush(button, UI.Brush(color));
        button.Click += (_, _) => onClick();
        AutomationProperties.SetName(button, _pages[page]);
        return button;
    }

    private FrameworkElement BuildFilterBox()
    {
        var frame = new Border
        {
            Height = 30,
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 12, 10),
            BorderThickness = new Thickness(1),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsInput");
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsInputBorder");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var searchIcon = Stroke("M 5.5,1 A 4.5,4.5 0 1 1 5.49,1 M 9,9 L 12.5,12.5", 13, 13, TextTertiary);
        searchIcon.Margin = new Thickness(8, 0, 6, 0);
        searchIcon.IsHitTestVisible = false;
        grid.Children.Add(searchIcon);

        var inputHost = new Grid { VerticalAlignment = VerticalAlignment.Stretch };
        _filterPlaceholder = TextLine(Loc.S("settingsfilter_ui.filter_settings_2"), 12, TextTertiary);
        _filterPlaceholder.VerticalAlignment = VerticalAlignment.Center;
        _filterPlaceholder.IsHitTestVisible = false;
        _filterPlaceholder.Visibility = _filterText.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        _filterBox = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 12,
            FontFamily = SettingsFont(UiFontRole.Panel),
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 0, 2, 0),
        };
        _filterBox.SetResourceReference(Control.ForegroundProperty, "SettingsTextPrimary");
        _filterBox.SetResourceReference(TextBox.CaretBrushProperty, "SettingsAccent");
        AutomationProperties.SetName(_filterBox, Loc.S("settingsfilter_ui.filter_settings"));
        AutomationProperties.SetAutomationId(_filterBox, "SettingsFilterBox");

        inputHost.Children.Add(_filterPlaceholder);
        inputHost.Children.Add(_filterBox);
        Grid.SetColumn(inputHost, 1);
        grid.Children.Add(inputHost);

        var clearIcon = Stroke("M 1.5,1.5 L 8.5,8.5 M 8.5,1.5 L 1.5,8.5", 10, 10, TextSecondary);
        _filterClearButton = new Button
        {
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)FindResource("SettingsButton"),
            Content = clearIcon,
            ToolTip = Loc.S("settingsfilter_ui.clear_filter"),
            Visibility = _filterText.Length > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        AutomationProperties.SetName(_filterClearButton, Loc.S("settingsfilter_ui.clear_filter"));
        _filterClearButton.Click += (_, _) => ClearFilter(focusBox: true);
        Grid.SetColumn(_filterClearButton, 2);
        grid.Children.Add(_filterClearButton);

        _syncingFilterBox = true;
        try { _filterBox.Text = _filterText; }
        finally { _syncingFilterBox = false; }

        _filterBox.GotKeyboardFocus += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty, "SettingsAccent");
        _filterBox.LostKeyboardFocus += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty, "SettingsInputBorder");
        _filterBox.TextChanged += (_, _) =>
        {
            if (_syncingFilterBox || _filterBox is null) return;
            _filterText = _filterBox.Text;
            if (_filterPlaceholder is not null) _filterPlaceholder.Visibility = _filterText.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_filterClearButton is not null) _filterClearButton.Visibility = _filterText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            OnFilterTextChanged();
        };
        _filterBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                var hits = SettingsFilter.Match(SettingsFilter.DefaultCatalog, _filterText, AllowedPageSet);
                if (hits.Count > 0)
                {
                    var top = hits[0].Item;
                    _showingFilterResults = false;
                    _pendingHighlightText = Loc.T(top.TitleZh, top.TitleEn);
                    ShowPage(top.PageId);
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.Escape && _filterText.Length > 0)
            {
                ClearFilter(focusBox: false);
                e.Handled = true;
            }
        };

        frame.Child = grid;
        return frame;
    }

    internal void OpenPageFromOutside(int page, string? highlightTerm = null)
    {
        using (OwnFonts())
        {
            _showingFilterResults = false;
            _filterText = "";
            if (_filterBox is not null)
            {
                _syncingFilterBox = true;
                try { _filterBox.Text = ""; }
                finally { _syncingFilterBox = false; }
            }
            if (_filterPlaceholder is not null) _filterPlaceholder.Visibility = Visibility.Visible;
            if (_filterClearButton is not null) _filterClearButton.Visibility = Visibility.Collapsed;
            _pendingHighlightText = highlightTerm;
            ShowPageCore(page);
        }
    }

    private void ClearFilter(bool focusBox)
    {
        _filterText = "";
        _showingFilterResults = false;
        _pendingHighlightText = null;
        if (_filterBox is not null)
        {
            _syncingFilterBox = true;
            try { _filterBox.Text = ""; }
            finally { _syncingFilterBox = false; }
        }
        if (_filterPlaceholder is not null) _filterPlaceholder.Visibility = Visibility.Visible;
        if (_filterClearButton is not null) _filterClearButton.Visibility = Visibility.Collapsed;
        ShowPage(_page);
        if (focusBox) _filterBox?.Focus();
    }

    private void FocusFilterBox()
    {
        if (_filterBox is null) return;
        _filterBox.Focus();
        _filterBox.SelectAll();
    }

    private void OnFilterTextChanged()
    {
        if (string.IsNullOrWhiteSpace(_filterText))
        {
            _showingFilterResults = false;
            _pendingHighlightText = null;
            ShowPage(_page);
            return;
        }
        _showingFilterResults = true;
        ShowFilterResults(preserveFilterFocus: true);
    }

    private void RenderNavigation(int selectedPage)
    {
        _navigation.Children.Clear();
        bool filtering = !string.IsNullOrWhiteSpace(_filterText);
        if (!filtering)
        {
            foreach (int i in PageOrder)
            {
                if (IsGroupStart(i))
                    _navigation.Children.Add(BuildNavGroupHeader(i, isFirst: i == 0, topGap: 20));
                int target = i;
                bool selected = selectedPage == i;
                var button = BuildNavPageButton(i, selected, () => ShowPage(target));
                _navigation.Children.Add(button);
                if (selected) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (button.IsLoaded) button.BringIntoView(); });
            }
            return;
        }

        var tokens = SettingsFilter.Tokens(_filterText);
        var hits = SettingsFilter.Match(SettingsFilter.DefaultCatalog, _filterText, AllowedPageSet);
        var matchedPages = hits.Select(h => h.Item.PageId).ToHashSet();
        foreach (int i in PageOrder)
        {
            if (SettingsFilter.MatchesText(_pages[i], tokens)) matchedPages.Add(i);
        }

        var resultsIcon = Stroke("M 5.5,1 A 4.5,4.5 0 1 1 5.49,1 M 9,9 L 12.5,12.5", 14, 14, _showingFilterResults ? TextPrimary : TextSecondary);
        var resultsLabel = TextLine(
            Loc.S("settingsfilter_ui.results", hits.Count),
            12.5,
            _showingFilterResults ? TextPrimary : TextSecondary,
            _showingFilterResults ? FontWeights.Medium : FontWeights.Normal);
        var resultsRow = new StackPanel { Orientation = Orientation.Horizontal };
        resultsRow.Children.Add(new MarkedLine(resultsIcon, resultsLabel, 10));
        var resultsBtn = new Button
        {
            Style = (Style)FindResource("SettingsNav"),
            Content = resultsRow,
            Margin = new Thickness(0, 0, 0, 10),
            Tag = _showingFilterResults ? "Selected" : null,
        };
        resultsBtn.Click += (_, _) => ShowFilterResults(preserveFilterFocus: false);
        _navigation.Children.Add(resultsBtn);

        if (matchedPages.Count == 0)
        {
            var none = TextLine(Loc.S("settingsfilter_ui.no_matching_settings"), 12, TextTertiary);
            none.Margin = new Thickness(12, 8, 12, 0);
            none.TextWrapping = TextWrapping.Wrap;
            _navigation.Children.Add(none);
            return;
        }

        int pendingGroup = -1;
        bool addedAnyGroup = false;
        foreach (int i in PageOrder)
        {
            if (IsGroupStart(i)) pendingGroup = i;
            if (!matchedPages.Contains(i)) continue;
            if (pendingGroup >= 0)
            {
                _navigation.Children.Add(BuildNavGroupHeader(pendingGroup, isFirst: !addedAnyGroup, topGap: 14));
                pendingGroup = -1;
                addedAnyGroup = true;
            }
            int target = i;
            bool selected = !_showingFilterResults && selectedPage == i;
            var button = BuildNavPageButton(i, selected, () =>
            {
                _showingFilterResults = false;
                _pendingHighlightText = _filterText.Trim();
                ShowPage(target);
            });
            _navigation.Children.Add(button);
        }
    }

    private void ShowFilterResults(bool preserveFilterFocus)
    {
        using (OwnFonts())
        {
            if (!preserveFilterFocus) RememberFocus();
            WatchThemeFolder(false);
            _sourceTestCancellation?.Cancel();
            EndAppDrag(false, false);
            _appRowMotionVersions.Clear();
            _sourceRows.Clear();
            _appRows = null;
            _refreshSensors = null;
            _aboutUpdateView = null;
            _activeFilterBanner = null;
            if (_preview) { _preview = false; _app.PreviewPanel.Preview(false); }

            _showingFilterResults = true;
            RenderNavigation(_page);
            _content.Children.Clear();
            _scroll.ScrollToTop();

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
            var clearBtn = ActionButton(Loc.S("settingsfilter_ui.clear_filter"), () => ClearFilter(focusBox: true));
            clearBtn.FontSize = 11;
            DockPanel.SetDock(clearBtn, Dock.Right);
            head.Children.Add(clearBtn);
            head.Children.Add(TextLine(Loc.S("settingsfilter_ui.filter_settings"), 24, TextPrimary, FontWeights.SemiBold));
            _content.Children.Add(head);

            string trimmed = _filterText.Trim();
            var hits = SettingsFilter.Match(SettingsFilter.DefaultCatalog, trimmed, AllowedPageSet);
            if (hits.Count == 0)
            {
                var empty = new StackPanel { Margin = new Thickness(0, 20, 0, 20), HorizontalAlignment = HorizontalAlignment.Center };
                var msg = TextLine(
                    Loc.S("settingsfilter_ui.no_settings_match", trimmed),
                    13, TextSecondary);
                msg.HorizontalAlignment = HorizontalAlignment.Center;
                var resetBtn = ActionButton(Loc.S("settingsfilter_ui.clear_filter"), () => ClearFilter(focusBox: true));
                resetBtn.Margin = new Thickness(0, 12, 0, 0);
                resetBtn.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(msg);
                empty.Children.Add(resetBtn);
                Group(empty);
                return;
            }

            var pageOrderIndex = PageOrder.Select((p, idx) => (p, idx)).ToDictionary(x => x.p, x => x.idx);
            var grouped = hits
                .GroupBy(h => h.Item.PageId)
                .OrderByDescending(g => g.Max(h => h.Score))
                .ThenBy(g => pageOrderIndex.GetValueOrDefault(g.Key, int.MaxValue));

            foreach (var group in grouped)
            {
                int pageId = group.Key;
                var first = group.First().Item;
                string heading = Loc.T(first.GroupZh, first.GroupEn) + " · " + (pageId >= 0 && pageId < _pages.Length ? _pages[pageId] : Loc.T(first.PageZh, first.PageEn));
                var openPage = ActionButton(Loc.S("settingsfilter_ui.open_page"), () =>
                {
                    _showingFilterResults = false;
                    _pendingHighlightText = trimmed;
                    ShowPage(pageId);
                });
                string groupColor = _palette.GroupColor(GroupKindForPage(pageId));
                SectionTitle(heading, openPage, accentColor: groupColor);

                var rows = new List<FrameworkElement>();
                foreach (var hit in group)
                {
                    var item = hit.Item;
                    string itemTitle = Loc.T(item.TitleZh, item.TitleEn);
                    var inner = new Grid();
                    inner.ColumnDefinitions.Add(new ColumnDefinition());
                    inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    text.Children.Add(TextLine(itemTitle, 13, TextPrimary, FontWeights.SemiBold));
                    string pageSub = Loc.T(item.GroupZh, item.GroupEn) + " / " + (pageId >= 0 && pageId < _pages.Length ? _pages[pageId] : Loc.T(item.PageZh, item.PageEn));
                    var subRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
                    subRow.Children.Add(new Border
                    {
                        Width = 6,
                        Height = 6,
                        CornerRadius = new CornerRadius(3),
                        Background = UI.Brush(groupColor),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 6, 0),
                    });
                    var sub = TextLine(pageSub, 11, TextTertiary);
                    sub.VerticalAlignment = VerticalAlignment.Center;
                    subRow.Children.Add(sub);
                    text.Children.Add(subRow);
                    inner.Children.Add(text);

                    var arrow = TextLine("→", 13, TextTertiary);
                    arrow.VerticalAlignment = VerticalAlignment.Center;
                    arrow.Margin = new Thickness(12, 0, 0, 0);
                    Grid.SetColumn(arrow, 1);
                    inner.Children.Add(arrow);

                    var btn = new Button
                    {
                        Style = (Style)FindResource("SettingsButton"),
                        Content = inner,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(8, 10, 8, 10),
                        Margin = new Thickness(-8, 2, -8, 2),
                    };
                    int targetPage = pageId;
                    string highlight = itemTitle;
                    btn.Click += (_, _) =>
                    {
                        _showingFilterResults = false;
                        _pendingHighlightText = highlight;
                        ShowPage(targetPage);
                    };
                    rows.Add(btn);
                }
                Group([.. rows]);
            }

            if (_content.Children[^1] is Border lastGroup)
                lastGroup.Margin = new Thickness(lastGroup.Margin.Left, lastGroup.Margin.Top, lastGroup.Margin.Right, 0);
            if (!preserveFilterFocus) RestoreFocus();
        }
    }

    private FrameworkElement BuildActiveFilterBanner()
    {
        var bar = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 7, 8, 7),
            Margin = new Thickness(0, 0, 0, 18),
            BorderThickness = new Thickness(1),
        };
        bar.SetResourceReference(Border.BackgroundProperty, "SettingsInput");
        bar.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");

        var dock = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var back = ActionButton(Loc.S("settingsfilter_ui.all_results"), () => ShowFilterResults(preserveFilterFocus: false));
        back.Padding = new Thickness(8, 3, 8, 3);
        back.FontSize = 11.5;
        var clear = ActionButton(Loc.S("settingsfilter_ui.clear"), () => ClearFilter(focusBox: false));
        clear.Padding = new Thickness(8, 3, 8, 3);
        clear.FontSize = 11.5;
        actions.Children.Add(back);
        actions.Children.Add(clear);
        DockPanel.SetDock(actions, Dock.Right);
        dock.Children.Add(actions);

        var label = TextLine(
            Loc.S("settingsfilter_ui.filter", _filterText.Trim()),
            12, TextSecondary);
        label.VerticalAlignment = VerticalAlignment.Center;
        dock.Children.Add(label);

        bar.Child = dock;
        _activeFilterBanner = bar;
        return bar;
    }

    private void ApplyPendingHighlight()
    {
        string? term = _pendingHighlightText;
        _pendingHighlightText = null;
        if (string.IsNullOrWhiteSpace(term)) term = string.IsNullOrWhiteSpace(_filterText) ? null : _filterText.Trim();
        if (term is null) return;

        var tokens = SettingsFilter.Tokens(term);
        if (tokens.Count == 0) return;

        int pageSnapshot = _page;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (!IsLoaded || _showingFilterResults || _page != pageSnapshot) return;
            var target = FindBestHighlightTarget(tokens);
            if (target is null) return;

            target.BringIntoView(new Rect(-8, -12, target.ActualWidth + 16, target.ActualHeight + 24));
            HighlightElement(target);
        });
    }

    private FrameworkElement? FindBestHighlightTarget(IReadOnlyList<string> tokens)
    {
        FrameworkElement? fallbackSection = null;
        for (int i = 1; i < _content.Children.Count; i++)
        {
            var child = _content.Children[i];
            if (ReferenceEquals(child, _activeFilterBanner)) continue;

            if (child is Grid sectionHeader && sectionHeader.Height == SectionTitleHeight)
            {
                if (fallbackSection is null && SettingsFilter.MatchesText(ExtractText(sectionHeader), tokens))
                    fallbackSection = sectionHeader;
                continue;
            }

            if (child is Border groupBorder && groupBorder.Child is Panel groupPanel)
            {
                foreach (var row in groupPanel.Children.OfType<FrameworkElement>())
                {
                    if (row is Border { Height: 1 }) continue;
                    if (SettingsFilter.MatchesText(ExtractText(row), tokens)) return row;
                }
            }
            else if (child is FrameworkElement fe && SettingsFilter.MatchesText(ExtractText(fe), tokens))
            {
                return fe;
            }
        }
        return fallbackSection;
    }

    private static string ExtractText(DependencyObject root)
    {
        var sb = new System.Text.StringBuilder();
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is TextBlock tb && !string.IsNullOrEmpty(tb.Text)) sb.Append(' ').Append(tb.Text);
            else if (node is ContentControl { Content: string text } && !string.IsNullOrEmpty(text)) sb.Append(' ').Append(text);
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = count - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
        return sb.ToString();
    }

    private void HighlightElement(FrameworkElement element)
    {
        var accent = (Color)ColorConverter.ConvertFromString(_palette.Accent);
        var from = Color.FromArgb(62, accent.R, accent.G, accent.B);
        var to = Color.FromArgb(0, accent.R, accent.G, accent.B);
        var anim = new ColorAnimation(from, to, TimeSpan.FromMilliseconds(1400))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };

        if (element is Panel panel && (panel.Background is null || panel.Background is SolidColorBrush pb && pb.Color.A == 0))
        {
            var brush = new SolidColorBrush(from);
            panel.Background = brush;
            anim.Completed += (_, _) => { if (ReferenceEquals(panel.Background, brush)) panel.Background = Brushes.Transparent; };
            brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
        }
        else if (element is Border border && (border.Background is null || border.Background is SolidColorBrush bb && bb.Color.A == 0))
        {
            var brush = new SolidColorBrush(from);
            border.Background = brush;
            anim.Completed += (_, _) => { if (ReferenceEquals(border.Background, brush)) border.Background = Brushes.Transparent; };
            brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
        }
    }
}
