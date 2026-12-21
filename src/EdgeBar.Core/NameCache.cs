namespace EdgeBar.Core;

// Keeps a cache of looked-up names (by executable) from growing without bound: past limit entries, those not in keep (the programs running
public static class NameCache
{
    public static int Trim<T>(IDictionary<string, T> cache, IEnumerable<string> keep, int limit)
    {
        if (cache.Count <= limit) return 0;
        var running = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
        var drop = cache.Keys.Where(key => !running.Contains(key)).ToList();
        foreach (var key in drop) cache.Remove(key);
        return drop.Count;
    }
}
