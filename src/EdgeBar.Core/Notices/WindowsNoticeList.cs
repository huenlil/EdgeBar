namespace EdgeBar.Core.Notices;

public readonly record struct WindowsNoticeVersion(long ArrivalTicks, long DataVersion);

public enum WindowsNoticeBaseline { None, Resume, Start }

public sealed class WindowsNoticeList(TimeSpan longestUnknownWait)
{
    public static readonly TimeSpan FirstUnknownWait = TimeSpan.FromSeconds(3);
    private readonly Dictionary<uint, (string Key, string AppKey, string Title, WindowsNoticeVersion Version)> _known = [];
    private readonly Dictionary<uint, (NoticeInput? Input, bool Missed, bool Delivered, long Generation)> _observed = [];
    private bool _read;
    private bool _baselineReadStarted;
    private long _observationGeneration;

    public long ObservationGeneration => _observationGeneration;
    public HashSet<uint> KnownIds => _known.Keys.ToHashSet();
    internal Dictionary<uint, WindowsNoticeVersion> KnownVersions => _known.ToDictionary(p => p.Key, p => p.Value.Version);
    public uint Newest { get; private set; }
    public bool Confirmed { get; private set; }
    public WindowsNoticeBaseline Baseline { get; private set; } = WindowsNoticeBaseline.Start;
    public TimeSpan UnknownWait { get; private set; } = FirstUnknownWait;
    public bool SkippedProbe { get; private set; }

    public sealed record Changes(IReadOnlyList<NoticeInput> Arrived, IReadOnlyList<NoticeInput> Missed, IReadOnlyList<string> Removed);

    public bool Contains(uint id) => _known.ContainsKey(id);

    public void Reset()
    {
        _known.Clear(); _observed.Clear(); _read = false; _baselineReadStarted = false; _observationGeneration++;
        Newest = 0; Confirmed = false; Baseline = WindowsNoticeBaseline.Start; UnknownWait = FirstUnknownWait;
    }

    public void ExpectBaseline(WindowsNoticeBaseline baseline)
    {
        if (baseline > Baseline) Baseline = baseline;
        if (baseline == WindowsNoticeBaseline.Start) _observed.Clear();
        if (baseline != WindowsNoticeBaseline.None) { UnknownWait = FirstUnknownWait; _baselineReadStarted = false; }
    }

    public long BeginRead()
    {
        if (Baseline != WindowsNoticeBaseline.None) _baselineReadStarted = true;
        return _observationGeneration;
    }

    public Changes Observe(uint id, NoticeInput? input)
    {
        uint before = Newest;
        if (id > Newest) Newest = id;
        if (_known.ContainsKey(id)) return Empty;
        bool missed = Baseline == WindowsNoticeBaseline.Resume && _read && !_baselineReadStarted;
        _known[id] = (input?.InstanceKey ?? "", input?.AppKey ?? "", input?.Title ?? "", input?.WindowsVersion ?? default);
        _observed[id] = (input, missed, input is not null, ++_observationGeneration);
        if (Confirmed && id > before + 1 && Baseline == WindowsNoticeBaseline.None) SkippedProbe = true;
        Confirmed = true;
        UnknownWait = FirstUnknownWait;
        if (input is null) return Empty;
        return missed ? new([], [input], []) : new([input], [], []);
    }

    public List<uint> Unknown(IEnumerable<uint> ids) => ids.Where(id => !_known.ContainsKey(id)).Distinct().ToList();

    public Changes Compare(IEnumerable<uint> ids, Func<uint, NoticeInput?> read)
        => Compare(ids, read, _observationGeneration);

    public Changes Compare(IEnumerable<uint> ids, Func<uint, NoticeInput?> read, long readGeneration,
        IReadOnlyDictionary<uint, NoticeInput?>? updates = null)
    {
        var baseline = Baseline == WindowsNoticeBaseline.Resume && !_read ? WindowsNoticeBaseline.Start : Baseline;
        var added = new List<(NoticeInput Input, bool Missed, bool Direct)>();
        var refreshed = new List<NoticeInput>();
        var removed = new List<NoticeReplacements.Gone>();
        var present = new HashSet<uint>();
        bool arrived = false;
        uint before = Newest, firstNew = uint.MaxValue;
        foreach (var id in ids)
        {
            if (!present.Add(id)) continue;
            if (id > Newest) Newest = id;
            if (id > before && id < firstNew) firstNew = id;
            if (_known.TryGetValue(id, out var previous))
            {
                if (updates is not null && updates.TryGetValue(id, out var update) && update is not null
                    && previous.Key.Length > 0 && update.WindowsVersion != previous.Version
                    && (!_observed.TryGetValue(id, out var direct) || direct.Generation <= readGeneration))
                {
                    _known[id] = (update.InstanceKey, update.AppKey, update.Title, update.WindowsVersion);
                    if (update.InstanceKey != previous.Key)
                    {
                        removed.Add(new(previous.Key, previous.AppKey, previous.Title));
                        if (baseline != WindowsNoticeBaseline.Start) added.Add((update, baseline == WindowsNoticeBaseline.Resume, false));
                    }
                    else if (baseline != WindowsNoticeBaseline.Start) refreshed.Add(update with { Redelivery = true, Missed = true });
                }
                continue;
            }
            var input = read(id);
            _known[id] = (input?.InstanceKey ?? "", input?.AppKey ?? "", input?.Title ?? "", input?.WindowsVersion ?? default);
            arrived = true;
            if (input is not null && baseline != WindowsNoticeBaseline.Start) added.Add((input, baseline == WindowsNoticeBaseline.Resume, false));
        }

        foreach (var (id, observed) in _observed)
            if (observed.Generation > readGeneration) present.Add(id);

        if (baseline != WindowsNoticeBaseline.Start)
            foreach (var (id, observed) in _observed)
                if (observed.Delivered && observed.Input is { } observedInput) added.Add((observedInput, observed.Missed, true));

        SkippedProbe = Confirmed && baseline == WindowsNoticeBaseline.None && firstNew != uint.MaxValue && firstNew > before + 1;
        if (arrived && baseline != WindowsNoticeBaseline.Start) Confirmed = true;
        else if (baseline == WindowsNoticeBaseline.None && !Confirmed) UnknownWait = TimeSpan.FromTicks(Math.Min(UnknownWait.Ticks * 2, longestUnknownWait.Ticks));
        foreach (var gone in _known.Keys.Where(id => !present.Contains(id)).ToList())
        {
            if (_known[gone] is { Key.Length: > 0 } known) removed.Add(new(known.Key, known.AppKey, known.Title));
            _known.Remove(gone);
        }
        Baseline = WindowsNoticeBaseline.None; _read = true; _baselineReadStarted = false;
        var ordered = added.OrderBy(a => a.Input.CreatedAt).ToList();
        var (paired, left) = NoticeReplacements.Pair(ordered.Select(a => a.Input).ToList(), removed);
        var pairedDirectKeys = new HashSet<string>(StringComparer.Ordinal);
        var arrivedInputs = new List<NoticeInput>();
        var missedInputs = new List<NoticeInput>();
        for (int i = 0; i < paired.Count; i++)
        {
            if (ordered[i].Direct && paired[i].Replaces == ordered[i].Input.Replaces) continue;
            if (ordered[i].Direct && paired[i].InstanceKey is { } pairedKey) pairedDirectKeys.Add(pairedKey);
            (ordered[i].Missed ? missedInputs : arrivedInputs).Add(ordered[i].Direct ? paired[i] with { Redelivery = true } : paired[i]);
        }
        foreach (var id in _observed.Where(pair => pair.Value.Generation <= readGeneration || pair.Value.Input?.InstanceKey is { } key && pairedDirectKeys.Contains(key)).Select(pair => pair.Key).ToList())
            _observed.Remove(id);
        missedInputs.AddRange(refreshed);
        return new(arrivedInputs, missedInputs, left);
    }

    private static readonly Changes Empty = new([], [], []);

    public static bool IsAppId(string appId)
        => appId.Length is > 0 and <= 512 && appId[0] is not ('-' or '/' or '\\' or '.') && !appId.Contains("..", StringComparison.Ordinal)
           && appId.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '!' or '{' or '}' or '-' or '\\' or ' ' or '+' or '(' or ')' or '~');
}
