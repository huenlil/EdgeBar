using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using EdgeBar.Core;
using EdgeBar.Native;
using Microsoft.Win32;
using MediaState = EdgeBar.Core.MediaState;

namespace EdgeBar;

public partial class MainWindow
{
    private readonly HorizontalSwipe _swipe = new();
    private Point? _dragPress;
    private bool _dragging;
    private Polyline? _dragTrail;
    private Border? _dragLabel;
    private (bool Horizontal, int Sign, double From, float Start, IVolumeLevel Device, bool Player)? _volumeDrag;
    private float _volumeDragLevel;
    private bool _playerVolumeMissing;
    private DispatcherTimer? _volumeFlash;
    private Action? _releaseCoverPress;

    private void AttachMusicGestures()
    {
        MusicContent.Background = Brushes.Transparent;
        MusicContent.PreviewMouseLeftButtonDown += (_, e) => BeginMusicDrag(e);
        MusicContent.PreviewMouseMove += (_, e) => MoveMusicDrag(e);
        MusicContent.PreviewMouseLeftButtonUp += (_, e) => EndMusicDrag(e);
        MusicContent.LostMouseCapture += (_, _) => { if (_dragging) EndTrail(); };
    }

    private bool GesturesAllowed => _expanded && !_preview && IsMusicPage && _detailPopup is null && !ToolbarMenuOpen;

    private void BeginMusicDrag(MouseButtonEventArgs e)
    {
        _dragPress = null;
        if (!GesturesAllowed || !MusicGestures.AnyDrag(Settings) || OnControl(e.OriginalSource as DependencyObject)) return;
        _dragPress = e.GetPosition(GestureLayer);
    }
    private bool OnControl(DependencyObject? node)
    {
        for (; node is not null && !ReferenceEquals(node, MusicContent); node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is ButtonBase or RangeBase or Thumb or TextBoxBase or Hyperlink) return true;
            if (ReferenceEquals(node, _musicSplitGrip)) return true;
        }
        return false;
    }

    private void MoveMusicDrag(MouseEventArgs e)
    {
        if (_dragPress is not { } start) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _dragPress = null; if (_dragging) { MusicContent.ReleaseMouseCapture(); EndTrail(); } return; }
        var point = e.GetPosition(GestureLayer);
        if (!_dragging)
        {
            if ((point - start).Length < MusicGestures.DragStart) return;
            _dragging = true;
            _releaseCoverPress?.Invoke();
            MusicContent.CaptureMouse();
            StartTrail(start);
        }
        if (_dragTrail is { } trail && (trail.Points.Count == 0 || (point - trail.Points[^1]).Length >= 2)) trail.Points.Add(point);
        if (_volumeDrag is null)
        {
            var direction = DragDirection(point);
            var action = MusicGestures.Drag(Settings, direction);
            int sign = MusicGestures.VolumeSign(direction, action);
            bool player = MusicGestures.IsPlayerVolume(action);
            if (sign != 0 && (!player || !_playerVolumeMissing) && CanRunGesture(action))
            {
                IVolumeLevel? device = player ? PlayerVolumeNow() : SystemVolume.Open();
                if (device is not null)
                {
                    bool horizontal = direction is GestureDirection.Left or GestureDirection.Right;
                    _volumeDrag = (horizontal, sign, horizontal ? point.X : point.Y, device.Level, device, player);
                    _volumeDragLevel = device.Level;
                    if (player) device.TrySetMuted(false);
                }
                else if (player) _playerVolumeMissing = true;
            }
        }
        if (_volumeDrag is { } volume)
        {
            double asked = MusicGestures.VolumeLevel(volume.Start, volume.Sign, (volume.Horizontal ? point.X : point.Y) - volume.From);
            float? taken = volume.Device.TrySetLevel((float)asked);
            if (taken is null && volume.Player && _media?.CurrentOwner is { } owner)
            {
                volume.Device.Dispose();
                if (PlayerVolume.Open(owner) is { } fresh)
                {
                    fresh.TrySetMuted(false); taken = fresh.TrySetLevel((float)asked);
                    _volumeDrag = (volume.Horizontal, volume.Sign, volume.From, volume.Start, fresh, true);
                }
                else _volumeDrag = null;
            }
            if (taken is { } held) { _volumeDragLevel = held; ShowDragLabel(VolumeLabel(volume.Player, held), true); }
            else ShowDragLabel(VolumeLabel(volume.Player, _volumeDragLevel), false);
        }
        else ShowDragAction(point);
        e.Handled = true;
    }

    private void EndMusicDrag(MouseButtonEventArgs e)
    {
        if (_dragPress is not { } start) return;
        _dragPress = null;
        if (!_dragging) return;
        var direction = DragDirection(e.GetPosition(GestureLayer));
        bool adjusted = _volumeDrag is not null;
        EndTrail();
        MusicContent.ReleaseMouseCapture();
        e.Handled = true;
        var action = MusicGestures.Drag(Settings, direction);
        if (!adjusted && GesturesAllowed && !MusicGestures.IsVolume(action)) RunGesture(action);
    }

    private bool MusicWheelSwipe(int delta)
    {
        if (!GesturesAllowed || Settings.MusicSwipeLeft == MusicGestureAction.None && Settings.MusicSwipeRight == MusicGestureAction.None
            || !ScreenBounds(Island).Contains(WindowsHost.Cursor())) return false;
        int step = _swipe.Feed(delta, DateTimeOffset.UtcNow);
        if (step != 0) RunGesture(MusicGestures.Swipe(Settings, MusicGestures.Fingers(step, TouchpadReversed())));
        return true;
    }
    private static bool TouchpadReversed()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad");
            return key?.GetValue("ScrollDirection") is int value ? value != 0 : true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return true; }
    }

    private bool CanRunGesture(MusicGestureAction action) => MusicGestures.IsSystemVolume(action) || _mediaTrack is { } track && action switch
    {
        MusicGestureAction.PlayerVolumeUp or MusicGestureAction.PlayerVolumeDown => _media?.CurrentOwner is not null,
        MusicGestureAction.NextTrack => track.CanNext,
        MusicGestureAction.PreviousTrack => track.CanPrevious,
        MusicGestureAction.PlayPause => track.CanToggle,
        MusicGestureAction.NextPlayer => NeighbourSource(1) is not null,
        MusicGestureAction.PreviousPlayer => NeighbourSource(-1) is not null,
        _ => false
    };
    private string? NeighbourSource(int step)
    {
        var tracks = _mediaTracks.ToList();
        int at = _mediaTrack is { } track ? tracks.FindIndex(t => t.Id == track.Id) : -1;
        return at >= 0 && tracks.Count > 1 ? tracks[((at + step) % tracks.Count + tracks.Count) % tracks.Count].Id : null;
    }
    private void RunGesture(MusicGestureAction action)
    {
        if (!CanRunGesture(action)) return;
        if (MusicGestures.IsSystemVolume(action)) { VolumeKeys.Press(action == MusicGestureAction.VolumeUp, MusicGestures.VolumeSteps); return; }
        if (MusicGestures.IsPlayerVolume(action))
        {
            using var volume = PlayerVolumeNow();
            if (volume is null) { FlashGestureLabel(PlayerVolumeMissing, false); return; }
            double start = volume.Level;
            volume.TrySetMuted(false);
            double level = MusicGestures.PlayerVolumeStepped(start, action);
            FlashGestureLabel(VolumeLabel(true, volume.TrySetLevel((float)level) ?? start), true);
            return;
        }
        if (_mediaTrack is not { } track) return;
        switch (action)
        {
            case MusicGestureAction.NextTrack: _ = RunMediaCommand(track, MediaCommand.Next); break;
            case MusicGestureAction.PreviousTrack: _ = RunMediaCommand(track, MediaCommand.Previous); break;
            case MusicGestureAction.PlayPause: _ = RunMediaCommand(track, MediaCommand.PlayPause); break;
            default: _media?.Select(NeighbourSource(action == MusicGestureAction.NextPlayer ? 1 : -1)); break;
        }
    }
    private static string VolumeLabel(bool player, double level) => player
        ? Loc.S("mainwindow_musicgestures.player_volume", Math.Round(level * 100))
        : Loc.S("mainwindow_musicgestures.volume", Math.Round(level * 100));
    private static string PlayerVolumeMissing => Loc.S("mainwindow_musicgestures.the_player_has_not_played_sound");
    private string GestureLabel(MusicGestureAction action) => !CanRunGesture(action) ? SettingsWindow.GestureName(MusicGestureAction.None)
        : MusicGestures.IsPlayerVolume(action) && _playerVolumeMissing ? PlayerVolumeMissing
        : action == MusicGestureAction.PlayPause ? _mediaTrack?.State == MediaState.Playing ? Loc.S("mainwindow_music.pause") : Loc.S("mainwindow_music.play")
        : SettingsWindow.GestureName(action);

    private void StartTrail(Point start)
    {
        _volumeFlash?.Stop(); _playerVolumeMissing = false;
        GestureLayer.BeginAnimation(OpacityProperty, null);
        GestureLayer.Opacity = 1;
        GestureLayer.Children.Clear();
        _dragTrail = new Polyline { Stroke = UI.Brush(Look.Primary), Opacity = .45, StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        _dragTrail.Points.Add(start);
        _dragLabel = NewGestureLabel();
        GestureLayer.Children.Add(_dragTrail); GestureLayer.Children.Add(_dragLabel);
    }
    private Border NewGestureLabel() => new()
    {
        Child = new BrowserLabel { FontFamily = UI.PanelFont, FontSize = 12, TextWrapping = TextWrapping.NoWrap },
        Background = UI.Brush(Look.Glass("popup")), BorderBrush = UI.Brush(Look.Hex("popupBorder")),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 4)
    };
    private void FlashGestureLabel(string words, bool runs)
    {
        if (_dragging) return;
        GestureLayer.BeginAnimation(OpacityProperty, null);
        GestureLayer.Opacity = 1;
        GestureLayer.Children.Clear();
        var label = NewGestureLabel();
        var text = (TextBlock)label.Child;
        text.Text = words; text.Foreground = UI.Brush(runs ? Look.Primary : Look.Tertiary);
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(label, Math.Max(4, (GestureLayer.ActualWidth - label.DesiredSize.Width) / 2));
        Canvas.SetTop(label, Math.Max(4, (GestureLayer.ActualHeight - label.DesiredSize.Height) / 2));
        GestureLayer.Children.Add(label);
        if (_volumeFlash is null)
        {
            _volumeFlash = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _volumeFlash.Tick += (_, _) => { _volumeFlash.Stop(); if (!_dragging) FadeGestureLayer(); };
        }
        _volumeFlash.Stop(); _volumeFlash.Start();
    }
    private GestureDirection DragDirection(Point pointer) => _dragTrail is { } trail
        ? MusicGestures.Direction([.. trail.Points.Select(p => (p.X, p.Y)), (pointer.X, pointer.Y)]) : GestureDirection.None;
    private void ShowDragAction(Point pointer)
    {
        var action = MusicGestures.Drag(Settings, DragDirection(pointer));
        ShowDragLabel(GestureLabel(action), CanRunGesture(action) && !(MusicGestures.IsPlayerVolume(action) && _playerVolumeMissing));
    }
    private void ShowDragLabel(string words, bool runs)
    {
        if (_dragTrail is not { } trail || _dragLabel is not { Child: TextBlock text } label) return;
        text.Text = words;
        text.Foreground = UI.Brush(runs ? Look.Primary : Look.Tertiary);
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = label.DesiredSize;
        double left = trail.Points.Min(p => p.X), right = trail.Points.Max(p => p.X), top = trail.Points.Min(p => p.Y), bottom = trail.Points.Max(p => p.Y);
        double width = GestureLayer.ActualWidth, height = GestureLayer.ActualHeight, gap = 10;
        double x = Math.Clamp((left + right - size.Width) / 2, 4, Math.Max(4, width - size.Width - 4));
        double y = bottom + gap + size.Height <= height - 4 ? bottom + gap : Math.Max(4, top - gap - size.Height);
        Canvas.SetLeft(label, x); Canvas.SetTop(label, y);
    }
    private void EndTrail()
    {
        _dragging = false; _dragTrail = null; _dragLabel = null;
        _volumeDrag?.Device.Dispose(); _volumeDrag = null;
        FadeGestureLayer();
    }
    private void FadeGestureLayer()
    {
        if (GestureLayer.Children.Count == 0) return;
        if (!Animates) { GestureLayer.Children.Clear(); return; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = Soft.Out };
        fade.Completed += (_, _) => { if (!_dragging) { GestureLayer.Children.Clear(); GestureLayer.BeginAnimation(OpacityProperty, null); GestureLayer.Opacity = 1; } };
        GestureLayer.BeginAnimation(OpacityProperty, fade);
    }
}
