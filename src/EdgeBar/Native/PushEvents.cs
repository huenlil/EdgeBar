using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed class PushEvents : IDisposable
{
    public sealed record Collection(HidInfo Info, Pushes.Kind Kind);

    private readonly Action<string, DeviceBattery> _received;
    private readonly HidEventLoop<Collection, Collection> _loop;
    private readonly Dictionary<string, (BatteryRead? State, string? Name)> _states = new(StringComparer.OrdinalIgnoreCase);

    public PushEvents(Action<string, DeviceBattery> received)
    {
        _received = received;
        _loop = new("EdgeBar pushed batteries",
            (a, b) => a.Info.Path == b.Info.Path,
            OpenAll,
            HandleReport,
            () => _states.Clear());
    }

    public void Watch(IReadOnlyList<Collection> collections) => _loop.Watch(collections);
    public void Stop() => _loop.Stop();
    public void Dispose() => _loop.Dispose();

    private void OpenAll(IReadOnlyList<Collection> reopen, List<(HidDevice Device, Collection Tag)> open)
    {
        foreach (var path in _states.Keys.Where(path => reopen.All(each => !string.Equals(each.Info.Path, path, StringComparison.OrdinalIgnoreCase))).ToList())
            _states.Remove(path);
        foreach (var each in reopen) try { open.Add((new HidDevice(each.Info), each)); } catch { }
    }

    private void HandleReport(Collection collection, byte[] data)
    {
        _states.TryGetValue(collection.Info.Path, out var last);
        if (Pushes.Apply(collection.Kind, last.State, data) is not { } state) return;
        string? name = Pushes.Names(collection.Kind) ? Pushes.Name(collection.Kind, data) : last.Name;
        if (state == last.State && name == last.Name) return;
        _states[collection.Info.Path] = (state, name);
        _received(collection.Info.Path, HidBatteries.Pushed(collection.Info, collection.Kind, state, name));
    }
}
