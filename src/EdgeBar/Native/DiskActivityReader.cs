using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class DiskActivityReader(PdhQuery? pdh)
{
    private bool _added, _available;
    private volatile SensorState _state = SensorState.Unknown;
    public SensorState State => _state;

    public IReadOnlyDictionary<int, DiskActivity>? Sample(bool wanted)
    {
        if (pdh is null || !pdh.IsOpen) { _state = SensorState.None; return null; }
        if (!wanted) { Rest(); return null; }
        if (!_added)
        {
            _added = true;
            _available = pdh.Add(DiskActivities.IdlePath);
            pdh.Add(DiskActivities.ReadPath); pdh.Add(DiskActivities.WritePath);
            if (!_available) _state = SensorState.None;
        }
        if (!_available || !pdh.Collect()) return null;
        var idle = pdh.Read(DiskActivities.IdlePath);
        if (idle.Count == 0) return null;
        var read = DiskActivities.FromCounters(idle, pdh.Read(DiskActivities.ReadPath), pdh.Read(DiskActivities.WritePath));
        if (read.Count == 0) return null;
        _state = SensorState.Found;
        return read;
    }

    public void Rest()
    {
        if (!_added || pdh is null) return;
        pdh.Remove(DiskActivities.IdlePath); pdh.Remove(DiskActivities.ReadPath); pdh.Remove(DiskActivities.WritePath);
        _added = false;
    }
}
