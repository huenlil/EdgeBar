namespace EdgeBar.Core;

public sealed class AppleMusicRepeat
{
    public const string RepeatGlyph = "\U0010029E", RepeatOneGlyph = "\U0010029F";
    private static readonly HashSet<string> SeededNone = LoadNames("applemusic.repeat_none");
    private static readonly HashSet<string> SeededList = LoadNames("applemusic.repeat_all");
    private readonly Dictionary<string, MediaRepeat> _names = BuildNames();

    private static HashSet<string> LoadNames(string key) => Loc.AllValues(key)
        .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .ToHashSet(StringComparer.Ordinal);

    private static Dictionary<string, MediaRepeat> BuildNames()
    {
        var map = new Dictionary<string, MediaRepeat>(StringComparer.Ordinal);
        foreach (var name in SeededNone) map[name] = MediaRepeat.None;
        foreach (var name in SeededList) map[name] = MediaRepeat.List;
        return map;
    }
    private string? _lastGlyph, _lastName;

    public MediaRepeat? Observe(string glyph, string name)
    {
        if (glyph == RepeatOneGlyph && _lastGlyph == RepeatGlyph && _lastName is { } before) Learn(before, MediaRepeat.List);
        if (glyph == RepeatGlyph && _lastGlyph == RepeatOneGlyph) Learn(name, MediaRepeat.None);
        _lastGlyph = glyph; _lastName = name;
        if (glyph == RepeatOneGlyph) return MediaRepeat.Track;
        if (glyph != RepeatGlyph) return null;
        if (_names.TryGetValue(name, out var known)) return known;
        var learnt = _names.Where(pair => pair.Value is MediaRepeat.None or MediaRepeat.List && !Seeded(pair.Key)).Select(pair => pair.Value).Distinct().ToArray();
        return learnt.Length == 1 ? (learnt[0] == MediaRepeat.None ? MediaRepeat.List : MediaRepeat.None) : null;
    }
    private void Learn(string name, MediaRepeat repeat)
    {
        if (Seeded(name)) return;
        foreach (var stale in _names.Where(pair => pair.Value == repeat && !Seeded(pair.Key)).Select(pair => pair.Key).ToArray()) _names.Remove(stale);
        _names[name] = repeat;
    }
    private static bool Seeded(string name) => SeededNone.Contains(name) || SeededList.Contains(name);
}
