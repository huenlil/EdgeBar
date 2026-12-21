using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace EdgeBar;

internal sealed class DrawnPeer : FrameworkElementAutomationPeer, IInvokeProvider, IRangeValueProvider
{
    private readonly AutomationControlType _type;
    private readonly Func<string> _name;
    private readonly Func<bool>? _clickable;
    private readonly Action? _invoke;
    private readonly Func<double?>? _share;
    private readonly Func<IEnumerable<DrawnPart>>? _parts;
    private readonly Dictionary<string, DrawnPartPeer> _partPeers = [];
    private string _keys = "";

    public DrawnPeer(FrameworkElement owner, AutomationControlType type, Func<string> name, Action? invoke = null, Func<bool>? clickable = null,
        Func<double?>? share = null, Func<IEnumerable<DrawnPart>>? parts = null) : base(owner)
    {
        _type = type; _name = name; _invoke = invoke; _clickable = clickable; _share = share; _parts = parts;
    }

    private bool Clickable => _invoke is not null && (_clickable?.Invoke() ?? true);

    protected override string GetNameCore() { string name = _name(); return name.Length > 0 ? name : base.GetNameCore(); }
    protected override AutomationControlType GetAutomationControlTypeCore() => _clickable is not null && Clickable ? AutomationControlType.Button : _type;
    protected override string GetClassNameCore() => Owner.GetType().Name;
    public override object GetPattern(PatternInterface pattern) => pattern switch
    {
        PatternInterface.Invoke when Clickable => this,
        PatternInterface.RangeValue when _share?.Invoke() is not null && !(_clickable is not null && Clickable) => this,
        _ => base.GetPattern(pattern)
    };

    protected override List<AutomationPeer>? GetChildrenCore()
    {
        if (_parts is null) return base.GetChildrenCore();
        var children = new List<AutomationPeer>();
        var current = new HashSet<string>();
        var order = new List<string>();
        foreach (var part in _parts())
        {
            if (!_partPeers.TryGetValue(part.Key, out var peer)) _partPeers[part.Key] = peer = new DrawnPartPeer(this);
            peer.Part = part;
            current.Add(part.Key); order.Add(part.Key);
            children.Add(peer);
        }
        foreach (var key in _partPeers.Keys.Where(key => !current.Contains(key)).ToList()) _partPeers.Remove(key);
        _keys = string.Join('\n', order);
        return children;
    }

    public static void Refresh(UIElement owner)
    {
        if (UIElementAutomationPeer.FromElement(owner) is DrawnPeer { _parts: not null } peer) peer.RefreshParts();
    }

    private void RefreshParts()
    {
        var keys = new List<string>();
        foreach (var part in _parts!())
        {
            if (_partPeers.TryGetValue(part.Key, out var peer)) peer.Part = part;
            keys.Add(part.Key);
        }
        ResetChildrenCache();
        if (string.Join('\n', keys) != _keys && ListenerExists(AutomationEvents.StructureChanged)) InvalidatePeer();
    }

    void IInvokeProvider.Invoke()
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();
        if (Clickable) Owner.Dispatcher.BeginInvoke(_invoke!);
    }

    double IRangeValueProvider.Value => Math.Round(Math.Clamp(_share?.Invoke() ?? 0, 0, 1) * 100);
    bool IRangeValueProvider.IsReadOnly => true;
    double IRangeValueProvider.Minimum => 0;
    double IRangeValueProvider.Maximum => 100;
    double IRangeValueProvider.SmallChange => 0;
    double IRangeValueProvider.LargeChange => 0;
    void IRangeValueProvider.SetValue(double value) => throw new ElementNotEnabledException();

    public static string FirstLine(object? tip) => tip is string text ? text.Split('\n')[0].Trim() : "";
}

internal sealed record DrawnPart(string Key, string Name, Rect Box, AutomationControlType Type = AutomationControlType.ListItem, Action? Invoke = null);

internal sealed class DrawnPartPeer(DrawnPeer owner) : AutomationPeer, IInvokeProvider
{
    public DrawnPart Part { get; set; } = new("", "", Rect.Empty);
    private UIElement Element => owner.Owner;

    protected override string GetNameCore() => Part.Name;
    protected override AutomationControlType GetAutomationControlTypeCore() => Part.Type;
    protected override string GetClassNameCore() => "";
    protected override string GetAutomationIdCore() => "";
    protected override string GetAcceleratorKeyCore() => "";
    protected override string GetAccessKeyCore() => "";
    protected override string GetHelpTextCore() => "";
    protected override string GetItemStatusCore() => "";
    protected override string GetItemTypeCore() => "";
    protected override AutomationPeer? GetLabeledByCore() => null;
    protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;
    protected override List<AutomationPeer>? GetChildrenCore() => null;
    protected override bool HasKeyboardFocusCore() => false;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    protected override bool IsEnabledCore() => Element.IsEnabled;
    protected override bool IsKeyboardFocusableCore() => false;
    protected override bool IsPasswordCore() => false;
    protected override bool IsRequiredForFormCore() => false;
    protected override void SetFocusCore() { }
    public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke && Part.Invoke is not null ? this : null;

    protected override Rect GetBoundingRectangleCore()
    {
        if (Part.Box.IsEmpty || PresentationSource.FromVisual(Element) is null) return Rect.Empty;
        return new Rect(Element.PointToScreen(Part.Box.TopLeft), Element.PointToScreen(Part.Box.BottomRight));
    }
    protected override bool IsOffscreenCore() => owner.IsOffscreen() || Part.Box.IsEmpty
        || !Part.Box.IntersectsWith(new Rect(Element.RenderSize));
    protected override Point GetClickablePointCore()
    {
        var box = GetBoundingRectangleCore();
        return box.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    void IInvokeProvider.Invoke()
    {
        if (!Element.IsEnabled) throw new ElementNotEnabledException();
        if (Part.Invoke is { } invoke) Element.Dispatcher.BeginInvoke(invoke);
    }
}

internal sealed class TitledWindowPeer(Window owner) : WindowAutomationPeer(owner)
{
    protected override string GetNameCore()
    {
        if (AutomationProperties.GetName(Owner) is { Length: > 0 } name) return name;
        var window = (Window)Owner;
        return new System.Windows.Interop.WindowInteropHelper(window).Handle == IntPtr.Zero ? "" : window.Title ?? "";
    }
}
