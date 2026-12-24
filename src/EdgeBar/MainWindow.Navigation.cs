using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private PanelPage _page;

    internal PanelPage CurrentPage => PanelPages.Resolve(Settings, _page);
    internal bool IsMusicPage => CurrentPage == PanelPage.Music;
    internal bool IsMonitorPage => CurrentPage == PanelPage.Monitor;
    internal bool IsUsagePage => CurrentPage == PanelPage.Usage;
    internal bool IsShelfPage => CurrentPage == PanelPage.Clipboard;
    internal bool IsWeatherPage => CurrentPage == PanelPage.Weather;

    private void ApplyDefaultMusicPage()
    {
        var part = _hoverPart; _hoverPart = null;
        if (_dropping || _dockDropping) return;
        if (_keepPageOnOpen) return;
        PanelPage? hover = part is { Page: { } chosen } && PanelPages.Shown(Settings, chosen) ? chosen : null;
#if ENABLE_CLIPBOARD
        if (hover is not null && part!.Files && _hotkeyPage is null) _shelfFront = ShelfSide.Files;
#endif
        var agendaView = _hotkeyPage is null && PanelPages.Shown(Settings, PanelPage.Agenda) ? PointerAgendaView() : null;
        var wanted = _hotkeyPage ?? hover ?? (PanelPages.Shown(Settings, PanelPage.Clipboard) && OpensOnTransfer() ? PanelPage.Clipboard : (PanelPage?)null)
            ?? (PanelPages.Shown(Settings, PanelPage.Notices) && (PointerOnNotices() || PointerOnAgents()) ? PanelPage.Notices : (PanelPage?)null)
            ?? (agendaView is not null || PanelPages.Shown(Settings, PanelPage.Agenda) && PointerOnClock() ? PanelPage.Agenda : (PanelPage?)null)
            ?? PanelPages.Opening(Settings.DefaultPage) ?? _page;
        if (wanted == PanelPage.Agenda && agendaView is { } view) OpenAgendaFromStrip(view);
        if (wanted != _page && PanelPages.Shown(Settings, wanted)) SelectPage(wanted, remember: _hotkeyPage is not null);
#if ENABLE_CLIPBOARD
        if (IsShelfPage && (_shelfStale || ShelfContent.Children.Count > 0 && _shelfDetail is null && !ShelfRowsCurrent(files: true))) RenderShelf();
#endif
    }
    private bool PointerOnClock() => PointerOnPart(_compactClock);
    internal void SelectPage(PanelPage page, bool remember = true)
    {
        if (!PanelPages.Shown(Settings, page)) return;
        var before = CurrentPage;
        bool changed = before != page;
        if (changed) { CloseSourceMenu(); CloseDockMenu(); if (before == PanelPage.Music) ReleaseVolume(); PageToolTips.CloseWithin(PageContent(before)); if (before == PanelPage.Agenda) LeaveAgenda(); if (before == PanelPage.Notices) { CloseNoticeForm(); ResetNoticeSearch(); } }
        if (changed && _expanded && !_preview)
        {
            _hover.Stop(); _leave.Stop(); _pageSwitchHold.Stop(); _pageSwitchHold.Start();
        }
        if (remember) { Settings.LastPage = page; _app.PanelSettingsEdited(this); _app.PageChosen(this, page); }
        bool animate = changed && _expanded && !_preview && Animates;
        var from = PageContent(before);
        var picture = animate ? PageHandover.Capture(from) : null;
        var place = picture is null ? default : PageHandover.Place(from);
        if (page == PanelPage.Notices && changed && _expanded) NoticesPageShown();
        ShowPage(page, animatePage: changed && _expanded && !_preview);
        if (picture is not null)
        {
            bool back = Settings.PageOrder.IndexOf(page) < Settings.PageOrder.IndexOf(before);
            _handover.Send(picture, place, PageContent(page), back ? Handover.Back : Handover.Forward);
        }
        if (page == PanelPage.Notices && !changed && _expanded) NoticesPageShown();
    }
    internal void FollowPage(PanelPage page) { if (CurrentPage != page) SelectPage(page, remember: false); }
    private void ShowPageContent(PanelPage selected)
    {
        var next = PageContent(selected);
        if (next.Visibility == Visibility.Visible) return;
        foreach (var page in PanelPages.Order)
        {
            var previous = PageContent(page);
            if (previous.Visibility != Visibility.Visible) continue;
            previous.Visibility = Visibility.Collapsed;
            break;
        }
        next.Visibility = Visibility.Visible;
    }

    private FrameworkElement PageContent(PanelPage page) => page switch { PanelPage.Music => MusicContent, PanelPage.Monitor => MonitorContent, PanelPage.Clipboard => ShelfContent, PanelPage.Weather => WeatherContent, PanelPage.Devices => DevicesContent, PanelPage.Notices => NoticesContent, PanelPage.Agenda => AgendaContent, PanelPage.Dock => DockContent, _ => UsageContent };
    private void ShowPage(PanelPage page, bool animatePage)
    {
        _detailPopup?.Close(); _details = false; _page = page; _handover.Drop();
        if (page != PanelPage.Music) SyncMusicWash();
        ApplySettings(animatePage, pageOnly: true);
    }
    private void PanelWheel(object sender, MouseWheelEventArgs e)
    {
        if (Settings.MouseWheel == MouseWheelAction.None || !_expanded || _preview || _detailPopup is not null || ToolbarMenuOpen) return;
        if (Settings.MouseWheel == MouseWheelAction.Volume) { WheelVolume(e.Delta); e.Handled = true; return; }
        var shown = PanelPages.Visible(Settings);
        if (shown.Count < 2) return;
        int at = shown.ToList().IndexOf(CurrentPage);
        if (at < 0) return;
        int next = e.Delta > 0 ? at - 1 : at + 1;
        if (next < 0 || next >= shown.Count) return;
        SelectPage(shown[next]);
        e.Handled = true;
    }
    private int _wheelVolumeRest;
    private void WheelVolume(int delta)
    {
        if (Math.Sign(delta) != Math.Sign(_wheelVolumeRest)) _wheelVolumeRest = 0;
        _wheelVolumeRest += delta;
        int notches = _wheelVolumeRest / Mouse.MouseWheelDeltaForOneLine;
        if (notches == 0) return;
        _wheelVolumeRest -= notches * Mouse.MouseWheelDeltaForOneLine;
        Native.VolumeKeys.Press(notches > 0, Math.Abs(notches));
    }

    private void MusicPage_Click(object sender, RoutedEventArgs e) => SelectPage(PanelPage.Music);
    private void MonitorPage_Click(object sender, RoutedEventArgs e) => SelectPage(PanelPage.Monitor);
#if ENABLE_CLIPBOARD
    private void ShelfPage_Click(object sender, RoutedEventArgs e)
    {
        if (IsShelfPage && Settings.ShelfStacked() && _shelfDetail is null && _shelfEdit is null && !_dropping)
        {
            BringForward(ShelfFront == ShelfSide.Clipboard ? ShelfSide.Files : ShelfSide.Clipboard);
            return;
        }
        SelectPage(PanelPage.Clipboard);
    }
#endif
    private void DevicesPage_Click(object sender, RoutedEventArgs e) => SelectPage(PanelPage.Devices);
    private void AgendaPage_Click(object sender, RoutedEventArgs e) => SelectPage(PanelPage.Agenda);
    private void DockPage_Click(object sender, RoutedEventArgs e) => SelectPage(PanelPage.Dock);

    private void OpenSettingsForPage(PanelPage page)
        => _app.OpenSettingsPage(SettingsWindow.PageFor(page), page == PanelPage.Dock ? "Dock" : null);

    private void AttachIconSettingsRightClick()
    {
        foreach (var (button, page) in new[]
        {
            (AIUsageButton, PanelPage.Usage),
            (MusicPageButton, PanelPage.Music),
            (MonitorPageButton, PanelPage.Monitor),
            (ShelfPageButton, PanelPage.Clipboard),
            (WeatherPageButton, PanelPage.Weather),
            (DevicesPageButton, PanelPage.Devices),
            (NoticesPageButton, PanelPage.Notices),
            (AgendaPageButton, PanelPage.Agenda),
            (DockPageButton, PanelPage.Dock),
        })
        {
            var target = page;
            button.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenSettingsForPage(target); };
        }
        SettingsButton.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenSettingsForPage(CurrentPage); };
    }
    private PanelHeader _header = PanelHeader.For(36, 20);
    private PanelHeader SharedHeader()
    {
        var settings = Settings;
        double wanted = PanelPages.Size(settings, PanelPages.FirstVisible(settings)).Height;
        return PanelHeader.ForPanel(PageHeight(wanted, PanelFor(wanted)));
    }

    private void ApplyPageHeader(PanelHeader page)
    {
        var header = page.WithControlsOf(SharedHeader());
        bool gripBoundaryChanged = _header.Height != header.Height;
        _header = header;
        ToolbarRow.Height = new GridLength(header.Row);
        Toolbar.Height = header.Height;
        PageSwitch.Margin = new Thickness(header.Side, 0, 0, 0);
        FitPageButtons(header);
        foreach (var button in new[] { AIUsageButton, MonitorPageButton, MusicPageButton, ShelfPageButton, WeatherPageButton, DevicesPageButton, NoticesPageButton, AgendaPageButton, DockPageButton })
        {
            button.ApplyTemplate();
            if (button.Template?.FindName("Chrome", button) is Border chrome) chrome.CornerRadius = new CornerRadius(Look.Corner(PanelHeader.ButtonRadius));
        }
        PageCapsule.CornerRadius = new CornerRadius(Look.Corner(PanelHeader.ButtonRadius));
        SettingsButton.Height = header.SettingsHeight;
        ToolbarActions.Margin = new Thickness(0, 0, header.RightMargin, 0);
        PlaceClock();
        if (gripBoundaryChanged) UpdateGrips();
    }
    private void RenderPageSwitch()
    {
        if ((bool)GetValue(SuppressToolTipsProperty) != IsMusicPage)
        {
            SetValue(SuppressToolTipsProperty, IsMusicPage);
            foreach (var control in new FrameworkElement[] { AIUsageButton, MonitorPageButton, MusicPageButton, ShelfPageButton, WeatherPageButton, DevicesPageButton, NoticesPageButton, AgendaPageButton, DockPageButton, DockViewButton, DockAddButton, MediaSourceButton, ClockLabel })
                ToolTipService.SetIsEnabled(control, !IsMusicPage);
        }
        PageSwitch.Visibility = _details && IsUsagePage || IsShelfPage && ShelfHidesSwitch ? Visibility.Collapsed : Visibility.Visible;
        OrderPageButtons();
        if (!IsShelfPage) { ShelfToolbar.Visibility = Visibility.Collapsed; ShelfSearchButton.Visibility = Visibility.Collapsed; }
        if (CurrentPage != PanelPage.Notices) { NoticeToolbar.Visibility = Visibility.Collapsed; NoticeSearchButton.Visibility = Visibility.Collapsed; }
        foreach (var (button, page) in new[] { (AIUsageButton, PanelPage.Usage), (MusicPageButton, PanelPage.Music), (MonitorPageButton, PanelPage.Monitor), (ShelfPageButton, PanelPage.Clipboard), (WeatherPageButton, PanelPage.Weather), (DevicesPageButton, PanelPage.Devices), (NoticesPageButton, PanelPage.Notices), (AgendaPageButton, PanelPage.Agenda), (DockPageButton, PanelPage.Dock) })
            button.Foreground = UI.Brush(CurrentPage == page ? Look.Primary : Look.Secondary);
        UpdateShelfPageButton();
        UpdateNoticeBadge();
        PlaceClock();
        PlacePageCapsule();
        DockViewButton.Visibility = CurrentPage == PanelPage.Dock ? Visibility.Visible : Visibility.Collapsed;
        UpdateDockViewButton();
        DockAddButton.Visibility = CurrentPage == PanelPage.Dock ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(DockAddButton, Loc.S("mainwindow_navigation.add_app_to_dock"));
        bool hasAudioApps = (_app.AudioApps?.Apps.Count ?? 0) > 0;
        AudioMixerButton.Visibility = IsMusicPage && (_mediaTrack is not null && hasAudioApps || _musicMixerOpen) ? Visibility.Visible : Visibility.Collapsed;
        AudioMixerButton.Foreground = UI.Brush(_musicMixerOpen ? Look.Accent : Look.Secondary);
        AutomationProperties.SetName(AudioMixerButton, Loc.S("mainwindow_navigation.app_volume_mixer"));
        MediaSourceButton.Visibility = IsMusicPage && _mediaTrack is not null ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(MediaSourceButton, Loc.S("mainwindow_navigation.switch_playback_source"));
        MediaSourceLabel.Text = _mediaTrack is { } playing ? Loc.Label(playing.Source) : "";
        MediaSourcePin.Visibility = _pinnedMedia is not null && _pinnedMedia == _mediaTrack?.Id ? Visibility.Visible : Visibility.Collapsed;
        MediaSourceChevron.Visibility = _mediaTrack is not null && _mediaTracks.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }
}
