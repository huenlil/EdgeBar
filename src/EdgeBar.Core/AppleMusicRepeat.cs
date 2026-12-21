namespace EdgeBar.Core;

public sealed class AppleMusicRepeat
{
    public const string RepeatGlyph = "\U0010029E", RepeatOneGlyph = "\U0010029F";
    private readonly Dictionary<string, MediaRepeat> _names = new(StringComparer.Ordinal)
    { ["不要重複"] = MediaRepeat.None, ["全部重複"] = MediaRepeat.List };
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
    private static bool Seeded(string name) => name is "不要重複" or "全部重複";
}
