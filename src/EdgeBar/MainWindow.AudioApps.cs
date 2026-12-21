using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Native;
using MediaState = EdgeBar.Core.MediaState;

namespace EdgeBar;

public partial class MainWindow
{
    private bool _musicMixerOpen;
    private bool _audioMixerBuilt;
    private bool _updatingAudioMixer;
    private string _audioMixerListKey = "";
    private string _compactSoundingKey = "";
    private string? _draggingAudioAppKey;
    private readonly Dictionary<string, AudioMixerRow> _audioMixerRows = new(StringComparer.OrdinalIgnoreCase);

    private sealed class AudioMixerRow
    {
        public required Border PeakFill { get; init; }
        public required Grid PeakTrack { get; init; }
        public required Button MuteButton { get; init; }
        public required Slider VolumeSlider { get; init; }
        public required BrowserLabel VolumeLabel { get; init; }
        public required BrowserLabel NameLabel { get; init; }
        public bool LastMuted { get; set; }
        public double LastIconLevel { get; set; } = -1;
        public bool LastSounding { get; set; }
    }

    private AudioAppInfo? CompactSoundingApp
    {
        get
        {
            if (!Settings.ShowsMusic(EffectiveStyle)) return null;
            if (_mediaTrack is { State: MediaState.Playing }) return null;
            if (_app.AudioApps?.Primary is not { } primary) return null;
            if (_mediaTrack is { State: MediaState.Paused } paused && IsSameAppAsMediaTrack(primary, paused, _media?.CurrentOwner)) return null;
            return primary;
        }
    }

    private bool ShouldShowAudioMixer => (_app.AudioApps?.Apps.Count ?? 0) > 0 && (_mediaTrack is null || _musicMixerOpen);

    private static bool IsSameAppAsMediaTrack(AudioAppInfo app, MediaTrack track, MediaAppOwner? owner)
    {
        string proc = string.IsNullOrWhiteSpace(app.ImagePath)
            ? app.Name
            : Path.GetFileNameWithoutExtension(app.ImagePath);
        static bool Match(string candidate, string target)
            => !string.IsNullOrWhiteSpace(candidate) && !string.IsNullOrWhiteSpace(target)
               && (target.Contains(candidate, StringComparison.OrdinalIgnoreCase)
                   || candidate.Contains(target, StringComparison.OrdinalIgnoreCase));

        if (owner is not null && (Match(proc, owner.ProcessName) || Match(proc, owner.AppId) || Match(app.Name, owner.ProcessName) || Match(app.Name, owner.AppId)))
            return true;
        return Match(proc, track.Id) || Match(app.Name, track.Id) || Match(app.Name, track.Source);
    }

    private string CompactSoundingLabel(AudioAppInfo primary)
        => AudioAppNames.FormatCompactLabel(primary, _app.AudioApps?.ExtraSoundingCount ?? 0);

    private Border AudioAppCoverElement(AudioAppInfo app, double size, double radius)
    {
        double corner = Look.Corner(radius);
        var host = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(corner),
            Background = UI.Brush(Look.Hex("coverPlaceholder")),
            ClipToBounds = true
        };
        if (ProcessIcons.For(app.ImagePath) is { } icon)
        {
            double iconSize = Math.Max(10, size - 2);
            var img = new Image
            {
                Source = icon,
                Width = iconSize,
                Height = iconSize,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            host.Child = img;
        }
        else
        {
            host.Child = MusicVisuals.VolumeIcon(0.8, size * 0.65, UI.Brush(Look.Primary), Look);
        }
        return host;
    }

    private void AudioAppsChanged()
    {
        var sounding = CompactSoundingApp;
        string newCompactKey = sounding is null ? "" : $"{sounding.Key}|{CompactSoundingLabel(sounding)}";
        if (newCompactKey != _compactSoundingKey)
        {
            _compactSoundingKey = newCompactKey;
            if (!_expanded) RenderCompact();
        }

        if (_expanded && IsMusicPage)
        {
            RenderPageSwitch();
            bool shouldShow = ShouldShowAudioMixer;
            if (shouldShow && _audioMixerBuilt && BuildAudioMixerListKey() == _audioMixerListKey)
            {
                UpdateAudioMixerValues();
            }
            else if (shouldShow || _audioMixerBuilt)
            {
                _musicRenderKey = "";
                RenderMusic();
            }
        }
    }

    private void AudioMixer_Click(object sender, RoutedEventArgs e)
    {
        _musicMixerOpen = !_musicMixerOpen;
        _musicRenderKey = "";
        UpdateMusicTimer();
        RenderPageSwitch();
        RenderMusic();
    }

    private string BuildAudioMixerListKey()
    {
        var apps = _app.AudioApps?.Apps;
        if (apps is null || apps.Count == 0) return "";
        return string.Join("|", apps.Select(a => $"{a.Key}:{a.Name}:{a.ImagePath}"));
    }

    private void ResetAudioMixerState()
    {
        _audioMixerBuilt = false;
        _audioMixerListKey = "";
        _audioMixerRows.Clear();
        _draggingAudioAppKey = null;
    }

    private void RenderAudioMixer(double w, double h, MusicMetrics c, Handover motion)
    {
        var apps = _app.AudioApps?.Apps ?? [];
        MusicContent.Children.Clear();
        _musicControls = null;
        _musicFullControl = null;
        _musicControlButtons.Clear();
        _musicVolume = null;
        CloseVolumeLever();
        _volumeLeverBuilt = default;
        _audioMixerRows.Clear();

        MusicContent.Margin = new Thickness(c.Side, 0, c.Side, Math.Max(8, c.Bottom - 2));

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var heading = new BrowserLabel
        {
            Text = Loc.S("mainwindow_audioapps.active_audio_apps"),
            FontFamily = (FontFamily)FindResource("FontPanel"),
            FontSize = 12,
            Foreground = UI.Brush(Look.Secondary),
            VerticalAlignment = VerticalAlignment.Center
        };
        titleStack.Children.Add(heading);

        var countBadge = new Border
        {
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(6, 1, 6, 1),
            CornerRadius = new CornerRadius(Look.Corner(6)),
            Background = UI.Brush(Look.Fill),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new BrowserLabel
            {
                Text = apps.Count.ToString(),
                FontFamily = (FontFamily)FindResource("FontLabel"),
                FontSize = 10.5,
                Foreground = UI.Brush(Look.Tertiary),
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        titleStack.Children.Add(countBadge);
        header.Children.Add(titleStack);

        if (_mediaTrack is not null)
        {
            var backButton = new Button
            {
                Style = (Style)FindResource("PanelSourceButton"),
                Padding = new Thickness(8, 0, 8, 0),
                Height = 22,
                VerticalAlignment = VerticalAlignment.Center,
                Content = new BrowserLabel
                {
                    Text = Loc.S("mainwindow_audioapps.back_to_player"),
                    FontFamily = (FontFamily)FindResource("FontPanel"),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            backButton.Click += (_, _) =>
            {
                _musicMixerOpen = false;
                _musicRenderKey = "";
                UpdateMusicTimer();
                RenderPageSwitch();
                RenderMusic();
            };
            Grid.SetColumn(backButton, 1);
            header.Children.Add(backButton);
        }

        root.Children.Add(header);

        var stack = new StackPanel();
        double sliderWidth = w < 360 ? 104 : 128;

        foreach (var app in apps)
        {
            var card = new Border
            {
                Height = 36,
                Margin = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(8, 4, 8, 4),
                CornerRadius = new CornerRadius(Look.Corner(8)),
                Background = UI.Brush(Look.Fill)
            };

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(sliderWidth) });

            FrameworkElement iconVisual = ProcessIcons.For(app.ImagePath) is { } iconSource
                ? CreateMixerIconImage(iconSource)
                : MusicVisuals.VolumeIcon(0.7, 16, UI.Brush(Look.Secondary), Look);
            iconVisual.HorizontalAlignment = HorizontalAlignment.Left;
            iconVisual.VerticalAlignment = VerticalAlignment.Center;
            rowGrid.Children.Add(iconVisual);

            var middle = new StackPanel
            {
                Margin = new Thickness(6, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var nameLabel = new BrowserLabel
            {
                Text = app.Name,
                FontFamily = (FontFamily)FindResource("FontPanel"),
                FontSize = 12,
                FontWeight = app.Sounding ? FontWeights.Medium : FontWeights.Normal,
                Foreground = UI.Brush(Look.Primary),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            middle.Children.Add(nameLabel);

            var peakTrack = new Grid
            {
                Height = 3,
                Margin = new Thickness(0, 3, 0, 0),
                ClipToBounds = true
            };
            var peakBg = new Border
            {
                CornerRadius = new CornerRadius(1.5),
                Background = UI.Brush(Look.Hex("seekRail"))
            };
            var peakFill = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(1.5),
                Width = 0,
                Background = UI.Brush(app.Sounding && !app.Muted ? Look.Accent : Look.Tertiary)
            };
            peakTrack.Children.Add(peakBg);
            peakTrack.Children.Add(peakFill);
            middle.Children.Add(peakTrack);
            Grid.SetColumn(middle, 1);
            rowGrid.Children.Add(middle);

            double iconLevel = app.Muted ? 0 : Math.Max(0.01, app.Volume);
            var muteButton = new Button
            {
                Style = (Style)FindResource("MusicControl"),
                Width = 26,
                Height = 26,
                Content = MusicVisuals.VolumeIcon(iconLevel, 15, UI.Brush(app.Muted ? Look.Tertiary : Look.Primary), Look)
            };
            AutomationProperties.SetName(muteButton, Loc.S("mainwindow_audioapps.toggle_mute") + app.Name);
            string capturedKey = app.Key;
            muteButton.Click += (_, _) =>
            {
                var latest = _app.AudioApps?.Apps.FirstOrDefault(a => string.Equals(a.Key, capturedKey, StringComparison.OrdinalIgnoreCase));
                bool nextMute = !(latest?.Muted ?? app.Muted);
                _app.AudioApps?.SetMuted(capturedKey, nextMute);
                UpdateAudioMixerValues();
            };
            Grid.SetColumn(muteButton, 2);
            rowGrid.Children.Add(muteButton);

            var volGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });

            var slider = new Slider
            {
                Style = (Style)FindResource("AudioMixerSlider"),
                Minimum = 0,
                Maximum = 1,
                SmallChange = 0.05,
                LargeChange = 0.1,
                Value = app.Volume,
                Foreground = UI.Brush(app.Muted ? Look.Tertiary : Look.Accent),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0)
            };
            var volLabel = new BrowserLabel
            {
                Text = $"{Math.Round(app.Volume * 100):0}%",
                FontFamily = (FontFamily)FindResource("FontLabel"),
                FontSize = 11,
                Foreground = UI.Brush(app.Muted ? Look.Tertiary : Look.Secondary),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Typography.SetNumeralAlignment(volLabel, FontNumeralAlignment.Tabular);

            slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _draggingAudioAppKey = capturedKey));
            slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
            {
                if (_draggingAudioAppKey == capturedKey) _draggingAudioAppKey = null;
                UpdateAudioMixerValues();
            }));
            slider.PreviewMouseLeftButtonDown += (_, _) => _draggingAudioAppKey = capturedKey;
            slider.PreviewMouseLeftButtonUp += (_, _) =>
            {
                if (_draggingAudioAppKey == capturedKey) _draggingAudioAppKey = null;
            };
            slider.LostMouseCapture += (_, _) =>
            {
                if (_draggingAudioAppKey == capturedKey) _draggingAudioAppKey = null;
            };
            slider.ValueChanged += (_, args) =>
            {
                if (_updatingAudioMixer) return;
                float vol = Math.Clamp((float)args.NewValue, 0f, 1f);
                _app.AudioApps?.SetVolume(capturedKey, vol);
                volLabel.Text = $"{Math.Round(vol * 100):0}%";
            };
            card.PreviewMouseWheel += (_, args) =>
            {
                double next = Math.Clamp(slider.Value + (args.Delta > 0 ? 0.05 : -0.05), 0, 1);
                slider.Value = next;
                args.Handled = true;
            };

            volGrid.Children.Add(slider);
            Grid.SetColumn(volLabel, 1);
            volGrid.Children.Add(volLabel);
            Grid.SetColumn(volGrid, 3);
            rowGrid.Children.Add(volGrid);

            card.Child = rowGrid;
            stack.Children.Add(card);

            var row = new AudioMixerRow
            {
                PeakFill = peakFill,
                PeakTrack = peakTrack,
                MuteButton = muteButton,
                VolumeSlider = slider,
                VolumeLabel = volLabel,
                NameLabel = nameLabel,
                LastMuted = app.Muted,
                LastIconLevel = iconLevel,
                LastSounding = app.Sounding
            };
            _audioMixerRows[app.Key] = row;

            peakTrack.Loaded += (_, _) => UpdatePeakBar(row, _app.AudioApps?.Apps.FirstOrDefault(a => string.Equals(a.Key, capturedKey, StringComparison.OrdinalIgnoreCase)) ?? app);
        }

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            PanningMode = PanningMode.VerticalOnly,
            Content = stack
        };
        Grid.SetRow(scroller, 1);
        root.Children.Add(scroller);

        _audioMixerBuilt = true;
        _audioMixerListKey = BuildAudioMixerListKey();
        MusicContent.Children.Add(root);
        _handover.Release(root, motion);
        UpdateAudioMixerValues();
    }

    private void UpdateAudioMixerValues()
    {
        if (!_audioMixerBuilt) return;
        var apps = _app.AudioApps?.Apps;
        if (apps is null) return;

        _updatingAudioMixer = true;
        try
        {
            foreach (var app in apps)
            {
                if (!_audioMixerRows.TryGetValue(app.Key, out var row)) continue;
                UpdatePeakBar(row, app);

                if (row.LastSounding != app.Sounding)
                {
                    row.LastSounding = app.Sounding;
                    row.NameLabel.FontWeight = app.Sounding ? FontWeights.Medium : FontWeights.Normal;
                }

                double iconLevel = app.Muted ? 0 : Math.Max(0.01, app.Volume);
                int oldBucket = IconBucket(row.LastIconLevel);
                int newBucket = IconBucket(iconLevel);
                if (row.LastMuted != app.Muted || oldBucket != newBucket)
                {
                    row.LastMuted = app.Muted;
                    row.LastIconLevel = iconLevel;
                    row.MuteButton.Content = MusicVisuals.VolumeIcon(iconLevel, 15, UI.Brush(app.Muted ? Look.Tertiary : Look.Primary), Look);
                    row.VolumeSlider.Foreground = UI.Brush(app.Muted ? Look.Tertiary : Look.Accent);
                    row.VolumeLabel.Foreground = UI.Brush(app.Muted ? Look.Tertiary : Look.Secondary);
                }

                if (!string.Equals(_draggingAudioAppKey, app.Key, StringComparison.OrdinalIgnoreCase))
                {
                    if (Math.Abs(row.VolumeSlider.Value - app.Volume) > 0.004) row.VolumeSlider.Value = app.Volume;
                    row.VolumeLabel.Text = $"{Math.Round(app.Volume * 100):0}%";
                }
            }
        }
        finally
        {
            _updatingAudioMixer = false;
        }
    }

    private void UpdatePeakBar(AudioMixerRow row, AudioAppInfo app)
    {
        double trackWidth = row.PeakTrack.ActualWidth;
        if (trackWidth > 0)
        {
            double ratio = app.Muted ? 0 : Math.Clamp(Math.Sqrt(app.Peak), 0, 1);
            row.PeakFill.Width = Math.Round(trackWidth * ratio, 1);
        }
        row.PeakFill.Background = UI.Brush(app.Sounding && !app.Muted ? Look.Accent : Look.Tertiary);
    }

    private static int IconBucket(double level)
        => level <= 0.001 ? 0 : level < 0.30 ? 1 : level < 0.70 ? 2 : 3;

    private static Image CreateMixerIconImage(ImageSource source)
    {
        var image = new Image
        {
            Source = source,
            Width = 20,
            Height = 20,
            Stretch = Stretch.Uniform
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }
}
