using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private FrameworkElement MusicChoice<T>(string title, T selected, (T Value, string Label)[] options, Action<T> change, bool enabled = true, bool keepPreview = false, string? help = null, double width = 292, string? group = null, bool onCard = false) where T : notnull
    {
        var strip = new UniformGrid { Columns = options.Length, Width = width, IsEnabled = enabled };
        if (keepPreview) KeepPreview(strip);
        foreach (var option in options)
        {
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = option.Label, GroupName = group ?? title, IsChecked = EqualityComparer<T>.Default.Equals(option.Value, selected) };
            AutomationProperties.SetName(choice, title + " " + option.Label); choice.Checked += (_, _) => change(option.Value); strip.Children.Add(choice);
        }
        var segments = SegmentBorder(strip, onCard); segments.IsEnabled = enabled;
        return Row(title, segments, help: help is null ? null : () => help);
    }
    private Grid? _styleOptions;
    private void ShowStyleOptions(CompactStyle style, CompactStyle? previous)
    {
        if (_styleOptions is not { } host) return;
        var incoming = Collect(() => { StyleOptions(style); CollapsedSizeOptions(style); });
        SwapOptions(host, incoming, previous is { } from && from != style ? (style > from ? 1 : -1) : 0);
    }
    private static void SwapOptions(Grid host, FrameworkElement incoming, int direction)
    {
        var outgoing = host.Children.OfType<FrameworkElement>().LastOrDefault();
        double width = host.ActualWidth;
        if (outgoing is null || direction == 0 || width <= 0 || !Soft.Enabled)
        { host.Children.Clear(); host.Children.Add(incoming); return; }
        foreach (var leaving in host.Children.OfType<FrameworkElement>().Where(child => child != outgoing).ToList()) host.Children.Remove(leaving);
        host.ClipToBounds = true; outgoing.IsHitTestVisible = false; host.Children.Add(incoming);
        var leave = outgoing.RenderTransform as TranslateTransform ?? new TranslateTransform(); outgoing.RenderTransform = leave;
        var enter = new TranslateTransform(direction * width, 0); incoming.RenderTransform = enter;
        DoubleAnimation Slide(double to) => new(to, TimeSpan.FromMilliseconds(300)) { EasingFunction = Soft.Out };
        var leaveMotion = Slide(-direction * width); leaveMotion.Completed += (_, _) => host.Children.Remove(outgoing);
        var enterMotion = Slide(0); enterMotion.Completed += (_, _) => { if (host.Children.Count == 1) host.ClipToBounds = false; };
        leave.BeginAnimation(TranslateTransform.XProperty, leaveMotion); enter.BeginAnimation(TranslateTransform.XProperty, enterMotion);
    }
    private FrameworkElement LineOpensRow()
    {
        var title = Loc.S("settingsmusic.opens");
        var options = new UniformGrid { Columns = 3, Width = 324 };
        foreach (var (opens, label) in new[] { (IndicatorOpens.Panel, Loc.S("settingsmusic.panel")), (IndicatorOpens.Capsule, StyleName(CompactStyle.Capsule)), (IndicatorOpens.Notch, StyleName(CompactStyle.Notch)) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "LineOpens", IsChecked = S.LineOpens == opens };
            AutomationProperties.SetName(option, title + " · " + label); option.Checked += (_, _) => Change(s => s.LineOpens = opens); options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options), help: () => Loc.S("settingsmusic.the_indicator_first_turns_into_the"));
    }
    private void StyleOptions(CompactStyle style)
    {
        SectionTitle(Loc.S("settingsmusic.content") + StyleName(style));
        if (style == CompactStyle.Line)
        {
            Group(Toggle(Loc.S("settingsmusic.show_playback_progress"), S.MusicIndicatorProgress, v => Change(s => s.MusicIndicatorProgress = v)));
            SectionTitle(Loc.S("settingsmusic.opening") + StyleName(style));
            Group(LineOpensRow());
            return;
        }
        var rows = new StackPanel();
        _partOptions.Clear();
        foreach (var part in S.CompactOrder(style))
        {
#if !ENABLE_CLIPBOARD
            if (part == CompactPart.Transfer) continue;
#endif
            rows.Children.Add(part switch { CompactPart.Clock => ClockRow(style, rows), _ => PartRow(style, part, rows) });
        }
        UpdateDividers(rows);
        Group(rows);
    }

    private const double PartRowHeight = 44, PartHandleWidth = 40;
    private readonly HashSet<CompactPart> _openParts = [];
    private readonly List<(Border Row, Border Options, Button Arrow)> _partOptions = [];
    private Border PartRow(CompactStyle style, CompactPart part, StackPanel rows)
    {
        bool notch = style == CompactStyle.Notch;
        var (title, shown, help) = part switch
        {
            CompactPart.Rings => (Loc.S("settingsmusic.quota_rings"), S.ShowsSummary(style), null),
            CompactPart.Equalizer => (Loc.S("settingsmusic.equalizer"), S.ShowsEqualizer(style), null),
            CompactPart.Music => (Loc.S("settingsmusic.music_now_playing"), S.ShowsMusic(style),
                Loc.S("settingsmusic.dragging_moves_only_the_title_or")),
            CompactPart.Transfer => (Loc.S("common.file_transfer"), style == CompactStyle.Notch ? S.NotchTransfer : S.CapsuleTransfer,
                Loc.S("settingsmusic.shows_how_many_files_the_file")),
            CompactPart.Weather => (Loc.S("common.weather"), S.ShowsWeather(style), null),
            CompactPart.Devices => (Loc.S("common.device_batteries"), S.ShowsDevices(style), null),
            CompactPart.Notices => (Loc.S("common.notices"), style == CompactStyle.Notch ? S.NotchNotices : S.CapsuleNotices,
                Loc.S("settingsmusic.on_notices_are_received_and_shown")),
            CompactPart.Agenda => (Loc.S("common.planner"), style == CompactStyle.Notch ? S.NotchAgenda : S.CapsuleAgenda, null),
            CompactPart.Dock => ("Dock", style == CompactStyle.Notch ? S.NotchDock : S.CapsuleDock, Loc.S("settingsmusic.compact_dock_help")),
            _ => (Loc.S("common.system_monitor"), S.ShowsMonitor(style), null)
        };
        void Show(bool on) => Change(s =>
        {
            switch (part)
            {
                case CompactPart.Rings: if (notch) s.NotchSummary = on; else s.CapsuleSummary = on; break;
                case CompactPart.Music: if (notch) s.NotchMusic = on; else s.CapsuleMusic = on; break;
                case CompactPart.Equalizer: if (notch) s.NotchEqualizer = on; else s.CapsuleEqualizer = on; break;
                case CompactPart.Transfer: if (notch) s.NotchTransfer = on; else s.CapsuleTransfer = on; break;
                case CompactPart.Weather: if (notch) s.NotchWeather = on; else s.CapsuleWeather = on; break;
                case CompactPart.Devices: if (notch) s.NotchDevices = on; else s.CapsuleDevices = on; break;
                case CompactPart.Notices: if (notch) s.NotchNotices = on; else s.CapsuleNotices = on; break;
                case CompactPart.Agenda: if (notch) s.NotchAgenda = on; else s.CapsuleAgenda = on; break;
                case CompactPart.Dock: if (notch) s.NotchDock = on; else s.CapsuleDock = on; break;
                default: if (notch) s.NotchMonitor = on; else s.CapsuleMonitor = on; break;
            }
        });
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        var label = SettingLabel(title, help is null ? null : () => help); Grid.SetColumn(label, 1); row.Children.Add(label);
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = shown, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title); toggle.Checked += (_, _) => Show(true); toggle.Unchecked += (_, _) => Show(false);
        Grid.SetColumn(toggle, 2); row.Children.Add(toggle);
        AttachPartDrag(handle, title, style, rows);
        return new Border { Child = row, Height = PartRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = part, RenderTransform = new TranslateTransform() };
    }
    private void AttachPartDrag(Border handle, string name, CompactStyle style, StackPanel rows) => AttachDrag(handle, name, () => rows, PartRowHeight, list =>
    {
        var order = list.Children.OfType<Border>().Where(b => b.Tag is CompactPart).Select(b => (CompactPart)b.Tag).ToArray();
        Change(s => s.SetCompactOrder(style, order));
    }, ClosePartOptions);
    private void ClosePartOptions()
    {
        _openParts.Clear();
        foreach (var (row, options, arrow) in _partOptions) { options.Visibility = Visibility.Collapsed; PointArrow(arrow, false); row.Height = PartRowHeight; }
    }
    private Border OptionsPartRow(CompactStyle style, CompactPart part, StackPanel rows, string title, string arrowName, bool shown, Action<bool> turn, FrameworkElement content, Thickness? padding = null)
    {
        var options = padding is { } card ? new Border { Background = UI.Brush(Inset), CornerRadius = new CornerRadius(10), Padding = card, Margin = new Thickness(0, 0, 0, 12), Child = content }
            : SubPanel(content, margin: new Thickness(10, 2, 0, 10), padding: new Thickness(12, 4, 10, 6));
        void Enable(bool on) { options.IsEnabled = on; options.Opacity = on ? 1 : .45; }
        Enable(shown);
        Button arrow = null!;
        Border item = null!;
        void Show(bool open)
        {
            if (open) _openParts.Add(part); else _openParts.Remove(part);
            options.Visibility = open ? Visibility.Visible : Visibility.Collapsed; PointArrow(arrow, open);
            item.Height = open ? double.NaN : PartRowHeight;
        }
        arrow = ChevronButton(arrowName, () => Show(!_openParts.Contains(part)));
        arrow.Margin = new Thickness(2, 0, 0, 0);
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(SettingLabel(title)); heading.Children.Add(arrow);
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = shown, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => { turn(true); Enable(true); }; toggle.Unchecked += (_, _) => { turn(false); Enable(false); };
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(PartRowHeight) }); row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
        row.Children.Add(handle);
        Grid.SetColumn(heading, 1); row.Children.Add(heading);
        Grid.SetColumn(toggle, 2); row.Children.Add(toggle);
        Grid.SetRow(options, 1); if (padding is null) Grid.SetColumn(options, 1); Grid.SetColumnSpan(options, padding is null ? 2 : 3); row.Children.Add(options);
        row.MouseLeftButtonDown += (_, e) => { if (e.GetPosition(row).Y >= PartRowHeight) return; Show(!_openParts.Contains(part)); e.Handled = true; };
        AttachPartDrag(handle, title, style, rows);
        item = new Border { Child = row, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0), Tag = part, RenderTransform = new TranslateTransform() };
        _partOptions.Add((item, options, arrow));
        Show(_openParts.Contains(part));
        return item;
    }
    private void QuotaRingSection()
    {
        SectionTitle(Loc.S("settingsmusic.quota_display"));
        var letters = Toggle(Loc.S("settingsmusic.letter_in_the_rings"), S.QuotaRingLetters, v => Change(s => s.QuotaRingLetters = v),
            help: Loc.S("settingsmusic.shows_the_first_letter_of_the"));
        var detail = new Border { Child = QuotaDetailRow() };
        void SetStyle(QuotaRingStyle style)
        {
            Change(s =>
            {
                s.QuotaRingStyle = style;
                if (style == QuotaRingStyle.None && !s.QuotaRingNames && !s.QuotaRingLabels && !s.QuotaRingFigures && !s.QuotaRingResets) s.QuotaRingNames = s.QuotaRingFigures = true;
            });
            letters.Visibility = S.ShowsQuotaRings ? Visibility.Visible : Visibility.Collapsed;
            using (OwnFonts())
            {
                detail.Child = QuotaDetailRow();
                foreach (var entry in S.Apps) RefreshAppRow(entry.InstanceId);
            }
        }
        GroupShown(MusicChoice(Loc.S("settingsmusic.ring_style"), S.QuotaRingStyle, [(QuotaRingStyle.Single, Loc.S("settingsmusic.single")), (QuotaRingStyle.Nested, Loc.S("settingsmusic.nested")), (QuotaRingStyle.None, Loc.S("settingsmusic.none"))],
                SetStyle,
                help: Loc.S("settingsmusic.single_one_ring_per_app_showing"), width: 300),
            MusicChoice(Loc.S("settingsmusic.used_or_left"), S.QuotaRingRemaining, [(false, Loc.S("settingsmusic.used")), (true, Loc.S("settingsmusic.left"))],
                v => Change(s => s.QuotaRingRemaining = v), help: Loc.S("settingsmusic.used_shows_the_share_used_the"), width: 200),
            letters, detail);
        letters.Visibility = S.ShowsQuotaRings ? Visibility.Visible : Visibility.Collapsed;
    }
    private Grid QuotaDetailRow()
    {
        var chips = new StackPanel { Orientation = Orientation.Horizontal };
        string title = S.ShowsQuotaRings ? Loc.S("settingsmusic.beside_the_rings") : Loc.S("settingsmusic.words_shown");
        void Add(string name, bool value, Action<AppSettings, bool> save)
        {
            var chip = new ToggleButton { Style = (Style)FindResource("SettingsPickChip"), Content = new BrowserLabel { Text = name, VerticalAlignment = VerticalAlignment.Center },
                IsChecked = value, Margin = new Thickness(chips.Children.Count == 0 ? 0 : 8, 0, 0, 0) };
            AutomationProperties.SetName(chip, title + Loc.S("common.text_7") + name);
            void Set(bool on)
            {
                if (!on && !S.ShowsQuotaRings && chips.Children.OfType<ToggleButton>().All(other => other.IsChecked != true)) { chip.IsChecked = true; return; }
                bool before = S.ShowsQuotaDetails;
                Change(s => save(s, on));
                if (before != S.ShowsQuotaDetails) foreach (var entry in S.Apps) RefreshAppRow(entry.InstanceId);
            }
            chip.Checked += (_, _) => Set(true); chip.Unchecked += (_, _) => Set(false);
            chips.Children.Add(chip);
        }
        Add(Loc.S("common.name"), S.QuotaRingNames, (s, on) => s.QuotaRingNames = on);
        Add(Loc.S("settingsmusic.quota_label"), S.QuotaRingLabels, (s, on) => s.QuotaRingLabels = on);
        Add(Loc.S("settingsmusic.figure"), S.QuotaRingFigures, (s, on) => s.QuotaRingFigures = on);
        Add(Loc.S("settingsmusic.reset_time"), S.QuotaRingResets, (s, on) => s.QuotaRingResets = on);
        return Row(title, chips);
    }
    private StackPanel ColorSwatches(string group, string label, ClockColor selected, string custom, Brush theme, Action<ClockColor, string> save)
    {
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        ClockColor[] order = [ClockColor.White, ClockColor.Amber, ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime, ClockColor.Custom, ClockColor.Cover];
        foreach (var color in order)
        {
            string name = ColorName(color);
            var swatch = new RadioButton { Style = (Style)FindResource("SettingsClockSwatch"), GroupName = group, IsChecked = selected == color,
                Background = SwatchFill(color), ToolTip = name, Margin = new Thickness(swatches.Children.Count == 0 ? 0 : 6, 0, 0, 0) };
            AutomationProperties.SetName(swatch, label + name);
            swatch.Checked += (_, _) => save(color, custom);
            if (color == ClockColor.Cover) swatch.Content = MusicVisuals.Icon("music", 13, UI.Brush(SwatchInk(SampleCover)));
            if (color == ClockColor.Custom)
            {
                swatch.Content = Pencil(ClockFace.Parse(custom));
                AttachClockPicker(swatch, () => custom, ClockColors.DefaultCustom, value =>
                {
                    custom = value; save(ClockColor.Custom, value);
                    swatch.Background = SwatchFill(ClockColor.Custom); swatch.Content = Pencil(ClockFace.Parse(value));
                });
            }
            swatches.Children.Add(swatch);
        }
        return swatches;
        Brush SwatchFill(ClockColor color) => color switch
        {
            ClockColor.Custom => ClockFace.Fill([ClockFace.Parse(custom)]),
            ClockColor.Cover => ClockFace.Fill([SampleCover]),
            ClockColor.White => theme,
            _ => ClockFace.Fill([PanelTheme.Readable(ClockFace.Preset(color))])
        };
    }
    private void MusicStyle()
    {
        SectionTitle(Loc.S("common.general"));
        var pageBars = SliderRow(Loc.S("settingsmusic.expanded_equalizer_length"), S.MusicEqualizerBars, CompactMusicLayout.MinimumBars, CompactMusicLayout.MaximumBars, 1, Loc.S("settingsmusic.bars"),
            v => Change(s => s.MusicEqualizerBars = (int)v, PanelRefresh.MusicPage));
        pageBars.IsEnabled = S.MusicPage;
        Group(MusicChoice(Loc.S("settingsmusic.equalizer_mode"), S.EqualizerMode, [(EqualizerMode.Flow, Loc.S("settingsmusic.flow")), (EqualizerMode.Spectrum, Loc.S("settingsmusic.spectrum"))],
                v => Change(s => s.EqualizerMode = v), help: Loc.S("settingsmusic.flow_the_rise_and_fall_of")),
            Row(Loc.S("settingsmusic.equalizer_color"), ColorSwatches("EqualizerColor", Loc.S("settingsmusic.equalizer_color_2"), S.EqualizerColor, S.EqualizerCustomColor,
                UI.Brush(PanelTheme.Hex("equalizer")), (chosen, custom) => Change(s => { s.EqualizerColor = chosen; s.EqualizerCustomColor = custom; }))),
            SliderRow(Loc.S("settingsmusic.collapsed_equalizer_length"), S.EqualizerBars, CompactMusicLayout.MinimumBars, CompactMusicLayout.MaximumBars, 1, Loc.S("settingsmusic.bars"),
                v => Change(s => s.EqualizerBars = (int)v)),
            pageBars,
            MusicChoice(Loc.S("settingsmusic.collapsed_equalizer_shown"), S.EqualizerAlways, [(false, Loc.S("settingsmusic.while_music_plays")), (true, Loc.S("settingsmusic.always"))],
                v => Change(s => s.EqualizerAlways = v), help: Loc.S("settingsmusic.applies_once_the_equalizer_is_switched")),
            Toggle(Loc.S("settingsmusic.simulate_word_highlighting"), S.MusicSimulatedKaraoke,
                v => Change(s => s.MusicSimulatedKaraoke = v, PanelRefresh.MusicPage),
                help: Loc.S("settingsmusic.lights_up_lyrics_without_word_timings")),
            MusicChoice(Loc.S("settingsmusic.title_and_artist_order"), S.MusicCaptionOrder,
                [(MusicCaptionOrder.TitleArtist, Loc.S("settingsmusic.title_artist")), (MusicCaptionOrder.ArtistTitle, Loc.S("settingsmusic.artist_title"))],
                v => Change(s => s.MusicCaptionOrder = v),
                help: Loc.S("settingsmusic.order_of_the_song_name_and")));
        SectionTitle(Loc.S("common.when_collapsed"));
        var instrumental = Toggle(Loc.S("settingsmusic.show_the_title_for_instrumentals"), S.MusicInstrumentalTitle, v => Change(s => s.MusicInstrumentalTitle = v, PanelRefresh.InstrumentalTitle),
            help: Loc.S("settingsmusic.songs_carry_no_reliable_instrumental_mar"));
        var lyricWidth = Toggle(Loc.S("settingsmusic.lyric_area_follows_the_line_length"), S.MusicLyricAutoWidth, v => Change(s => s.MusicLyricAutoWidth = v),
            help: Loc.S("settingsmusic.needs_fit_width_to_content_for"));
        var titleWidth = Toggle(Loc.S("settingsmusic.title_area_follows_the_title_length"), S.MusicTitleAutoWidth, v => Change(s => s.MusicTitleAutoWidth = v),
            help: Loc.S("settingsmusic.needs_fit_width_to_content_for"));
        void ShowTextOptions()
        {
            instrumental.Visibility = S.MusicText == CompactMusicText.Lyrics ? Visibility.Visible : Visibility.Collapsed;
            lyricWidth.Visibility = S.MusicText == CompactMusicText.Lyrics ? Visibility.Visible : Visibility.Collapsed;
            titleWidth.Visibility = S.MusicText == CompactMusicText.Title ? Visibility.Visible : Visibility.Collapsed;
        }
        var place = TrackNoticePlace();
        GroupShown(MusicChoice(Loc.S("settingsmusic.middle_text"), S.MusicText, new[] { (CompactMusicText.None, Loc.S("common.none")), (CompactMusicText.Title, Loc.S("settingsmusic.title")), (CompactMusicText.Lyrics, Loc.S("common.lyrics")) },
            v => { Change(s => s.MusicText = v); ShowTextOptions(); }),
            instrumental, lyricWidth, titleWidth,
            MusicChoice(Loc.S("settingsmusic.hide_while_paused"), S.MusicPausedHide, new[] { (PausedMusicHide.None, Loc.S("settingsmusic.nothing")), (PausedMusicHide.Text, Loc.S("settingsmusic.text")),
                (PausedMusicHide.Cover, Loc.S("settingsmusic.cover")), (PausedMusicHide.Both, Loc.S("settingsmusic.both")) }, v => Change(s => s.MusicPausedHide = v),
                help: Loc.S("settingsmusic.while_music_is_paused_the_chosen")),
            Toggle(Loc.S("settingsmusic.briefly_show_the_title_on_a"), S.MusicTrackNotice, v => { Change(s => s.MusicTrackNotice = v, PanelRefresh.None); place.Visibility = v ? Visibility.Visible : Visibility.Collapsed; },
                help: Loc.S("settingsmusic.on_a_track_change_the_title")),
            place,
            Toggle(Loc.S("settingsmusic.show_cover"), S.MusicCompactCover, v => Change(s => s.MusicCompactCover = v)),
            MusicChoice(Loc.S("settingsmusic.backdrop"), S.MusicCompactBackdrop,
                [(MusicBackdrop.None, Loc.S("common.none")), (MusicBackdrop.Cover, Loc.S("settingsmusic.blurred_cover")), (MusicBackdrop.Glow, Loc.S("settingsmusic.cover_glow"))],
                v => Change(s => s.MusicCompactBackdrop = v),
                width: 320, group: nameof(AppSettings.MusicCompactBackdrop)));
        ShowTextOptions();
        place.Visibility = S.MusicTrackNotice ? Visibility.Visible : Visibility.Collapsed;
        SectionTitle(Loc.S("settingsmonitor.when_expanded"));
        var lyricColor = Row(Loc.S("settingsmusic.current_lyric_color"), ColorSwatches("MusicLyricColor", Loc.S("settingsmusic.current_lyric_color_2"),
            S.MusicLyricColor, S.MusicLyricCustomColor, UI.Brush(PanelTheme.Hex("textPrimary")),
            (chosen, custom) => Change(s => { s.MusicLyricColor = chosen; s.MusicLyricCustomColor = custom; }, PanelRefresh.MusicPage)));
        lyricColor.IsEnabled = S.MusicPage;
        var layout = new Border { Child = PageLayoutCards() };
        void ChangeLayout(Action<AppSettings> edit)
        {
            Change(edit, PanelRefresh.MusicPage);
            using (OwnFonts()) layout.Child = PageLayoutCards();
            layout.Visibility = layout.Child is not null ? Visibility.Visible : Visibility.Collapsed;
        }
        GroupShown(Toggle(Loc.S("settingsmusic.show_cover"), S.MusicPageCover, v => ChangeLayout(s => s.MusicPageCover = v), S.MusicPage),
            Toggle(Loc.S("settingsmusic.show_lyrics"), S.LyricsEnabled, v => ChangeLayout(s => s.LyricsEnabled = v), S.MusicPage), lyricColor,
            MusicChoice(Loc.S("settingsmusic.backdrop"), S.MusicBackdrop,
                [(MusicBackdrop.None, Loc.S("common.none")), (MusicBackdrop.Cover, Loc.S("settingsmusic.blurred_cover")), (MusicBackdrop.Glow, Loc.S("settingsmusic.cover_glow"))],
                v => Change(s => s.MusicBackdrop = v, PanelRefresh.MusicPage),
                enabled: S.MusicPage, width: 320, group: nameof(AppSettings.MusicBackdrop)), layout);
        layout.Visibility = layout.Child is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement? PageLayoutCards()
    {
        bool cover = S.MusicPageCover, lyrics = S.LyricsEnabled;
        if (!cover && !lyrics) return null;
        var choices = new List<(string Name, bool Selected, Func<FrameworkElement> Preview, Action Choose)>();
        void AddCard(string name, bool selected, Func<FrameworkElement> preview, MusicLyricsLayout layout, MusicLyricsAlign? align = null) => choices.Add((name, selected, preview, () =>
        {
            if (S.MusicLyricsLayout == layout && (align is null || S.MusicLyricsAlign == align)) return;
            Change(s => { s.MusicLyricsLayout = layout; if (align is { } value) s.MusicLyricsAlign = value; }, PanelRefresh.MusicPage);
        }));
        if (lyrics && cover)
        {
            AddCard(Loc.S("settingsmusic.stacked"), S.MusicLyricsLayout == MusicLyricsLayout.Stacked,
                () => MusicLyricsPreview.StackedWithCover(_palette), MusicLyricsLayout.Stacked);
            AddCard(Loc.S("settingsmusic.separate_columns"), S.MusicLyricsLayout == MusicLyricsLayout.Columns,
            () => MusicLyricsPreview.ColumnsWithCover(_palette), MusicLyricsLayout.Columns);
        }
        else if (lyrics)
        {
            AddCard(Loc.S("settingsmusic.left_2"), S.MusicLyricsLayout == MusicLyricsLayout.Stacked && S.MusicLyricsAlign == MusicLyricsAlign.Left,
                () => MusicLyricsPreview.StackedWithoutCover(_palette, MusicLyricsAlign.Left), MusicLyricsLayout.Stacked, MusicLyricsAlign.Left);
            AddCard(Loc.S("settingsmusic.center"), S.MusicLyricsLayout == MusicLyricsLayout.Stacked && S.MusicLyricsAlign == MusicLyricsAlign.Center,
                () => MusicLyricsPreview.StackedWithoutCover(_palette, MusicLyricsAlign.Center), MusicLyricsLayout.Stacked, MusicLyricsAlign.Center);
            AddCard(Loc.S("settingsmusic.separate_columns"), S.MusicLyricsLayout == MusicLyricsLayout.Columns,
            () => MusicLyricsPreview.ColumnsWithoutCover(_palette), MusicLyricsLayout.Columns);
        }
        else
        {
            AddCard(Loc.S("settingsmusic.stacked"), S.MusicLyricsLayout == MusicLyricsLayout.Stacked,
                () => MusicLyricsPreview.StackedWithoutLyrics(_palette), MusicLyricsLayout.Stacked);
            AddCard(Loc.S("settingsmusic.separate_columns"), S.MusicLyricsLayout == MusicLyricsLayout.Columns,
            () => MusicLyricsPreview.ColumnsWithoutLyrics(_palette), MusicLyricsLayout.Columns);
        }
        var cards = new UniformGrid { Columns = choices.Count, Margin = new Thickness(-6, 6, -6, 0), IsEnabled = S.MusicPage };
        foreach (var (name, selected, preview, choose) in choices)
        {
            var card = new RadioButton { Style = (Style)FindResource("SettingsChoice"), Content = preview(), Margin = new Thickness(6, 3, 6, 0), Tag = name, GroupName = "MusicLyricsLayout", IsChecked = selected };
            AutomationProperties.SetName(card, name);
            card.Checked += (_, _) => choose();
            cards.Children.Add(card);
        }
        var title = SettingLabel(Loc.S("settingsmusic.layout")); title.Margin = new Thickness(0, 12, 0, 0);
        var panel = new StackPanel();
        panel.Children.Add(title); panel.Children.Add(cards);
        return panel;
    }
    private void Players()
    {
        SectionTitle(Loc.S("settingsmusic.playback_sources"));
        Group(IgnoredAppsRow());
        SectionTitle(Loc.S("settingsmusic.players"), FullControlHeading());
        Group(PlayerRow(MusicPlayerKind.AppleMusic));
    }
    private static Grid PlayerGrid()
    {
        var row = new Grid { MinHeight = 44, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124) });
        return row;
    }
    private FrameworkElement FullControlHeading()
    {
        var info = HelpIcon(Loc.S("settingsmusic.full_control"), () => Loc.S("settingsmusic.when_on_edgebar_gets_fuller_playback"), 12);
        info.Margin = new Thickness(0);
        return new HelpHeading(TextLine(Loc.S("settingsmusic.full_control"), 11, TextTertiary), info) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
    }
    private FrameworkElement PlayerRow(MusicPlayerKind kind)
    {
        string name = MusicLauncher.FullName(kind);
        var row = PlayerGrid();
        FrameworkElement icon;
        if (MusicLauncher.Art(kind) is { } art)
        {
            var picture = new Image { Source = art, Width = 20, Height = 20, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            icon = picture;
        }
        else icon = new Border { Child = MusicVisuals.Icon("music", 20, UI.Brush(TextSecondary)), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(icon);
        var title = TextLine(name, 13, TextPrimary); title.TextTrimming = TextTrimming.CharacterEllipsis; title.VerticalAlignment = VerticalAlignment.Center; title.ToolTip = name;
        title.MaxWidth = 200;
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 12, 7) };
        labels.Children.Add(title);
        var (toggle, _) = AppleMusicSwitch(name);
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        toggle.HorizontalAlignment = HorizontalAlignment.Right;
        toggle.Margin = new Thickness(0, 0, 20, 0);
        Grid.SetColumn(toggle, 2); row.Children.Add(toggle);
        return row;
    }
    private (CheckBox Toggle, TextBlock? Status) AppleMusicSwitch(string name)
    {
        string title = Loc.S("settingsmusic.always_enable_full_control");
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = S.AppleMusicFullControl, IsEnabled = S.MusicPage, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, name + " · " + title);
        toggle.Checked += (_, _) => { Change(s => s.AppleMusicFullControl = true, PanelRefresh.None); _app.StartMedia(); };
        toggle.Unchecked += (_, _) => { Change(s => s.AppleMusicFullControl = false, PanelRefresh.None); _app.StartMedia(); };
        return (toggle, null);
    }
    private bool _ignoredOpen;
    private Border? _ignoredHost;

    private FrameworkElement IgnoredAppsRow() => _ignoredHost = new Border { Child = IgnoredAppsContent() };
    private void RefreshIgnoredApps() { if (_ignoredHost is not null) _ignoredHost.Child = IgnoredAppsContent(); }

    private FrameworkElement IgnoredAppsContent() => AppListRow(Loc.S("settingsmusic.ignored_apps"),
        () => Loc.S("settingsmusic.while_an_ignored_app_plays_the"),
        Loc.S("settingsmusic.show_ignored_apps"), Loc.S("settingsmusic.add_an_app_to_ignore"),
        [.. S.IgnoredMediaApps.Select(IgnoredAppLine)], IgnoredAppMenu, _ignoredOpen, open => _ignoredOpen = open);

    private FrameworkElement IgnoredAppLine(IgnoredMediaApp app)
    {
        string name = app.Name.Length > 0 ? app.Name : app.AppId;
        return AppLine(name, IgnoredAppDetail(app), app.Path, app.Path.Length > 0 ? app.Path : app.AppId, () =>
        {
            Change(s => s.IgnoredMediaApps.RemoveAll(entry => string.Equals(entry.AppId, app.AppId, StringComparison.OrdinalIgnoreCase)));
            RefreshIgnoredApps();
        });
    }

    private static string IgnoredAppDetail(IgnoredMediaApp app) => app.Path.Length > 0 ? System.IO.Path.GetFileName(app.Path) : app.AppId;

    private void IgnoredAppMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var apps = (((App)Application.Current).Media?.DetectedApps() ?? [])
            .Where(app => !S.IgnoredMediaApps.Any(entry => string.Equals(entry.AppId, app.AppId, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var app in apps)
            menu.Items.Add(AppMenuItem(app.Name, IgnoredAppDetail(app), app.Path, () =>
            {
                Change(s => s.IgnoredMediaApps.Add(app));
                RefreshIgnoredApps();
            }));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.S("settingsmusic.no_app_is_playing"), IsEnabled = false });
        AddBrowseItem(menu, Loc.S("settingsmusic.choose_an_app_to_ignore"), path =>
        {
            var app = new IgnoredMediaApp(System.IO.Path.GetFileName(path), AppName(System.IO.Path.GetFileNameWithoutExtension(path), path), path);
            if (S.IgnoredMediaApps.Any(entry => string.Equals(entry.AppId, app.AppId, StringComparison.OrdinalIgnoreCase))) return;
            Change(s => s.IgnoredMediaApps.Add(app));
            RefreshIgnoredApps();
        });
        menu.IsOpen = true;
    }

    private void PlayerNote(string text, bool last = false)
    {
        var note = TextLine(text, 11, TextTertiary);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 0, 0, last ? 28 : 8); Target.Children.Add(note);
    }
    private void MusicSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.S("common.width"), S.MusicWidth, 440, 1200, value => Resize(s => s.MusicWidth = value, PanelPage.Music), out var showWidth); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.S("common.height"), S.MusicHeight, 140, 400, value => Resize(s => s.MusicHeight = value, PanelPage.Music), out var showHeight); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
        var sizes = KeepPreview(new UniformGrid { Columns = 3, Width = 292 });
        foreach (var size in Enum.GetValues<PanelSize>())
        {
            var (w, h) = MusicSizes.For(size);
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = PanelSizes.Name(size), GroupName = "MusicSize", IsChecked = (S.MusicWidth, S.MusicHeight) == (w, h) };
            AutomationProperties.SetName(choice, Loc.S("settingsmusic.music_quick_size") + PanelSizes.Name(size)); choice.Checked += (_, _) => { Resize(s => { s.MusicWidth = w; s.MusicHeight = h; }, PanelPage.Music); showWidth(S.MusicWidth); showHeight(S.MusicHeight); }; sizes.Children.Add(choice);
        }
        QuickSizeRow(sizes);
    }

    private FrameworkElement TrackNoticePlace() =>
        MusicChoice(Loc.S("settingsmusic.track_change_shows_in"), S.MusicTrackNoticeInPart, [(false, Loc.S("settingsmusic.whole_island")), (true, Loc.S("settingsmusic.music_area"))],
            v => Change(s => s.MusicTrackNoticeInPart = v, PanelRefresh.None),
            help: Loc.S("settingsmusic.with_music_area_the_title_and"), width: 200);
}
