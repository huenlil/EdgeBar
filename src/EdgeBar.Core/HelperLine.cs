namespace EdgeBar.Core;

public static class HelperLine
{
    public static string Make(string word, params string[] fields)
    {
        foreach (var part in fields.Prepend(word))
            if (part.AsSpan().IndexOfAny('\t', '\r', '\n') >= 0) throw new ArgumentException("A helper message field holds a tab or a line break.", nameof(fields));
        return fields.Length == 0 ? word : word + "\t" + string.Join('\t', fields);
    }

    public static string[] Parse(string line) => line.Split('\t');

    public static long Point(int x, int y) => ((long)y << 32) | (uint)x;
    public static (int X, int Y) Split(long point) => ((int)(point & 0xFFFFFFFF), (int)(point >> 32));
}
