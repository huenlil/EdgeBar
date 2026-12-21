namespace EdgeBar.Core;

public sealed class FailureNotes(Func<double> clock, Action<string> write, double quietSeconds = FailureNotes.QuietSeconds)
{
    public const double QuietSeconds = 600;
    private const int Kept = 64;
    private readonly object _gate = new();
    private readonly Dictionary<(string Source, string Kind), double> _last = [];

    public bool Note(string source, Exception error)
        => Note(source, error.GetType().FullName + ":" + error.HResult, error.ToString());

    public bool Note(string source, string kind, string text)
    {
        double now = clock();
        lock (_gate)
        {
            if (_last.TryGetValue((source, kind), out var at) && now - at < quietSeconds) return false;
            if (_last.Count >= Kept)
                foreach (var old in _last.Where(pair => now - pair.Value >= quietSeconds && pair.Key != (source, kind)).Select(pair => pair.Key).ToList()) _last.Remove(old);
            if (_last.Count >= Kept && !_last.ContainsKey((source, kind))) return false;
            _last[(source, kind)] = now;
        }
        write($"{source}: {text}");
        return true;
    }
}
