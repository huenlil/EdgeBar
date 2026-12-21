namespace EdgeBar.Core;

public sealed class MediaSessionHandover
{
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(1.5);
    private readonly List<(string Id, string App, DateTimeOffset Until)> _departed = [];

    public void Depart(string id, string app, DateTimeOffset now)
    {
        _departed.RemoveAll(d => d.Id == id);
        _departed.Add((id, app, now + Hold));
    }
    public string? Claim(string app, DateTimeOffset now)
    {
        Expire(now);
        int index = _departed.FindLastIndex(d => string.Equals(d.App, app, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return null;
        var id = _departed[index].Id; _departed.RemoveAt(index);
        return id;
    }
    public bool Holds(string id, DateTimeOffset now) { Expire(now); return _departed.Any(d => d.Id == id); }
    public DateTimeOffset? NextExpiry => _departed.Count == 0 ? null : _departed.Min(d => d.Until);
    private void Expire(DateTimeOffset now) => _departed.RemoveAll(d => d.Until <= now);
}
