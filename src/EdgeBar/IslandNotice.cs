using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;
using EdgeBar.Core.Notices;
using EdgeBar.Native;

namespace EdgeBar;

internal sealed partial class IslandNotice : Window
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TitledWindowPeer(this);
    private static readonly Color LineFlash = Color.FromRgb(0xF5, 0xF5, 0xF7), GlowColor = Color.FromRgb(0xF0, 0xF3, 0xF8);
    internal static Color DefaultLight => GlowColor;
    private const double Pace = 1, Fury = 5;
    internal const int FadeOut = 150, FadeIn = 220;
    private readonly MainWindow _panel;
    private readonly App _app;
    private readonly Canvas _stage = new() { Background = null };
    private readonly Layer _shadow = new(kept: true), _shade = new(kept: true), _glowWide = new(kept: true), _glowCore = new(kept: true), _bloomWide = new(kept: true), _bloomMiddle = new(kept: true),
        _bloomSmall = new(kept: true), _body = new(), _parts = new(), _edge = new(kept: true), _beads = new();
    private Layer[]? _layers;
    private Layer[] Layers => _layers ??= [_shadow, _shade, _glowWide, _glowCore, _bloomWide, _bloomMiddle, _bloomSmall, _body, _parts, _edge, _beads];
    private readonly Border _hit = new() { Background = Brushes.Transparent, Cursor = Cursors.Hand };
    private readonly Canvas _content = new() { IsHitTestVisible = false, RenderTransformOrigin = new Point(.5, .5) };
    private readonly Canvas _contentLayer = new() { IsHitTestVisible = false };
    private readonly Canvas _buttons = new() { RenderTransformOrigin = new Point(.5, .5) };
    private readonly PromptTimer _hoverOpen, _replay;
    private AttentionItem? _item;
    private CollapsedShape _shape = null!;
    private NoticeLook _look = NoticeLook.Current();
    private double _dpi = 1;
    private Rect _stageRect, _island;
    private EdgeFrame _frame;
    private Rect? _part;
    private Color _light = GlowColor;
    private bool _leaving, _arrivedUnderPointer, _held, _awaitingStart;
    private System.Windows.Media.Imaging.BitmapSource? _enterPicture;
    private int _generation;

    private IslandLiquid? _liquid;
    private NoticeEffect _effect;
    private double _start, _t, _k, _length;
    private readonly List<IslandLiquid.Circle> _circles = [];
    private readonly List<IslandLiquid.Neck> _necks = [];
    private IslandLiquid? _still;
    private bool _partsDrawn, _edgeMoved;

    public IslandNotice(MainWindow panel, App app)
    {
        _panel = panel; _app = app;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        Topmost = true; ShowActivated = false; ShowInTaskbar = false; Title = "EdgeBar notices"; UseLayoutRounding = true;
        Content = _stage;
        foreach (var layer in Layers)
        {
            layer.Ready = () => _shape is not null;
            _stage.Children.Add(layer.Element);
        }
        foreach (var layer in new[] { _shadow, _shade, _glowWide, _glowCore, _bloomWide, _bloomMiddle, _bloomSmall, _edge }) layer.Shown = 0;
        InitReboundVisuals();
        RenderOptions.SetBitmapScalingMode(_parts, BitmapScalingMode.NearestNeighbor);
        _contentLayer.Children.Add(_content); _stage.Children.Add(_contentLayer); _stage.Children.Add(_hit);
        _hit.Child = _buttons;
        _shadow.Draw = DrawShadow; _shade.Draw = DrawShade; _glowWide.Draw = d => DrawGlow(d, wide: true); _glowCore.Draw = d => DrawGlow(d, wide: false);
        _bloomWide.Draw = d => DrawBloom(d, 3, 4); _bloomMiddle.Draw = d => DrawBloom(d, 1.5, 1.5); _bloomSmall.Draw = d => DrawBloom(d, .5, 0);
        _body.Draw = DrawBody; _parts.Draw = DrawParts; _edge.Draw = DrawEdgeLight; _beads.Draw = DrawBeads;
        TextClarity.SetClearType(_content, true); TextClarity.SetClearType(_hit, true);
        AutomationProperties.SetName(_hit, Loc.S("common.notice"));
        _hoverOpen = new(Dispatcher, () =>
        {
            _hoverOpen!.Stop();
            if (_item is not null && !_leaving && !_arrivedUnderPointer && (_hit.IsMouseOver || OverGap()))
                OpenPage(byKey: false);
        });
        _replay = new(Dispatcher, () => { _replay!.Stop(); if (_item is { Persistent: true } && !_leaving && IsVisible) StartMotion(replay: true); });
        _hit.MouseEnter += (_, _) => PointerEntered();
        _hit.MouseLeave += (_, _) => { if (!OverGap()) PointerLeft(); };
        _hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_item is not null && !_leaving) Activate(byKey: false); };
        _hit.MouseRightButtonUp += (_, e) => e.Handled = true;
        SourceInitialized += (_, _) => WindowsHost.ConfigureOverlay(this, _app.Settings.WindowCapture);
        _app.Notices.Icons.Loaded += IconLoaded;
        Closed += (_, _) => { StopMotion(); _scrollStop?.Invoke(); _hoverOpen.Stop(); _replay.Stop(); _glowDelayTimer?.Stop(); ClearReboundSlices(); _app.Notices.Icons.Loaded -= IconLoaded; _item = null; };
        DpiChanged += (_, _) => { if (_item is not null && !_leaving) Dress(); };
    }

    internal void Prepare()
    {
        new WindowInteropHelper(this).EnsureHandle();
        Dress();
        if (IsVisible || _item is not null) return;
        double left = Left, top = Top, width = Width, height = Height, opacity = Opacity;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000; Width = 16; Height = 16; Opacity = 0;
        try { Show(); UpdateLayout(); Hide(); }
        finally
        {
            if (IsVisible && _item is null) Hide();
            Left = left; Top = top; Width = width; Height = height; Opacity = opacity;
        }
    }

    public bool Covering => _item is not null || IsVisible && !_leaving;
    public AttentionItem? Item => _item;
    private NoticeCenter Center => _app.Notices;
    private AppSettings Settings => _app.Settings;
    private Notice? Notice => _item?.Payload as Notice;
    private IslandForm Form => _shape.Style switch { CompactStyle.Notch => IslandForm.Notch, CompactStyle.Capsule => IslandForm.Capsule, _ => IslandForm.Line };

    internal static int Presented;

    public void Present(AttentionItem item)
    {
        Presented++;
        bool part = PartOf(item) is not null;
        var effect = NoticeLevels.Effect(item.Level, item.Subdued, _panel.Collapsed.Style switch { CompactStyle.Notch => IslandForm.Notch, CompactStyle.Capsule => IslandForm.Capsule, _ => IslandForm.Line },
            item.Style?.Liquid, item.Style?.Light ?? true, item.Style?.EffectiveMotion);
        bool quickFade = MotionAllowed && effect is NoticeEffect.Rebound or NoticeEffect.ReboundGlow && !part && !_panel.Frame.Across;
        if (IsVisible && _reboundUsed && !part && !quickFade && (_leaving && _reboundPhase == ReboundPhase.Exit || !_leaving && _item is not null && _part is null))
        {
            _item = item; _leaving = false;
            SpringBackForNext(++_generation);
            return;
        }
        if (IsVisible && _leaving && _reboundPhase == ReboundPhase.Exit)
        {
            if (!part)
            {
                double liveW = LiveReboundWidth();
                StopMotion(resetRebound: false);
                _currentWidth = liveW;
                _item = item; _leaving = false;
                int gen = ++_generation;
                Begin(continuing: true, gen);
                return;
            }
            StopMotion(resetRebound: true);
            _leaving = false;
            _panel.SetIslandCovered(false);
        }
        bool continuing = IsVisible && !_leaving && _item is not null && part == (_part is not null);
        if (IsVisible && !continuing && _item is not null && !_leaving) { StopMotion(resetRebound: true); ClearContent(); _panel.SetIslandCovered(false); }
        _item = item; _leaving = false;
        int generation = ++_generation;
        int fadeOut = quickFade ? 75 : FadeOut;
        if (continuing)
        {
            _buttons.BeginAnimation(OpacityProperty, Fade(0, Soft.Enabled ? fadeOut : 0));
            _content.BeginAnimation(OpacityProperty, Fade(0, Soft.Enabled ? fadeOut : 0, () => { if (generation == _generation && _item is not null) Begin(true, generation); }));
        }
        else if (part) Begin(false, generation);
        else if (quickFade)
        {
            ClearReturnSnapshot();
            if (_panel.CaptureCompactSnapshot((WindowsHost.MonitorScreen(_panel.HotkeyMonitor) ?? WindowsHost.PrimaryScreen()).Scale) is { } picture)
            {
                _enterPicture = picture;
                Begin(false, generation);
            }
            else _panel.FadeIslandContent(() => { if (generation == _generation && _item is not null) Begin(false, generation); }, fadeOut);
        }
        else _panel.FadeIslandContent(() => { if (generation == _generation && _item is not null) Begin(false, generation); }, fadeOut);
    }

    private bool OwnLooks(AttentionItem? item) => item?.Payload is Notice notice && Settings.NoticeRule(notice.AppKey)?.Styles is not null;

    private Rect? PartOf(AttentionItem? item)
    {
        if (item is not { Level: NoticeLevel.Plain } || _panel.Frame.Across) return null;
        var slot = (item.Payload as Notice)?.Slot is { } asked ? NoticeKeys.Part(asked) : null;
        return slot is { } part ? _panel.CompactPartBounds(part) : null;
    }

    private void Begin(bool continuing, int generation, double initialOpacity = 0)
    {
        _shape = _panel.Collapsed;
        _frame = _panel.Frame;
        bool nextRebound = UsesRebound(Played, PartOf(_item) is not null);
        if (!(continuing && _reboundUsed && nextRebound) && _enterPicture is null) ClearReturnSnapshot();
        bool relayout = !continuing || _reboundUsed || nextRebound;
        if (continuing && relayout)
        {
            if (_reboundUsed) _currentWidth = LiveReboundWidth();
            StopMotion(resetRebound: false);
        }
        if (relayout)
        {
            bool handoff = continuing && _reboundUsed && !nextRebound;
            Layout(preserveWidth: continuing && _reboundUsed);
            Dress();
            if (_enterPicture is { } picture) { if (_reboundUsed) ShowIslandPicture(picture); else ClearReturnSnapshot(); }
            _enterPicture = null;
            if (_reboundUsed && Played == NoticeEffect.ReboundGlow)
            {
                var light = Light();
                if (light != _light) { _light = light; Relight(); }
                EnsureReboundGlowSlices();
            }
            if (!continuing) _stage.Opacity = 1;
            if (!IsVisible) Show();
            if (!handoff)
            {
                Place();
                if (VisualTreeHelper.GetDpi(this).DpiScaleX != _dpi) Dress();
                NoticeNative.BringToTop(new WindowInteropHelper(this).Handle);
            }
            bool cover = _part is null && !_panel.IslandCovered;
            _awaitingStart = cover && _reboundUsed;
            if (cover)
            {
                AfterFrames(HandFrames, () =>
                {
                    if (generation == _generation && _item is not null && _part is null)
                    {
                        _panel.SetIslandCovered(true);
                        SetReboundShadowOpacity(1);
                        if (_reboundUsed) StartMotion();
                    }
                    else
                    {
                        _awaitingStart = false;
                    }
                });
            }
        }
        var cursor = CursorInStage();
        _arrivedUnderPointer = (_part ?? _island).Contains(cursor) || InHoverGap(cursor);
        NameHit();
        BuildContent();
        StopFades(_content, _buttons);
        _content.Opacity = initialOpacity;
        _buttons.Opacity = 0;
        if (_reboundUsed)
        {
            if (!_awaitingStart) StartMotion();
        }
        else
        {
            _content.BeginAnimation(OpacityProperty, Fade(1, Soft.Enabled ? FadeIn : 0));
            _buttons.BeginAnimation(OpacityProperty, Fade(1, Soft.Enabled ? FadeIn : 0));
            if (continuing) StartMotion();
            else Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (generation == _generation && _item is not null) StartMotion(); });
        }
        Announce();
    }

    public void Update(AttentionItem item)
    {
        if (_item is null) return;
        if ((PartOf(item) is not null) != (_part is not null)) { Present(item); return; }
        _item = item;
        if (_shape is null) return;
        NameHit();
        if (_reboundUsed)
        {
            UpdateReboundLayout();
            return;
        }
        BuildContent();
        if (!item.Persistent) _replay.Stop();
        else if (!_replay.IsEnabled && _liquid is null && IsVisible && !_leaving) StartMotion();
    }

    public void End(AttentionItem item)
    {
        if (_item is null || !ReferenceEquals(_item, item) && _item.Key != item.Key) return;
        bool reboundExit = _reboundUsed && MotionAllowed && Form is IslandForm.Notch or IslandForm.Capsule && _part is null && !_frame.Across;
        _item = null; _leaving = true;
        _hoverOpen.Stop(); _replay.Stop(); Release();
        int generation = ++_generation;
        if (reboundExit && !_panel.IslandCovered) { Finish(); return; }
        if (reboundExit) { StartExitRebound(generation); return; }
        double fade = Soft.Enabled ? FadeOut : 0;
        if (fade <= 0) { Finish(reveal: true); return; }
        _buttons.BeginAnimation(OpacityProperty, Fade(0, fade));
        _content.BeginAnimation(OpacityProperty, Fade(0, fade, () => { if (generation == _generation && _item is null) Finish(reveal: true); }));
    }

    public void Abort()
    {
        if (_item is not null || !IsVisible) return;
        _generation++;
        Finish();
    }

    public void HandOver()
    {
        if (!IsVisible) { if (_item is not null) { _item = null; _generation++; _panel.SetIslandCovered(false); } return; }
        _item = null;
        _hoverOpen.Stop(); _replay.Stop(); Release();
        _generation++;
        Finish();
    }

    public void Vanish() { if (IsVisible) HandOver(); }

    public void Refresh()
    {
        if (!IsVisible) return;
        if (_item is null) { Finish(reveal: true); return; }
        StopMotion(resetRebound: true);
        Layout();
        Dress();
        BuildContent();
        StopFades(_content, _buttons);
        _content.Opacity = 1;
        _buttons.Opacity = 1;
        _buttons.IsHitTestVisible = true;
        if (_reboundUsed)
        {
            _currentWidth = _targetWidth;
            _drawnWidth = _targetWidth;
            _island = ReboundRect(_currentWidth);
            UpdateReboundClips(_currentWidth);
            RedrawReboundBackdrop(force: true);
        }
    }

    public void EnterKeyboard() { if (_item is not null) Activate(byKey: true); }

    private void Finish(bool reveal = false, bool instantReveal = false, bool keepIsland = false)
    {
        StopMotion(resetRebound: true, keepReturn: keepIsland || reveal && instantReveal);
        _leaving = false;
        _panel.SetIslandCovered(false, reveal, instantReveal);
        SetReboundShadowOpacity(0);
        ClearContent();
        _buttons.Children.Clear();
        if (!reveal) { Empty(); return; }
        int generation = _generation;
        AfterFrames(HandFrames, () => { if (generation == _generation && _item is null) Empty(); });
    }

    internal void ReleaseGpuCaches()
    {
        if (_item is not null || _leaving || IsVisible) return;
        foreach (var layer in Layers) layer.ReleaseCache();
        ClearReboundSlices();
        ReboundSlices.ClearCaches();
        ClearReturnSnapshot();
        _still = null; _rest = null; _restRim = null; _sampled = null;
        _outs = []; _at = []; _normal = []; _out = []; _edgeLine = [];
        _kept.Clear(); _run.Clear();
        _overlay = null; _movingModel = null;
    }

    private void Empty()
    {
        ClearReturnSnapshot();
        _reboundBackdrop.Visibility = Visibility.Collapsed;
        _reboundBackdrop.ClearVisuals();
        _reboundContentSlot.Visibility = Visibility.Collapsed;
        _reboundContentSlot.Clip = null;
        AttachContentHost(false);
        _stage.Opacity = 0;
        AfterFrames(HandFrames, () => { if (_item is null && !_leaving && _stage.Opacity == 0) Hide(); });
    }

    private const int HandFrames = 3;

    private static void AfterFrames(int frames, Action done)
    {
        TimeSpan last = default;
        int seen = 0;
        EventHandler? step = null;
        step = (_, e) =>
        {
            if (e is RenderingEventArgs args) { if (args.RenderingTime == last) return; last = args.RenderingTime; }
            if (++seen < frames) return;
            CompositionTarget.Rendering -= step;
            done();
        };
        CompositionTarget.Rendering += step;
    }

    private void Activate(bool byKey) => OpenPage(byKey, acted: true);

    private void NameHit()
    {
        if (Track is { } track) { AutomationProperties.SetName(_hit, Loc.S("islandnotice.now_playing") + track.Title); return; }
        if (ClipboardNotices.Owns(Notice) || MemoryNotice.Owns(Notice))
        {
            var (title, summary) = Texts();
            AutomationProperties.SetName(_hit, summary.Length > 0 ? title + Loc.S("common.text_7") + summary : title);
            return;
        }
        AutomationProperties.SetName(_hit, Loc.S("common.notice"));
    }

    private void OpenPage(bool byKey, bool acted = false)
    {
        if (Track is not null) { _panel.OpenFromHotkey(byKey: byKey); return; }
        if (ClipboardNotices.Owns(Notice)) { _panel.OpenClipboardPage(byKey); return; }
        if (WeatherNotices.Owns(Notice)) { _panel.OpenWeatherWarningPage(byKey, Notice!); return; }
        if (MemoryNotice.Owns(Notice)) { Center.Dismiss(_panel, reportToSource: false); return; }
        if (PanelPages.Shown(_panel.PanelSettings, PanelPage.Notices)) _panel.OpenNoticesPage(byKey, Notice?.Id);
        else if (acted && _item is { Persistent: true }) Center.Dismiss(_panel, reportToSource: false);
        else _panel.OpenFromHotkey(byKey: byKey);
    }

    private bool InHoverGap(Point point)
    {
        if (_shape?.Style != CompactStyle.Capsule || point.Y >= _restIsland.Top) return false;
        var zone = _panel.CompactHoverZone;
        if (zone.Y >= _shape.Surface.Y || point.Y < zone.Y - _stageRect.Y - _panel.ShiftAway) return false;
        var body = _part ?? (_reboundUsed ? ReboundRect(LiveReboundWidth()) : _island);
        return point.X >= body.Left && point.X < body.Right;
    }

    private bool OverGap() => IsVisible && _shape?.Style == CompactStyle.Capsule && !_panel.ClickThrough
        && !_app.WindowDrags.Active && InHoverGap(CursorInStage());

    internal void TrackHoverGap(Point? screen)
    {
        if (_item is null || _leaving || !IsVisible || _hit.IsMouseOver || _shape?.Style != CompactStyle.Capsule) return;
        if (screen is { } cursor && InHoverGap(_stage.PointFromScreen(cursor))) PointerEntered();
        else if (_held || _arrivedUnderPointer) PointerLeft();
    }

    private void PointerEntered()
    {
        if (_item is null || _leaving || _held) return;
        Hold();
        RestHover();
    }

    private void RestHover()
    {
        if (_item is null || _leaving || _arrivedUnderPointer) return;
        var panel = _panel.PanelSettings;
        if (panel.ClickToExpand) return;
        if (_item.Kind == AttentionKind.Notice && NoticeActions.HoverStays(Settings.NoticeHoverStays, Form, _part is not null)) return;
        bool ask = _item.Kind == AttentionKind.Notice && AgentAsk(Notice) is not null && _buttons.Children.Count > 0;
        _hoverOpen.Interval = TimeSpan.FromMilliseconds(Math.Max(1, NoticeActions.HoverDelay(panel.OpenDelay, ask)));
        _hoverOpen.Start();
    }

    private void PointerLeft()
    {
        _hoverOpen.Stop();
        _arrivedUnderPointer = false;
        Release();
    }

    private void Hold() { if (!_held) { _held = true; Center.Hold(_panel, true); } }
    private void Release() { if (_held) { _held = false; Center.Hold(_panel, false); } }

    private Point CursorInStage()
    {
        var (bounds, _, scale) = WindowsHost.MonitorScreen(_panel.HotkeyMonitor) ?? WindowsHost.PrimaryScreen();
        var cursor = WindowsHost.Cursor() - _panel.ShiftPixels;
        var framed = _frame.FromScreen(new DipRect((cursor.X - bounds.Left) / scale, (cursor.Y - bounds.Top) / scale, 0, 0));
        return new Point(framed.X - _stageRect.X, framed.Y - _stageRect.Y);
    }

    private void Layout(bool preserveWidth = false)
    {
        _shape = _panel.Collapsed;
        _frame = _panel.Frame;
        var surface = _shape.Surface;
        var (bounds, _, scale) = WindowsHost.MonitorScreen(_panel.HotkeyMonitor) ?? WindowsHost.PrimaryScreen();
        double dpi = PresentationSource.FromVisual(this) is null ? scale : VisualTreeHelper.GetDpi(this).DpiScaleX;
        _look = NoticeLook.Current(dpi); _dpi = dpi;
        var island = OnPixels(new Rect(surface.X, surface.Y, Math.Max(1, surface.Width), Math.Max(1, surface.Height)), bounds, scale);
        _restMonitor = island;
        _k = Form switch { IslandForm.Capsule => Math.Max(1, surface.Height) / IslandLiquid.DesignHeight, IslandForm.Notch => Math.Max(.5, _shape.BottomRadius / CollapsedLimits.NotchCorner), _ => Math.Max(.5, _panel.Scale) };
        double side = Form == IslandForm.Line ? 40 : 28, below = Form == IslandForm.Line ? 32 : 26;
        var monitor = _panel.MonitorBoundsDip;
        var slotPart = PartOf(_item);
        bool rebound = UsesRebound(Played, slotPart is not null);
        _reboundUsed = rebound;
        if (rebound) _part = null;
        _targetWidth = rebound ? MeasureTargetWidth(island, scale, monitor) : island.Width;
        bool withGlow = rebound && Played == NoticeEffect.ReboundGlow;
        double reboundSide = ReboundSidePad(withGlow);
        var stage = new Rect(island.X - side * _k, island.Y - 26 * _k, island.Width + 2 * side * _k, island.Height + (26 + below) * _k);
        if (rebound)
        {
            double startW = preserveWidth && _currentWidth > 0 ? _currentWidth : island.Width;
            double enterPeak = NoticeRebound.Enter(startW, _targetWidth, ReboundSpeed, _shape.Scale).Range().Most;
            double exitPeak = NoticeRebound.Return(_targetWidth, island.Width, 0, _shape.Scale).Range().Most;
            double peakW = Math.Max(Math.Max(startW, island.Width), Math.Max(enterPeak, exitPeak)) + 8;
            double cxMon = island.X + island.Width / 2;
            double topPad = withGlow ? 26 * _k : (Form == IslandForm.Notch ? 0 : Math.Max(4, _look.ShadowBlur - _look.ShadowDepth + 4) * Math.Max(1, _k));
            double botPad = withGlow ? below * _k : Math.Max(4, _look.ShadowBlur + _look.ShadowDepth + 4) * Math.Max(1, _k);
            stage.Union(new Rect(cxMon - peakW / 2 - reboundSide, island.Y - topPad, peakW + 2 * reboundSide, island.Height + topPad + botPad));
        }
        stage = Outward(stage, scale);
        stage.Intersect(new Rect(0, 0, Math.Max(1, monitor.Width), Math.Max(1, monitor.Height)));
        if (stage.IsEmpty) stage = island;
        if (preserveWidth && IsVisible && !_stageRect.IsEmpty && _stageRect.Width > 0) stage.Union(_stageRect);
        _stageRect = stage;
        _restIsland = new Rect(island.X - stage.X, island.Y - stage.Y, island.Width, island.Height);
        _cx = _restIsland.X + _restIsland.Width / 2;
        _currentWidth = rebound && preserveWidth && _currentWidth > 0 ? _currentWidth : _restIsland.Width;
        _drawnWidth = _currentWidth;
        _island = rebound ? ReboundRect(_currentWidth) : _restIsland;
        _stage.Width = stage.Width; _stage.Height = stage.Height;
        _stage.LayoutTransform = Turn(_frame.Matrix);
        bool mirrored = Mirrors(_frame);
        var upright = mirrored ? FlipY : Transform.Identity;
        _content.RenderTransform = upright; _buttons.RenderTransform = upright;
        Place(bounds, scale);
        _keepBackdrop = !rebound && slotPart is null && Form != IslandForm.Line
            && (preserveWidth || MotionAllowed && Played is (NoticeEffect.Liquid or NoticeEffect.LiquidOnly));
        SetLiquidLayersActive(!rebound);
        if (!rebound)
            foreach (var layer in Layers) { layer.Width = stage.Width; layer.Height = stage.Height; }
        _part = !rebound && PartOf(_item) is { } part ? new Rect(part.X - stage.X, part.Y - stage.Y, part.Width, part.Height) : null;
        if (rebound || _keepBackdrop)
        {
            _reboundBackdrop.Width = stage.Width;
            _reboundBackdrop.Height = stage.Height;
            _reboundBackdrop.Visibility = Visibility.Visible;
            _reboundShadowOpacity = _panel.IslandCovered ? 1 : 0;
        }
        if (rebound)
        {
            double tx = _cx - _targetWidth / 2;
            var hit = new Rect(tx, _restIsland.Y, _targetWidth, _restIsland.Height);
            Canvas.SetLeft(_hit, hit.X); Canvas.SetTop(_hit, hit.Y); _hit.Width = hit.Width; _hit.Height = hit.Height;
            _buttons.Width = hit.Width; _buttons.Height = hit.Height; _buttons.Clip = null;
            AttachContentHost(true);
            _content.Clip = null;
            _content.Width = _targetWidth; _content.Height = _restIsland.Height;
            Canvas.SetLeft(_reboundContentSlot, tx);
            Canvas.SetTop(_reboundContentSlot, _restIsland.Y);
            _reboundContentSlot.Width = _targetWidth;
            _reboundContentSlot.Height = _restIsland.Height;
            _reboundContentSlot.Visibility = Visibility.Visible;
            _shadow.Shown = 0;
            UpdateReboundClips(_currentWidth);
        }
        else
        {
            ClearReboundMotion();
            _buttons.IsHitTestVisible = true;
            if (!_keepBackdrop)
            {
                _reboundBackdrop.Visibility = Visibility.Collapsed;
                _reboundBackdrop.ClearVisuals();
            }
            _reboundContentSlot.Visibility = Visibility.Collapsed;
            _reboundContentSlot.Clip = null;
            AttachContentHost(false);
            _shadow.Shown = _keepBackdrop ? 0 : 1;
            var hit = _part ?? (Form == IslandForm.Line ? new Rect(_island.X - 12, 0, _island.Width + 24, _island.Bottom + 10) : _island);
            Canvas.SetLeft(_hit, hit.X); Canvas.SetTop(_hit, hit.Y); _hit.Width = hit.Width; _hit.Height = hit.Height;
            _buttons.Width = double.NaN; _buttons.Height = double.NaN; _buttons.Clip = null;
            Canvas.SetLeft(_content, _island.X); Canvas.SetTop(_content, _island.Y); _content.Width = _island.Width; _content.Height = _island.Height;
            var outline = IslandBorder.BuildOutline(_island.Width, _island.Height, _shape.Shoulder, new CornerRadius(_shape.TopRadius, _shape.TopRadius, _shape.BottomRadius, _shape.BottomRadius));
            var clip = _part is { } area ? StreamedGeometry.From(Geometry.Combine(outline, new RectangleGeometry(new Rect(area.X - _island.X, area.Y - _island.Y, area.Width, area.Height)), GeometryCombineMode.Intersect, null)) : outline;
            if (mirrored) { clip = clip.Clone(); clip.Transform = new ScaleTransform(1, -1, 0, _island.Height / 2); }
            _content.Clip = clip;
        }
        _still = null; _rest = null; _restRim = null; _sampled = null; _edgeBrushes = null; _rimBrush = null; _gradient = null;
    }

    private Rect OnPixels(Rect island, Rect bounds, double scale)
    {
        if (_panel.Island is { } drawn && scale > 0 && PresentationSource.FromVisual(drawn) is not null && drawn.ActualWidth > 0 && drawn.ActualHeight > 0)
        {
            var pixels = new Rect(drawn.PointToScreen(new Point(0, 0)), drawn.PointToScreen(new Point(drawn.ActualWidth, drawn.ActualHeight)));
            pixels.Offset(-_panel.ShiftPixels);
            var framed = _frame.FromScreen(new DipRect((pixels.X - bounds.Left) / scale, (pixels.Y - bounds.Top) / scale, pixels.Width / scale, pixels.Height / scale));
            var shown = new Rect(framed.X, framed.Y, framed.Width, framed.Height);
            double near = 1.5 / scale;
            if (Math.Abs(shown.X - island.X) <= near && Math.Abs(shown.Y - island.Y) <= near && Math.Abs(shown.Right - island.Right) <= near && Math.Abs(shown.Bottom - island.Bottom) <= near)
                return shown;
        }
        return Outward(island, scale, nearest: true);
    }

    private static Rect Outward(Rect r, double scale, bool nearest = false)
    {
        if (!(scale > 0) || r.IsEmpty) return r;
        double Down(double v) => (nearest ? Math.Round(v * scale, MidpointRounding.AwayFromZero) : Math.Floor(v * scale + 1e-6)) / scale;
        double Up(double v) => (nearest ? Math.Round(v * scale, MidpointRounding.AwayFromZero) : Math.Ceiling(v * scale - 1e-6)) / scale;
        double left = Down(r.Left), top = Down(r.Top), right = Math.Max(left + 1 / scale, Up(r.Right)), bottom = Math.Max(top + 1 / scale, Up(r.Bottom));
        return new Rect(left, top, right - left, bottom - top);
    }

    private static Transform Turn((double M11, double M12, double M21, double M22) m)
    {
        if (m == (1, 0, 0, 1)) return Transform.Identity;
        var transform = new MatrixTransform(new Matrix(m.M11, m.M12, m.M21, m.M22, 0, 0));
        transform.Freeze();
        return transform;
    }
    private static bool Mirrors(EdgeFrame frame) { var m = frame.Matrix; return m.M11 * m.M22 - m.M12 * m.M21 < 0; }
    private static readonly Transform FlipY = Freeze(new ScaleTransform(1, -1));

    internal void FollowPixelShift() { if (IsVisible && _stageRect.Width > 0 && _stageRect.Height > 0) Place(); }

    private void Place()
    {
        var (bounds, _, scale) = WindowsHost.MonitorScreen(_panel.HotkeyMonitor) ?? WindowsHost.PrimaryScreen();
        Place(bounds, scale);
    }
    private void Place(Rect bounds, double scale)
    {
        var onScreen = _frame.ToScreen(new DipRect(_stageRect.X, _stageRect.Y, _stageRect.Width, _stageRect.Height));
        if (!(Math.Abs(Width - onScreen.Width) <= 1e-4)) Width = onScreen.Width;
        if (!(Math.Abs(Height - onScreen.Height) <= 1e-4)) Height = onScreen.Height;
        var shift = _panel.ShiftPixels;
        int x = (int)(Math.Round(bounds.Left + onScreen.X * scale) + shift.X), y = (int)(Math.Round(bounds.Top + onScreen.Y * scale) + shift.Y);
        if (PresentationSource.FromVisual(this) is not null && VisualTreeHelper.GetDpi(this).DpiScaleX is var current && Math.Abs(current - scale) > .001)
            WindowsHost.MoveTo(this, x, y);
        double dpi = PresentationSource.FromVisual(this) is null ? scale : VisualTreeHelper.GetDpi(this).DpiScaleX;
        double left = x / dpi, top = y / dpi;
        if (!(Math.Abs(Left - left) <= 1e-4)) Left = left;
        if (!(Math.Abs(Top - top) <= 1e-4)) Top = top;
    }

    private bool _liquidLayersActive = true, _keepBackdrop;
    private void SetLiquidLayersActive(bool active)
    {
        _liquidLayersActive = active;
        foreach (var layer in Layers)
        {
            bool moving = layer == _parts || layer == _edge || layer == _beads;
            layer.Element.Visibility = active && (!_keepBackdrop || moving) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private (int ThemeGen, double Dpi, double SurfOp, double RimOp, double ContentOp, TextRenderingMode Smoothing, bool HighContrast)? _dressKey;

    private void Dress()
    {
        double dpi = PresentationSource.FromVisual(this) is null ? (WindowsHost.MonitorScreen(_panel.HotkeyMonitor) ?? WindowsHost.PrimaryScreen()).Scale : VisualTreeHelper.GetDpi(this).DpiScaleX;
        var smoothing = _panel.Island is { } island ? TextOptions.GetTextRenderingMode(island) : TextRenderingMode.Auto;
        double surfOp = _panel.Island is { } shown ? Math.Clamp(shown.SurfaceOpacity, IslandBorder.LeastSurface, 1) : 1;
        double rimOp = _panel.Island is { } edged ? Math.Clamp(edged.RimOpacity, 0, 1) : 1;
        double content = _panel.CompactContentOpacity;
        var key = (PanelTheme.Generation, dpi, surfOp, rimOp, content, smoothing, SystemParameters.HighContrast);
        bool lookChanged = _dressKey != key;
        if (lookChanged)
        {
            _dressKey = key;
            _look = NoticeLook.Current(dpi); _dpi = dpi; _sliceDpi = dpi;
            if (smoothing == TextRenderingMode.Auto) _stage.ClearValue(TextOptions.TextRenderingModeProperty);
            else TextOptions.SetTextRenderingMode(_stage, smoothing);
            _fill = null; _rim = null; _rimPen = null; _shadePen = null; _edgeBrushes = null; _edgeMask = null; _rimBrush = null; _gradient = null;
            _edgeLight = null;
            _surfaceOpacity = surfOp;
            _rimOpacity = rimOp;
            _contentLayer.Opacity = content; _reboundContentSlot.Opacity = content; _hit.Opacity = content;
        }
        if (_shape is not null && (_reboundUsed || _keepBackdrop))
        {
            DressReboundVisuals();
            RedrawReboundBackdrop(force: true);
            if (_keepBackdrop)
            {
                _edge.Fit(dpi, _stageRect.Width, _stageRect.Height);
                Paint();
            }
            return;
        }
        if (_shape is null) return;
        DressEffects();
        foreach (var layer in Layers) layer.Fit(dpi, _stageRect.Width, _stageRect.Height);
        Redraw();
    }

    private (NoticeLook Look, double Scale, bool Line, bool SeeThrough)? _layerEffects;
    private void DressEffects()
    {
        bool line = _shape is not null && Form == IslandForm.Line;
        var key = (_look, _k, line, SeeThrough);
        if (_layerEffects == key) return;
        _layerEffects = key;
        _shadow.Effect = _look.ShadowOpacity <= 0 || _look.HighContrast || SeeThrough ? null : new DropShadowEffect
        {
            Color = _look.Shadow, BlurRadius = Math.Max(0, _look.ShadowBlur), ShadowDepth = _look.ShadowDepth, Direction = 270,
            Opacity = _look.ShadowOpacity, RenderingBias = RenderingBias.Performance
        };
        _glowWide.Effect = new BlurEffect { Radius = 3.2 * 3 * _k, RenderingBias = RenderingBias.Performance };
        _shade.Effect = new BlurEffect { Radius = (line ? 7 : 5.5) * 3 * _k, RenderingBias = RenderingBias.Performance };
        _bloomSmall.Effect = new BlurEffect { Radius = 1.6 * 3 * _k, RenderingBias = RenderingBias.Performance };
        _bloomMiddle.Effect = new BlurEffect { Radius = 4 * 3 * _k, RenderingBias = RenderingBias.Performance };
        _bloomWide.Effect = new BlurEffect { Radius = 9 * 3 * _k, RenderingBias = RenderingBias.Performance };
    }

    internal void KeepAt(double scale)
    {
        double nextDpi = scale * MainWindow.SystemScale;
        if (Math.Abs(_sliceDpi - nextDpi) > 1e-4) { _sliceDpi = nextDpi; ClearReboundSlices(); if (_reboundUsed || _keepBackdrop) { DressReboundVisuals(); RedrawReboundBackdrop(force: true); } }
        if (!_reboundUsed) foreach (var layer in Layers) layer.Fit(nextDpi, _stageRect.Width, _stageRect.Height);
    }

    private void Redraw()
    {
        if (_reboundUsed) { RedrawReboundBackdrop(force: true); return; }
        foreach (var layer in Layers) layer.InvalidateVisual();
        Paint();
    }

    private void Relight()
    {
        _edgeBrushes = null;
        _edgeLight = null;
        _sliceGlowKey = null;
        _sliceGlow = null;
        _sliceEdge = null;
        if (!_reboundUsed)
            foreach (var layer in new[] { _glowWide, _glowCore, _bloomWide, _bloomMiddle, _bloomSmall, _edge }) layer.InvalidateVisual();
    }

    private bool MotionAllowed => Soft.Enabled && !_look.HighContrast;

    // What the shown item plays on this island (NoticeLevels.Effect): a notice that shows beyond the rate limit plays as a plain one.
    private NoticeEffect Played => _item is { } item
        ? NoticeLevels.Effect(item.Level, item.Subdued, Form, item.Style?.Liquid, item.Style?.Light ?? true, item.Style?.EffectiveMotion)
        : NoticeEffect.Still;

    private Color Light()
    {
        if (_item is not { Level: NoticeLevel.Glow or NoticeLevel.Persistent }) return GlowColor;
        if (_item.Level == NoticeLevel.Persistent && !OwnLooks(_item) && Notice is { } own && NoticeTones.Glow(own) is { } tone && ColorConverter.ConvertFromString(tone) is Color toned) return toned;
        if (_item.Level == NoticeLevel.Glow && !OwnLooks(_item) && Notice is { Origin: NoticeOrigin.Internal, Glow: { Length: > 0 } glow } && ColorConverter.ConvertFromString(glow) is Color lit) return lit;
        if (_item is not { Style.Color: { Length: > 0 } chosen }) return GlowColor;
        if (chosen == NoticeStyle.AppColor)
            return Notice is { } notice ? _look.AppColor(Center.Icons.AccentFor(notice, Settings.NoticeRule(notice.AppKey))) : GlowColor;
        return ColorConverter.ConvertFromString(chosen) is Color color ? color : GlowColor;
    }

    private Rect BaseRect => _reboundUsed ? _restIsland : _island;

    private (IslandForm Form, double Width, double Height, double Corner, double Shoulder) _movingKey;
    private IslandLiquid? _movingModel;
    private IslandLiquid MovingModel()
    {
        var box = BaseRect;
        var key = (Form, box.Width / _k, box.Height / _k, _shape.BottomRadius / _k, _shape.Shoulder / _k);
        if (_movingModel is not null && _movingKey == key) return _movingModel;
        _movingKey = key;
        return _movingModel = Model(true);
    }

    private IslandLiquid Model(bool liquid, double? widthOverride = null)
    {
        var form = Form;
        var box = widthOverride is null ? BaseRect : _island;
        double width = (widthOverride ?? box.Width) / _k, height = box.Height / _k;
        return form switch
        {
            IslandForm.Notch => new IslandLiquid(form, width, height, liquid: liquid, fury: Fury, corner: _shape.BottomRadius / _k, shoulder: _shape.Shoulder / _k),
            _ => new IslandLiquid(form, width, height, liquid: liquid, fury: Fury)
        };
    }

    private IslandLiquid Still => _still ??= Model(liquid: false);

    private const double Rest = .25;

    private void StartMotion(bool replay = false)
    {
        if (replay && _reboundUsed && _reboundPhase != ReboundPhase.Exit && Played is var again && again == _effect
            && UsesRebound(again, _part is not null)) { ReplayRebound(); return; }
        StopMotion(resetRebound: false);
        _awaitingStart = false;
        _replay.Stop();
        var effect = Played;
        if (!MotionAllowed || effect == NoticeEffect.Still) { Paint(); return; }
        _effect = effect;
        var light = Light();
        if (light != _light) { _light = light; Relight(); }
        else if (_edgeMoved) _edge.InvalidateVisual();

        if (UsesRebound(effect, _part is not null))
        {
            _liquid = null;
            _reboundUsed = true;
            double lit = effect == NoticeEffect.ReboundGlow ? NoticeRebound.GlowDelay + IslandLiquid.GlowLength : 0;
            _length = Math.Max(NoticeRebound.EnterSeconds, lit);
            StartReboundEnter();
            if (_item is { Persistent: true }) { _replay.Interval = AttentionCoordinator.PersistentReplay; _replay.Start(); }
            if (_item is { IsNotice: true }) Center.Playing(_panel, TimeSpan.FromSeconds(_length / Pace + Rest));
            return;
        }

        bool liquid = effect is NoticeEffect.Liquid or NoticeEffect.LiquidOnly;
        _liquid = liquid ? MovingModel() : Still;
        double litLen = effect == NoticeEffect.LiquidOnly ? 0 : NoticeLevels.EffectLength(effect == NoticeEffect.Brighten ? effect : NoticeEffect.Glow, Form);
        _length = (liquid ? Math.Max(_liquid.Settled, litLen) : litLen) + .05;
        _start = double.NaN; _t = 0;
        NoticeFrameClock.Start(_parts, Step);
        if (_item is { Persistent: true }) { _replay.Interval = AttentionCoordinator.PersistentReplay; _replay.Start(); }
        if (_item is { IsNotice: true }) Center.Playing(_panel, TimeSpan.FromSeconds(_length / Pace + Rest));
    }

    internal const int FrameLimit = 120;
    internal static void LimitFrames(Timeline animation)
    {
        if (Motion.FrameRate > FrameLimit) Timeline.SetDesiredFrameRate(animation, FrameLimit);
    }

    private bool Step(double now)
    {
        if (_liquid is null) return false;
        if (double.IsNaN(_start)) _start = Math.Min(now, Eased.Now);
        _t = Math.Max(0, now - _start) * Pace;
        if (_t >= _length) { StopMotion(resetRebound: false); return false; }
        Paint();
        return true;
    }

    private void StopMotion(bool resetRebound = true, bool keepReturn = false)
    {
        _awaitingStart = false;
        ClearReboundMotion();
        bool hadLiquid = _liquid is not null;
        _liquid = null;
        _reboundPhase = ReboundPhase.None;
        if (resetRebound)
        {
            _reboundUsed = false;
            _currentWidth = _restIsland.Width;
            _drawnWidth = _restIsland.Width;
            if (_restIsland.Width > 0) _island = _restIsland;
            if ((keepReturn || _keepBackdrop) && _restIsland.Width > 0)
            {
                _reboundBackdrop.Visibility = Visibility.Visible;
                RedrawReboundBackdrop(force: true);
                StopFades(_returnImage);
                if (_returnImage.Source is not null)
                {
                    _returnImage.Opacity = 1;
                    _returnImage.Visibility = Visibility.Visible;
                }
            }
            else
            {
                ClearReturnSnapshot();
                _reboundBackdrop.Visibility = Visibility.Collapsed;
                _reboundContentSlot.Visibility = Visibility.Collapsed;
                _reboundContentSlot.Clip = null;
                AttachContentHost(false);
                if (_item is not null && _liquidLayersActive && _shape is not null && _stageRect.Width > 0)
                {
                    _shadow.Shown = 1;
                    _body.DrawNow();
                    if (_shadow.Effect is not null) _shadow.DrawNow();
                }
            }
        }
        else
        {
            if (_reboundBackdrop.Visibility == Visibility.Visible) RedrawReboundBackdrop();
        }
        if (_liquidLayersActive)
            foreach (var layer in new[] { _shadow, _shade, _glowWide, _glowCore, _edge }) layer.SetCacheAllowed(true);
        if (hadLiquid) Paint();
    }

    private const double ShadeMost = .55, LineShadeMost = .65;

    private void Paint()
    {
        if (_shape is null || _reboundUsed) return;
        bool line = Form == IslandForm.Line, playing = _liquid is not null && _part is null, lit = playing && _effect != NoticeEffect.LiquidOnly;
        double glow = lit && !line ? IslandLiquid.GlowAt(_t) : 0;
        double breath = lit && line && _effect != NoticeEffect.Brighten ? IslandLiquid.BreathAt(_t) : 0;
        double shade = (line ? breath * LineShadeMost : glow * ShadeMost) * new ThemeColor(255, _light.R, _light.G, _light.B).Luminance;
        if (_keepBackdrop)
        {
            if (glow > 0) EnsureReboundGlowSlices();
            _glowOp = glow;
            _shadeOp = shade;
            _edgeOp = 0;
            RedrawReboundBackdrop();
        }
        else
        {
            _glowWide.Shown = _glowCore.Shown = glow;
            _shade.Shown = shade;
        }
        bool overlay = PaintOverlay(glow);
        if (!overlay && _drawingOverlay)
        {
            _drawingOverlay = false;
            _parts.DrawNow();
        }
        bool edgeLiquid = _liquid is { Liquid: true };
        _edge.SetCacheAllowed(!edgeLiquid);
        _edge.Shown = !overlay && glow > 0 ? glow * EdgeLight().Strength : 0;
        if (!overlay && glow > 0 && edgeLiquid) _edge.DrawNow();
        _bloomWide.Shown = breath * .55; _bloomMiddle.Shown = breath * .6; _bloomSmall.Shown = breath * .8;
        if (overlay) return;
        if (line) PaintLine();
        else if (_liquid is { Liquid: true } || _partsDrawn) { _parts.DrawNow(); _beads.DrawNow(); }
    }

    private (bool Moving, Color Color)? _lineDrawn;

    private void PaintLine()
    {
        bool moving = _liquid is { Liquid: true };
        if (!moving && _lineDrawn == (moving, LineColor())) return;
        _body.DrawNow();
    }

    private Brush? _fill, _rim, _gradient, _rimBrush;

    private Brush Fill => _fill ??= Freeze(new SolidColorBrush(_look.Surface));
    private double _surfaceOpacity = 1, _rimOpacity = 1;
    private bool SeeThrough => _look.Surface.A < 255 || _surfaceOpacity < 1;
    private void PushMaterial(DrawingContext drawing) { if (_surfaceOpacity < 1) drawing.PushOpacity(_surfaceOpacity); }
    private void PopMaterial(DrawingContext drawing) { if (_surfaceOpacity < 1) drawing.Pop(); }
    private Brush Rim => _rim ??= Freeze(RimAt(_look.Rim.Clone(), _rimOpacity));
    private static Brush RimAt(Brush rim, double opacity) { rim.Opacity *= opacity; return rim; }

    private Geometry? _rest;

    private double[] _outs = [];
    private readonly List<int> _kept = [];
    private Point[] _at = [];
    private Vector[] _normal = [];
    private double[] _out = [];
    private readonly List<Point> _run = [];
    private (IslandLiquid Model, double Time)? _sampled;
    private const double Fine = .05;
    private const int Span = 24;

    private IslandLiquid Sample()
    {
        var moving = _liquid is { Liquid: true } ? _liquid : null;
        var model = moving ?? Still;
        double time = moving is null ? 0 : _t;
        if (_sampled is { } made && ReferenceEquals(made.Model, model) && made.Time == time) return model;
        var outline = model.OutlinePoints;
        int count = outline.Length;
        if (_outs.Length < count) _outs = new double[count];
        if (moving is null) Array.Clear(_outs, 0, count); else moving.EdgeOuts(time, _outs);
        _kept.Clear();
        for (int a = 0; a < count;)
        {
            _kept.Add(a);
            if (a == count - 1) break;
            int b = a + 1;
            ref readonly var at = ref outline[a];
            bool rest = _outs[a] == 0 && _outs[b] == 0;
            for (; b < count - 1 && b - a < Span; b++)
            {
                ref readonly var next = ref outline[b + 1];
                if (next.Nx != at.Nx || next.Ny != at.Ny) break;
                if (rest && _outs[b + 1] == 0) continue;
                rest = false;
                double step = (_outs[b + 1] - _outs[a]) / (b + 1 - a);
                bool fits = true;
                for (int j = a + 1; j <= b && fits; j++) fits = Math.Abs(_outs[j] - _outs[a] - step * (j - a)) <= Fine;
                if (!fits) break;
            }
            a = b;
        }
        int kept = _kept.Count;
        if (_at.Length < kept) { _at = new Point[kept]; _normal = new Vector[kept]; _out = new double[kept]; }
        for (int k = 0; k < kept; k++)
        {
            ref readonly var p = ref outline[_kept[k]];
            _at[k] = new Point(_island.X + p.X * _k, _island.Y + p.Y * _k);
            _normal[k] = new Vector(p.Nx * _k, p.Ny * _k);
            _out[k] = _outs[_kept[k]];
        }
        _sampled = (model, time);
        return model;
    }

    private Point At(int k, double off) => _at[k] + _normal[k] * off;
    private Point Off(int k, double off) => _at[k] + _normal[k] * (_out[k] + off);

    private Point Inside(int k, int from, int to, double depth)
    {
        var point = Off(k, 0);
        var along = Off(Math.Min(to, k + 1), 0) - Off(Math.Max(from, k - 1), 0);
        var across = new Vector(along.Y, -along.X);
        double length = across.Length;
        if (!(length > 1e-9)) return point - _normal[k] / _k * depth;
        across /= length;
        return across * _normal[k] < 0 ? point + across * depth : point - across * depth;
    }

    private Geometry RestOutline()
    {
        if (_rest is not null) return _rest;
        var box = BaseRect;
        if (Form == IslandForm.Line)
        {
            double r = box.Height / 2;
            return _rest = Freeze(new RectangleGeometry(box, r, r));
        }
        var outline = IslandBorder.BuildOutline(box.Width, box.Height, _shape.Shoulder, new CornerRadius(_shape.TopRadius, _shape.TopRadius, _shape.BottomRadius, _shape.BottomRadius)).Clone();
        outline.Transform = new TranslateTransform(box.X, box.Y);
        return _rest = Freeze(outline);
    }

    private Pen? _rimPen, _shadePen;

    private Pen RimPen() => _rimPen ??= Freeze(new Pen(Rim, _look.RimWidth * 2) { LineJoin = PenLineJoin.Round });
    private Pen ShadePen() => _shadePen ??= Freeze(new Pen(Brushes.Black, 4 * _k) { LineJoin = PenLineJoin.Round });

    private Geometry? _restRim;
    private Geometry RestRim()
    {
        if (_restRim is not null) return _restRim;
        var corners = new CornerRadius(_shape.TopRadius, _shape.TopRadius, _shape.BottomRadius, _shape.BottomRadius);
        var box = BaseRect;
        if (Form == IslandForm.Line || !IslandBorder.IsTopDocked(_shape.Shoulder, corners)) return _restRim = RestOutline();
        var rim = IslandBorder.BuildOutline(box.Width, box.Height, _shape.Shoulder, corners, openTop: true).Clone();
        rim.Transform = new TranslateTransform(box.X, box.Y);
        return _restRim = Freeze(rim);
    }

    private void DrawShadow(DrawingContext drawing)
    {
        if (_reboundUsed || _shadow.Effect is null || Form == IslandForm.Line || _part is not null) return;
        drawing.DrawGeometry(Fill, null, RestOutline());
    }

    private void DrawBody(DrawingContext drawing)
    {
        if (_reboundUsed) return;
        if (Form == IslandForm.Line) { DrawLine(drawing); return; }
        var body = RestOutline();
        if (_part is { } part) drawing.PushClip(new RectangleGeometry(part));
        PushMaterial(drawing);
        drawing.DrawGeometry(Fill, null, body);
        if (_look.Gradient is { } gradient) drawing.DrawGeometry(gradient, null, body);
        if (_look.Pattern is { } pattern) drawing.DrawGeometry(pattern, null, body);
        PopMaterial(drawing);
        if (_look.RimWidth > 0)
        {
            drawing.PushClip(body);
            drawing.DrawGeometry(null, RimPen(), RestRim());
            drawing.Pop();
        }
        if (_part is not null) drawing.Pop();
    }

    private void DrawShade(DrawingContext drawing)
    {
        if (_reboundUsed || _part is not null) return;
        if (Form == IslandForm.Line)
        {
            double grow = 4 * _k, half = _island.Height / 2 + grow;
            drawing.DrawRoundedRectangle(Brushes.Black, null, new Rect(_island.X - grow, _island.Y - grow + 3 * _k, _island.Width + 2 * grow, 2 * half), half, half);
            return;
        }
        drawing.DrawGeometry(Brushes.Black, ShadePen(), RestOutline());
    }

    private const double EdgeMost = .9;
    private static readonly (double Depth, double Alpha)[] EdgeSteps = MakeEdgeSteps();
    private Brush[]? _edgeBrushes;
    private Point[] _edgeLine = [];

    private static (double Depth, double Alpha)[] MakeEdgeSteps()
    {
        double[] depths = [6, 5, 4.1, 3.3, 2.6, 2, 1.5, 1, .6];
        var steps = new (double, double)[depths.Length];
        double outer = 0;
        for (int i = 0; i < depths.Length; i++)
        {
            double target = EdgeMost * Math.Exp(-Math.Pow(depths[i] / 2.2, 1.3));
            steps[i] = (depths[i], 1 - (1 - target) / (1 - outer));
            outer = target;
        }
        return steps;
    }

    private (Color Color, double Strength)? _edgeLight;
    private (Color Color, double Strength) EdgeLight() => _edgeLight ??= ResolveEdgeLight();

    private (Color Color, double Strength) ResolveEdgeLight()
    {
        if (_light != GlowColor) return (_look.AppColor(_light), 1);
        var text = ColorConverter.ConvertFromString(_look.Primary) is Color primary ? Color.FromRgb(primary.R, primary.G, primary.B) : GlowColor;
        bool darker = new ThemeColor(255, text.R, text.G, text.B).Luminance < new ThemeColor(255, _look.Surface.R, _look.Surface.G, _look.Surface.B).Luminance;
        return (text, darker ? .55 : 1);
    }

    private const double EdgeInset = 1.25;

    private Brush? _edgeMask;
    private void DrawEdgeLight(DrawingContext drawing)
    {
        _edgeMoved = false;
        if (_reboundUsed || _part is not null || Form == IslandForm.Line) return;
        Sample();
        int count = _kept.Count;
        if (count < 3) return;
        _edgeMoved = _liquid is { Liquid: true };
        var (color, _) = EdgeLight();
        bool notch = Form == IslandForm.Notch;
        if (_edgeBrushes is null)
        {
            (double, double)[] stops = notch ? [(0, .6), (.06, .72), (.28, 1), (.72, 1), (.94, .72), (1, .6)] : [(0, .6), (.12, .78), (.32, 1), (.68, 1), (.88, .78), (1, .6)];
            _edgeBrushes = [.. EdgeSteps.Select(step => (Brush)Fade(_island.X, _island.Right, stops, color, step.Alpha))];
        }
        if (notch) drawing.PushOpacityMask(_edgeMask ??= Freeze(new LinearGradientBrush(Colors.Transparent, Colors.Black, new Point(0, _island.Y + _k), new Point(0, _island.Y + Math.Max(2 * _k, _shape.Shoulder * 7 / 16)))
            { MappingMode = BrushMappingMode.Absolute }));
        if (_edgeLine.Length < count) _edgeLine = new Point[count];
        for (int k = 0; k < count; k++) _edgeLine[k] = Off(k, -EdgeInset);
        for (int step = 0; step < EdgeSteps.Length; step++)
        {
            double depth = EdgeInset + EdgeSteps[step].Depth;
            var band = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var g = band.Open())
            {
                g.BeginFigure(_edgeLine[0], true, true);
                _run.Clear();
                for (int k = 1; k < count; k++) _run.Add(_edgeLine[k]);
                if (notch) for (int k = count - 1; k >= 0; k--) _run.Add(Off(k, -depth));
                g.PolyLineTo(_run, true, false);
                if (!notch)
                {
                    g.BeginFigure(Off(0, -depth), true, true);
                    _run.Clear();
                    for (int k = 1; k < count; k++) _run.Add(Off(k, -depth));
                    g.PolyLineTo(_run, true, false);
                }
            }
            band.Freeze();
            drawing.DrawGeometry(_edgeBrushes[step], null, band);
        }
        if (notch) drawing.Pop();
    }

    private Brush OnIsland(Brush brush)
    {
        if (brush is not LinearGradientBrush { MappingMode: BrushMappingMode.RelativeToBoundingBox } relative) return brush;
        var absolute = relative.Clone();
        absolute.MappingMode = BrushMappingMode.Absolute;
        absolute.StartPoint = new Point(_island.X + relative.StartPoint.X * _island.Width, _island.Y + relative.StartPoint.Y * _island.Height);
        absolute.EndPoint = new Point(_island.X + relative.EndPoint.X * _island.Width, _island.Y + relative.EndPoint.Y * _island.Height);
        return Freeze(absolute);
    }

    private void DrawParts(DrawingContext drawing)
    {
        _partsDrawn = false;
        if (_drawingOverlay && _overlay is not null) { _overlay.Draw(drawing, _island); return; }
        if (_liquid is not { Liquid: true } || Form == IslandForm.Line || _part is not null) return;
        Sample();
        double rim = _look.RimWidth, seam = SeeThrough ? 0 : Math.Max(1, rim + .5) / _k;
        const double Least = .04;
        StreamGeometry? swells = null, rims = null;
        StreamGeometryContext? g = null, r = null;
        int count = _kept.Count;
        for (int k = 0; k < count; k++)
        {
            if (!(_out[k] > Least)) continue;
            int from = Math.Max(0, k - 1);
            while (k < count && _out[k] > Least) k++;
            int to = Math.Min(count - 1, k);
            g ??= (swells = new StreamGeometry { FillRule = FillRule.Nonzero }).Open();
            g.BeginFigure(At(from, -seam), true, true);
            _run.Clear();
            for (int j = from; j <= to; j++) _run.Add(Off(j, 0));
            for (int j = to; j > from; j--) _run.Add(At(j, -seam));
            g.PolyLineTo(_run, true, false);
            if (!(rim > 0)) continue;
            r ??= (rims = new StreamGeometry { FillRule = FillRule.Nonzero }).Open();
            r.BeginFigure(Off(from, 0), true, true);
            _run.Clear();
            for (int j = from + 1; j <= to; j++) _run.Add(Off(j, 0));
            for (int j = to; j >= from; j--) _run.Add(Inside(j, from, to, rim));
            r.PolyLineTo(_run, true, false);
        }
        g?.Close(); r?.Close();
        if (swells is not null)
        {
            swells.Freeze();
            PushMaterial(drawing);
            drawing.DrawGeometry(Fill, null, swells);
            if (_look.Gradient is { } gradient) drawing.DrawGeometry(_gradient ??= OnIsland(gradient), null, swells);
            if (_look.Pattern is { } pattern) drawing.DrawGeometry(pattern, null, swells);
            PopMaterial(drawing);
            if (rims is not null)
            {
                rims.Freeze();
                drawing.DrawGeometry(_rimBrush ??= OnIsland(Rim), null, rims);
            }
            _partsDrawn = true;
        }
    }

    private void DrawBeads(DrawingContext drawing)
    {
        if (_drawingOverlay || _liquid is not { Liquid: true } liquid || Form == IslandForm.Line || _part is not null) return;
        liquid.Beads(_t, _circles);
        if (_circles.Count == 0) return;
        var beads = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var b = beads.Open())
            foreach (var c in _circles) Circle(b, _island.X + c.X * _k, _island.Y + c.Y * _k, c.R * _k);
        beads.Freeze();
        PushMaterial(drawing);
        drawing.DrawGeometry(Fill, null, beads);
        PopMaterial(drawing);
        _partsDrawn = true;
    }

    private double LineLight => _effect switch { NoticeEffect.Brighten => IslandLiquid.FlashAt(_t), NoticeEffect.LiquidOnly => 0, _ => IslandLiquid.BreathAt(_t) };

    private Color LineColor()
    {
        var color = PanelTheme.ColorOf("indicator");
        if (_liquid is null) return color;
        double b = LineLight * .85;
        var flash = _light == GlowColor ? LineFlash : _light;
        return Color.FromArgb((byte)Math.Round(color.A + (flash.A - color.A) * b), (byte)Math.Round(color.R + (flash.R - color.R) * b),
            (byte)Math.Round(color.G + (flash.G - color.G) * b), (byte)Math.Round(color.B + (flash.B - color.B) * b));
    }

    private void DrawLine(DrawingContext drawing)
    {
        var lit = LineColor();
        _lineDrawn = (_liquid is { Liquid: true }, lit);
        if (_liquid is not { Liquid: true } liquid)
        {
            PushMaterial(drawing);
            drawing.DrawGeometry(Freeze(new SolidColorBrush(lit)), null, RestOutline());
            PopMaterial(drawing);
            return;
        }
        double cx = _island.X + _island.Width / 2, cy = _island.Y + _island.Height / 2, h0 = liquid.Height / 2;
        double left = -liquid.LineEnd(_t, -1) + h0, right = liquid.LineEnd(_t, 1) - h0;
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var g = geometry.Open())
        {
            int n = Math.Max(4, (int)Math.Ceiling((right - left) / .5));
            g.BeginFigure(new Point(cx + left * _k, cy + liquid.LineHalf(left, _t) * _k), true, true);
            for (int i = 1; i <= n; i++) { double x = left + (right - left) * i / n; g.LineTo(new Point(cx + x * _k, cy + liquid.LineHalf(x, _t) * _k), true, false); }
            for (int i = n; i >= 0; i--) { double x = left + (right - left) * i / n; g.LineTo(new Point(cx + x * _k, cy - liquid.LineHalf(x, _t) * _k), true, false); }
            Circle(g, cx + left * _k, cy, liquid.LineHalf(left, _t) * _k);
            Circle(g, cx + right * _k, cy, liquid.LineHalf(right, _t) * _k);
            liquid.LineDrops(_t, _circles, _necks);
            foreach (var c in _circles) Circle(g, cx + c.X * _k, cy + c.Y * _k, c.R * _k);
            foreach (var neck in _necks) NeckFigure(g, neck, cx, cy);
        }
        geometry.Freeze();
        PushMaterial(drawing);
        drawing.DrawGeometry(Freeze(new SolidColorBrush(lit)), null, geometry);
        PopMaterial(drawing);
    }

    private void DrawGlow(DrawingContext drawing, bool wide)
    {
        if (_reboundUsed || Form == IslandForm.Line || _part is not null) return;
        var box = BaseRect;
        var model = Still;
        var band = new StreamGeometry { FillRule = FillRule.EvenOdd };
        LinearGradientBrush brush;
        if (Form == IslandForm.Capsule)
        {
            double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
            double left = -model.Width / 2, right = model.Width / 2;
            var (outer, inner) = model.CapsuleRing(left, right, wide ? 10 : 3.4);
            using (var c = band.Open()) { Polygon(c, outer, cx, cy); Polygon(c, inner, cx, cy); }
            brush = Fade(cx + left * _k, cx + right * _k, [(0, .6), (.12, .78), (.32, 1), (.68, 1), (.88, .78), (1, .6)]);
        }
        else
        {
            using (var c = band.Open()) Polygon(c, model.NotchBand(wide ? 12 : 3.8), box.X, box.Y);
            brush = Fade(box.X, box.Right, [(0, .6), (.06, .72), (.28, 1), (.72, 1), (.94, .72), (1, .6)]);
        }
        band.Freeze();
        drawing.DrawGeometry(brush, null, band);
    }

    private void DrawBloom(DrawingContext drawing, double grow, double drop)
    {
        if (Form != IslandForm.Line) return;
        double cx = _island.X + _island.Width / 2, cy = _island.Y + _island.Height / 2;
        double half = _island.Height / 2 + grow * _k, reach = _island.Width / 2 + grow * _k;
        drawing.DrawRoundedRectangle(Freeze(new SolidColorBrush(_light)), null, new Rect(cx - reach, cy + drop * _k - half, 2 * reach, 2 * half), half, half);
    }

    private LinearGradientBrush Fade(double from, double to, (double Offset, double Alpha)[] stops) => Fade(from, to, stops, _light, 1);

    private static LinearGradientBrush Fade(double from, double to, (double Offset, double Alpha)[] stops, Color color, double strength)
    {
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(from, 0), EndPoint = new Point(Math.Max(from + 1, to), 0) };
        foreach (var (offset, alpha) in stops) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * strength * 255), color.R, color.G, color.B), offset));
        brush.Freeze();
        return brush;
    }

    private void Polygon(StreamGeometryContext g, List<LiquidPoint> points, double ox, double oy)
    {
        if (points.Count < 3) return;
        g.BeginFigure(new Point(ox + points[0].X * _k, oy + points[0].Y * _k), true, true);
        for (int i = 1; i < points.Count; i++) g.LineTo(new Point(ox + points[i].X * _k, oy + points[i].Y * _k), true, false);
    }

    private static void Circle(StreamGeometryContext g, double x, double y, double r)
    {
        if (!(r > 0)) return;
        g.BeginFigure(new Point(x - r, y), true, true);
        g.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
        g.ArcTo(new Point(x - r, y), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
    }

    private void NeckFigure(StreamGeometryContext g, IslandLiquid.Neck n, double ox, double oy)
    {
        Point P(LiquidPoint p) => new(ox + p.X * _k, oy + p.Y * _k);
        g.BeginFigure(P(n.P1), true, true);
        g.BezierTo(P(n.H1), P(n.H3), P(n.P3), true, false);
        g.LineTo(P(n.P4), true, false);
        g.BezierTo(P(n.H4), P(n.H2), P(n.P2), true, false);
    }

    private static T Freeze<T>(T freezable) where T : Freezable { if (freezable.CanFreeze) freezable.Freeze(); return freezable; }

    private TrackNoticeContent? Track => _item is { Kind: AttentionKind.Track } ? _item.Payload as TrackNoticeContent : null;

    private (string Title, string Summary) Texts(bool spoken = false)
    {
        if (_item is { Kind: AttentionKind.Summary, Payload: int count })
            return (NoticeText.Count(count), Loc.S("islandnotice.arrived_while_edgebar_kept_quiet"));
        if (Track is { } track) return (track.Title, track.Artist);
        if (Notice is not { } notice) return ("", "");
        var (title, summary) = NoticeText.Presented(notice, !Settings.CodesHidden ? CodeMask.Off : spoken ? CodeMask.Spoken : CodeMask.Dots);
        if (NoticeClock.Live(notice.Timing, DateTimeOffset.UtcNow, TimeZoneInfo.Local) is { } live) summary = live;
        if (title.Length == 0) title = notice.AppName;
        if (_item is { Count: > 1 } item) summary = (summary.Length > 0 ? summary + " · " : "") + NoticeText.Count(item.Count);
        return (title, summary);
    }

    private TextBlock? _announced;

    private string TitleInk()
    {
        if (_look.HighContrast || Notice is not { Origin: NoticeOrigin.Internal, Ink: { Length: > 0 } ink }) return _look.Primary;
        if (ink.StartsWith('#')) return PanelTheme.Readable(ink, PanelThemes.TextContrast);
        try { return PanelTheme.Hex(ink); } catch (KeyNotFoundException) { return _look.Primary; }
    }

    private NoticeAlign Align => Notice?.Align ?? NoticeAlign.Center;

    private void BuildContent() => BuildContentCore(_reboundUsed ? _targetWidth : _island.Width, measureOnly: false, out _, out _);

    private double BuildContentCore(double layoutWidth, bool measureOnly, out bool usedIcon, out double buttons)
    {
        if (!measureOnly)
        {
            ClearContent();
            _buttons.Children.Clear();
            _announced = null;
        }
        usedIcon = false; buttons = 0;
        if (_item is null || Form == IslandForm.Line) return 0;
        double scale = _shape.Scale, inset = _shape.Inset, available = Math.Max(0, layoutWidth - 2 * inset);
        double origin = 0;
        if (_part is { } part)
        {
            inset = Math.Round(4 * scale);
            origin = part.X - _island.X;
            available = Math.Max(0, part.Width - 2 * inset);
        }
        double plate = Math.Round(20 * scale), gap = Math.Round(8 * scale);
        double buttonsUsed = buttons = BuildButtons(scale, inset, available, measureOnly);
        available = Math.Max(0, available - buttonsUsed);
        double trailingUsed = BuildTrailing(scale, origin + inset, available, gap, measureOnly);
        available = Math.Max(0, available - trailingUsed);
        bool withIcon = (OwnLooks(_item) || Notice?.HideIcon != true) && available >= plate + gap + 48 * scale;
        usedIcon = withIcon;
        if (!withIcon) plate = gap = 0;
        var (title, summary) = Texts();
        if (measureOnly)
        {
            string chain = UI.PanelFont.Source;
            var mainStyle = new TextStyle(chain, (float)(12.5 * scale), FontWeights.SemiBold.ToOpenTypeWeight());
            string fullText = summary.Length > 0 ? title + "  " + summary : title;
            TextTail? tail = summary.Length > 0 ? new TextTail(title.Length, new TextStyle(chain, (float)(12 * scale), FontWeights.Normal.ToOpenTypeWeight())) : null;
            double measuredW = fullText.Length > 0 ? DirectTextRenderer.Current.Layout(new LayoutRequest(fullText, mainStyle, Tail: tail)).Metrics.WidthIncludingTrailingWhitespace : 0;
            double measuredWords = (withIcon ? plate + gap : 0) + Math.Ceiling(measuredW) + 2 * scale;
            return 2 * inset + buttonsUsed + Math.Max(trailingUsed + measuredWords, buttonsUsed > 0 ? NoticeActions.WordsRoom * scale : 0);
        }
        var line = new BrowserLabel { FontFamily = UI.PanelFont, FontSize = 12.5 * scale, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
        line.Inlines.Add(new Run(title) { FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(TitleInk()) });
        if (summary.Length > 0) line.Inlines.Add(new Run("  " + summary) { Foreground = UI.Brush(_look.Secondary), FontSize = 12 * scale });
        Directed(line, title + summary);
        double viewport = Math.Max(0, available - plate - gap);
        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = line.DesiredSize.Width;
        double words = (withIcon ? plate + gap : 0) + Math.Ceiling(width) + 2 * scale;
        if (measureOnly) return 2 * inset + buttonsUsed + Math.Max(trailingUsed + words, buttonsUsed > 0 ? NoticeActions.WordsRoom * scale : 0);
        var icon = withIcon ? Plate(plate) : new Canvas();
        double middle = CompactLine.Middle(_island.Height, _dpi);
        Canvas.SetTop(icon, middle - plate / 2);
        _content.Children.Add(icon);
        var (said, saidSummary) = Settings.CodesHidden ? Texts(spoken: true) : (title, summary);
        string spoken = (Notice?.AppName is { Length: > 0 } app ? app + ": " : "") + (saidSummary.Length > 0 ? said + ", " + saidSummary : said);
        AutomationProperties.SetName(line, spoken);
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        _announced = line;
        double shift = NoticeAligns.Shift(viewport, width, Align);
        Canvas.SetLeft(icon, origin + inset + shift);
        var window = new Canvas { Width = viewport - shift, Height = _island.Height, ClipToBounds = true };
        Canvas.SetLeft(window, origin + inset + shift + plate + gap);
        _content.Children.Add(window);
        CompactLine.Centre(line, _island.Height / 2, _dpi);
        window.Children.Add(line);
        if (width <= viewport) return layoutWidth;
        if (!Soft.Enabled) { line.Width = viewport; line.TextTrimming = TextTrimming.CharacterEllipsis; return layoutWidth; }
        Scroll(line, width - viewport, (width - viewport) / (32 * scale));
        return layoutWidth;
    }

    private Action? _scrollStop;

    private void ClearContent()
    {
        _scrollStop?.Invoke(); _scrollStop = null;
        _content.Children.Clear();
    }

    private const double ScrollHold = 1.2;

    private void Scroll(TextBlock line, double travel, double seconds)
    {
        var move = new TranslateTransform();
        line.RenderTransform = move;
        bool stopped = false, atEnd = false;
        var hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(ScrollHold) };
        hold.Tick += (_, _) =>
        {
            hold.Stop();
            if (stopped) return;
            if (atEnd) { atEnd = false; move.X = 0; hold.Start(); return; }
            var carry = new DoubleAnimation(0, -travel, TimeSpan.FromSeconds(Math.Max(.01, seconds))) { FillBehavior = FillBehavior.Stop };
            LimitFrames(carry);
            carry.Completed += (_, _) => { if (stopped) return; atEnd = true; hold.Start(); };
            move.X = -travel;
            move.BeginAnimation(TranslateTransform.XProperty, carry);
        };
        hold.Start();
        _scrollStop = () => { stopped = true; hold.Stop(); move.BeginAnimation(TranslateTransform.XProperty, null); };
    }

    private double BuildButtons(double scale, double inset, double available, bool measureOnly = false)
    {
        if (_item is not { Kind: AttentionKind.Notice } || Notice is not { } notice) return 0;
        bool ask = AgentAsk(notice) is not null;
        var panel = _panel.PanelSettings;
        if (!NoticeActions.OnIsland(panel.ClickToExpand, panel.OpenDelay, Form, _part is not null, Settings.NoticeHoverStays, ask)) return 0;
        bool offerCode = !ClipboardNotices.Owns(notice) && !MemoryNotice.Owns(notice) && NoticeCodes.Code(notice, Settings.NoticeCodeCopy) is not null;
        var picked = !ask ? NoticeActions.Pick(Center.Buttons(notice), offerCode, Center.CanOpen(notice))
            : notice.Questions.Count > 0 ? NoticeActions.ForQuestions(notice.Questions) : NoticeActions.ForApproval(Center.Buttons(notice));
        if (picked.Count == 0) return 0;
        double islandHeight = _restMonitor.Height > 0 ? _restMonitor.Height : _island.Height;
        double height = Math.Round(Math.Min(22 * scale, Math.Max(12, islandHeight - 8 * scale))), gap = Math.Round(6 * scale), side = Math.Round(9 * scale);
        double labelRoom = Math.Clamp(available - NoticeActions.WordsRoom * scale - 2 * side - gap, 28 * scale, NoticeActions.LabelRoom * scale);
        bool cut = false;
        if (measureOnly)
        {
            var btnStyle = new TextStyle(UI.PanelFont.Source, (float)(11.5 * scale), FontWeights.SemiBold.ToOpenTypeWeight());
            double MeasureBtn(NoticeActions.Button button)
            {
                string text = button.Label;
                double w = text.Length > 0 ? DirectTextRenderer.Current.Layout(new LayoutRequest(text, btnStyle)).Metrics.WidthIncludingTrailingWhitespace : 0;
                if (w > labelRoom)
                {
                    if (button.Short is { } shorter)
                    {
                        w = shorter.Length > 0 ? DirectTextRenderer.Current.Layout(new LayoutRequest(shorter, btnStyle)).Metrics.WidthIncludingTrailingWhitespace : 0;
                    }
                    else if (button.Kind == NoticeActions.ButtonKind.Choice) cut = true;
                }
                return Math.Ceiling(Math.Min(w, labelRoom)) + 2 * side;
            }
            var widths = new double[picked.Count];
            for (int i = 0; i < picked.Count; i++) widths[i] = MeasureBtn(picked[i]);
            int fitCount = NoticeActions.Fit(widths, gap, available, NoticeActions.WordsRoom * scale);
            if (picked[0].Kind == NoticeActions.ButtonKind.Choice && (fitCount < widths.Length || cut))
            {
                double ansW = MeasureBtn(NoticeActions.AnswerOnPage);
                fitCount = NoticeActions.Fit([ansW], gap, available, NoticeActions.WordsRoom * scale);
                return fitCount == 0 ? 0 : ansW + gap;
            }
            if (fitCount == 0) return 0;
            double sumW = gap * (fitCount - 1);
            for (int i = 0; i < fitCount; i++) sumW += widths[i];
            return sumW + gap;
        }
        var faces = picked.Select(Face).ToList();
        int shown = NoticeActions.Fit([.. faces.Select(face => face.DesiredSize.Width)], gap, available, NoticeActions.WordsRoom * scale);
        if (picked[0].Kind == NoticeActions.ButtonKind.Choice && (shown < faces.Count || cut))
        {
            faces = [Face(NoticeActions.AnswerOnPage)];
            shown = NoticeActions.Fit([faces[0].DesiredSize.Width], gap, available, NoticeActions.WordsRoom * scale);
        }
        if (shown == 0) return 0;
        double total = faces.Take(shown).Sum(face => face.DesiredSize.Width) + gap * (shown - 1);
        if (measureOnly) return total + gap;
        double x = inset + available - total;
        foreach (var face in faces.Take(shown))
        {
            Canvas.SetLeft(face, x); Canvas.SetTop(face, CompactLine.Top(_island.Height, height, _dpi));
            _buttons.Children.Add(face);
            x += face.DesiredSize.Width + gap;
        }
        return total + gap;

        Border Face(NoticeActions.Button button)
        {
            var label = new BrowserLabel
            {
                Text = button.Label, FontFamily = UI.PanelFont, FontSize = 11.5 * scale, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
                MaxWidth = labelRoom, Foreground = button.Primary ? Freeze(new SolidColorBrush(Color.FromRgb(_look.Surface.R, _look.Surface.G, _look.Surface.B))) : UI.Brush(_look.Primary)
            };
            if (button.Short is { } brief || button.Kind == NoticeActions.ButtonKind.Choice)
            {
                label.MaxWidth = double.PositiveInfinity;
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (label.DesiredSize.Width > labelRoom)
                {
                    if (button.Short is { } shorter) label.Text = shorter;
                    else cut = true;
                }
                label.MaxWidth = labelRoom;
            }
            CompactLine.Centre(label, height / 2, _dpi);
            var face = new Border
            {
                Height = height, CornerRadius = new CornerRadius(height / 2), Padding = new Thickness(side, 0, side, 0), Child = label,
                Background = UI.Brush(button.Primary ? _look.Primary : _look.Fill), Cursor = Cursors.Hand, SnapsToDevicePixels = true
            };
            AutomationProperties.SetName(face, button.Label);
            if (!button.Primary)
            {
                face.MouseEnter += (_, _) => face.Background = UI.Brush(_look.Hover);
                face.MouseLeave += (_, _) => face.Background = UI.Brush(_look.Fill);
            }
            else
            {
                face.MouseEnter += (_, _) => face.Opacity = .86;
                face.MouseLeave += (_, _) => face.Opacity = 1;
            }
            face.MouseEnter += (_, _) => _hoverOpen.Stop();
            face.MouseLeave += (_, _) => { if (_hit.IsMouseOver || OverGap()) RestHover(); };
            face.MouseLeftButtonDown += (_, e) => e.Handled = true;
            face.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_item is not null && !_leaving) Press(notice, button); };
            face.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return face;
        }
    }

    private async void Press(Notice notice, NoticeActions.Button button)
    {
        if (_pressing) return;
        _pressing = true;
        try
        {
            switch (button.Kind)
            {
                case NoticeActions.ButtonKind.Sender when button.Action is { } action && AgendaReminders.Owns(notice):
                    _panel.AgendaReminderAction(notice, action.Key);
                    break;
                case NoticeActions.ButtonKind.Sender when button.Action is { } action:
                    await Center.RunAsync(notice, action);
                    break;
                case NoticeActions.ButtonKind.CopyCode:
                    if (NoticeCodes.Code(notice, Settings.NoticeCodeCopy) is { } code && NoticeCodeClipboard.Copy(code.CopyText)) { Center.Hub.MarkViewed(notice.Id); Center.Withdraw(notice.Id); }
                    break;
                case NoticeActions.ButtonKind.Choice when button.Answer is { } answer:
                    Center.Answer(notice, [answer]);
                    break;
                case NoticeActions.ButtonKind.Page:
                    OpenPage(byKey: false, acted: true);
                    break;
                case NoticeActions.ButtonKind.OpenApp:
                    bool opened = await Center.OpenAsync(notice);
                    if (_item is null || _leaving || Notice?.Id != notice.Id) break;
                    if (opened) Center.Dismiss(_panel, reportToSource: false); else OpenPage(byKey: false, acted: true);
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or System.ComponentModel.Win32Exception) { }
        finally { _pressing = false; }
    }

    private bool _pressing;

    private FrameworkElement Plate(double size)
    {
        if (Track is { } track) return MusicVisuals.Cover(track.Cover, size, Math.Round(size * .22), look: PanelTheme.Main);
        var notice = Notice;
        if (notice is not null && QuotaNotices.IslandMark(notice, Settings, PanelLook.Of(_panel), size) is { } quota) return quota;
        if (OwnMark(size) is { } mark) return mark;
        if (notice is not null && NoticeLetter.ShowsPicture(notice, Settings) && Center.Icons.Get(notice.Picture, out _) is { } avatar) return NoticeLetter.Round(avatar, size);
        var image = _item?.Kind == AttentionKind.Summary ? null : Center.Icons.Get(notice?.IconRef, out _);
        var accent = notice is null ? PanelTheme.ColorOf("accent") : _look.AppColor(Center.Icons.AccentFor(notice, Settings.NoticeRule(notice.AppKey)));
        if (notice is not null && _item?.Kind != AttentionKind.Summary) return CompactStacks.Icon(image, size, _shape.Scale, PanelLook.Of(_panel), notice.AppName, accent, notice.IconRef);
        return NoticeLetter.Plate(notice?.AppName, size, accent, bell: notice is null, look: PanelLook.Of(_panel));
    }

    private void IconLoaded(string iconRef)
    {
        if (_shape is null || _leaving || Notice?.IconRef != iconRef && Notice?.Picture != iconRef && !OwnMarkIcon(iconRef)) return;
        BuildContent();
    }

    internal static TextBlock Directed(TextBlock block) => Directed(block, block.Text);

    private static TextBlock Directed(TextBlock block, string text)
    {
        block.FlowDirection = NoticeText.RightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        return block;
    }

    private void Announce()
    {
        if (Track is not null) return;
        if (_announced is null || !AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        (UIElementAutomationPeer.FromElement(_announced) ?? UIElementAutomationPeer.CreatePeerForElement(_announced))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static DoubleAnimation Fade(double to, double milliseconds, Action? completed = null)
    {
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(Math.Max(1, milliseconds))) { EasingFunction = Soft.Out };
        LimitFrames(animation);
        if (completed is not null) animation.Completed += (_, _) => completed();
        return animation;
    }

    private sealed class Layer : FrameworkElement
    {
        public Action<DrawingContext>? Draw;
        public Func<bool>? Ready;
        private readonly Canvas? _keeper;
        private readonly BitmapCache? _picture;
        private readonly Bounds? _bounds;
        private readonly DrawingVisual _drawn = new();
        public Layer(bool kept = false)
        {
            IsHitTestVisible = false;
            AddVisualChild(_drawn);
            if (!kept) return;
            _picture = new BitmapCache { SnapsToDevicePixels = true };
            _keeper = new Canvas { IsHitTestVisible = false, Children = { (_bounds = new Bounds()), this } };
        }
        public UIElement Element => (UIElement?)_keeper ?? this;
        private bool _pendingDrawing;
        private bool _allowCache = true;
        public void SetCacheAllowed(bool allowed)
        {
            _allowCache = allowed;
            if (_keeper is null) return;
            if (!allowed && _keeper.CacheMode is not null) _keeper.CacheMode = null;
            else if (allowed && _keeper.Opacity > 0 && _keeper.CacheMode is null && Ready?.Invoke() != false) _keeper.CacheMode = _picture;
        }
        public void ReleaseCache()
        {
            if (_keeper is { CacheMode: not null }) _keeper.CacheMode = null;
        }
        public double Shown
        {
            set
            {
                var element = Element;
                if (element.Opacity == value) return;
                element.Opacity = value;
                if (value > 0 && _allowCache && _keeper is { CacheMode: null }) _keeper.CacheMode = _picture;
                if (value > 0 && _pendingDrawing) DrawNow();
            }
        }

        public void Fit(double scale, double width, double height)
        {
            if (_keeper is null || !(scale > 0)) return;
            double render = scale / MainWindow.SystemScale;
            if (_picture!.RenderAtScale != render) _picture.RenderAtScale = render;
            if (_keeper.Opacity > 0 && _allowCache && _keeper.CacheMode is null && Ready?.Invoke() == true) _keeper.CacheMode = _picture;
            double spread = Effect switch { BlurEffect blur => blur.Radius, DropShadowEffect shadow => shadow.BlurRadius + shadow.ShadowDepth, _ => 0 };
            double reach = Math.Ceiling((spread + 2) * scale) / scale;
            var area = new Rect(-reach, -reach, Math.Ceiling((width + reach) * scale) / scale + reach, Math.Ceiling((height + reach) * scale) / scale + reach);
            if (_bounds!.Area == area) return;
            _bounds.Area = area; _bounds.InvalidateVisual();
        }
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => index == 0 ? _drawn : throw new ArgumentOutOfRangeException(nameof(index));

        public void DrawNow()
        {
            _pendingDrawing = _keeper is { Opacity: 0 };
            if (_pendingDrawing) return;
            using var context = _drawn.RenderOpen();
            if (Ready?.Invoke() != false) Draw?.Invoke(context);
        }
        protected override void OnRender(DrawingContext drawingContext) => DrawNow();

        private sealed class Bounds : FrameworkElement
        {
            public Rect Area;
            public Bounds() { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext drawingContext) { if (!Area.IsEmpty && Area.Width > 0 && Area.Height > 0) drawingContext.DrawRectangle(Brushes.Transparent, null, Area); }
        }
    }
}
