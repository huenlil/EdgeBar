namespace EdgeBar.Core;

public enum InputFrom { Any, Pointer, Keys, Pad, Sound }

public sealed class DeviceUseBook
{
    public const long Never = -1;
    private static readonly InputFrom[] Kinds = [InputFrom.Pointer, InputFrom.Keys, InputFrom.Pad, InputFrom.Sound];

    private readonly Dictionary<(string Device, InputFrom From), long> _heardAt = [];
    private readonly Dictionary<InputFrom, HashSet<string>> _listed = [];
    private readonly HashSet<InputFrom> _hears = [];
    private readonly Dictionary<(string Device, InputFrom From, string Reader), long> _askedAt = [];

    public void Hears(InputFrom from, bool hears) { if (hears) _hears.Add(from); else _hears.Remove(from); }
    public bool Heard(InputFrom from) => _hears.Contains(from);

    public void List(InputFrom from, IEnumerable<string> devices) => _listed[from] = new HashSet<string>(devices, StringComparer.OrdinalIgnoreCase);
    public bool Listed(string device, InputFrom from) => _listed.TryGetValue(from, out var devices) && devices.Contains(device);
    public bool Known(string device) => Kinds.Any(kind => Listed(device, kind));

    public void Use(string device, InputFrom from, long at)
    {
        if (from == InputFrom.Any) return;
        if (!_heardAt.TryGetValue((device, from), out var last) || at > last) _heardAt[(device, from)] = at;
    }

    public bool Tells(string device, InputFrom from)
    {
        if (from != InputFrom.Any) return Listed(device, from) && _hears.Contains(from);
        bool any = false;
        foreach (var kind in Kinds)
        {
            if (!Listed(device, kind)) continue;
            if (!_hears.Contains(kind)) return false;
            any = true;
        }
        return any;
    }

    public long LastUse(string device, InputFrom from)
    {
        if (from != InputFrom.Any) return _heardAt.TryGetValue((device, from), out var at) ? at : Never;
        long last = Never;
        foreach (var kind in Kinds) last = Math.Max(last, LastUse(device, kind));
        return last;
    }

    public bool Due(string device, InputFrom from, string reader, long now)
    {
        if (!_askedAt.TryGetValue((device, from, reader), out var asked) || !Tells(device, from) || LastUse(device, from) > asked)
        {
            _askedAt[(device, from, reader)] = now;
            return true;
        }
        return false;
    }

    public void Asked(string device, InputFrom from, string reader, long now) => _askedAt[(device, from, reader)] = now;

    public bool Wants(InputFrom kind)
    {
        foreach (var ((device, from, _), asked) in _askedAt)
            if ((from == kind || from == InputFrom.Any) && Listed(device, kind) && Tells(device, from) && LastUse(device, from) <= asked) return true;
        return false;
    }

    public bool UsedSince(InputFrom kind, long since)
    {
        foreach (var ((_, from), at) in _heardAt)
            if (from == kind && at > since) return true;
        return false;
    }

    public void Clear() { _heardAt.Clear(); _listed.Clear(); _askedAt.Clear(); }
}

public sealed class PadSampleCheck
{
    public const int Strikes = 3;
    public const uint Margin = 250;
    private uint _start, _end;
    private bool _sampled;
    private int _strikes;
    public bool Stopped { get; private set; }

    public void Sampled(uint start, uint end) { _start = start; _end = end; _sampled = true; }

    public bool Judge(uint? lastInput)
    {
        if (Stopped) return true;
        bool within = _sampled && lastInput is { } last && unchecked(last - _start) <= unchecked(_end - _start) + Margin;
        _sampled = false;
        _strikes = within ? _strikes + 1 : 0;
        return Stopped = _strikes >= Strikes;
    }
}

public static class DeviceUses
{
    public static InputFrom? Of(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => InputFrom.Pointer,
        DeviceKind.Keyboard => InputFrom.Keys,
        DeviceKind.Controller => InputFrom.Pad,
        DeviceKind.Headphones or DeviceKind.Earbuds => InputFrom.Sound,
        _ => null,
    };

    public static InputFrom? Among(DeviceKind kind, IEnumerable<DeviceKind> receiver)
    {
        if (Of(kind) is not { } own) return null;
        return receiver.Select(Of).Where(from => from is not null).Distinct().Count() > 1 ? own : InputFrom.Any;
    }

    public static bool Waits(IReadOnlyCollection<(DeviceKind Kind, bool Answers)> devices)
        => devices.Any(device => device.Answers) && devices.All(device => Of(device.Kind) is not null);

    public static bool Moved(IReadOnlyCollection<int> buttonsBefore, IReadOnlyCollection<int> buttons, IReadOnlyDictionary<int, (long Value, int Bits)> before, IReadOnlyDictionary<int, (long Value, int Bits)> now)
    {
        if (buttonsBefore.Count != buttons.Count || !buttonsBefore.All(buttons.Contains)) return true;
        foreach (var (usage, (value, bits)) in now)
        {
            if (!before.TryGetValue(usage, out var was)) continue;
            if (usage == 0x39) { if (value != was.Value) return true; continue; }
            long range = bits is > 0 and < 32 ? 1L << bits : 1L << 16;
            if (Math.Abs(value - was.Value) > range / 8) return true;
        }
        return false;
    }
}
