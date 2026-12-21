namespace EdgeBar.Core.Notices;

public enum NoticeFilterForm { None, Text, Icons }

public static class NoticeToolbarFit
{
    public const double TrackPadding = 4, WordPadding = 16, AllPadding = 12, IconWidth = 26, IconGap = 1, ClockGap = 8, FilterGap = 2, GearGap = 4;
    public const double SearchButton = 28, BoxMost = 240;

    public readonly record struct Plan(NoticeFilterForm Form, double FilterWidth, double BoxWidth);

    public static double TextWidth(IReadOnlyList<double> words) => TrackPadding + words.Sum(width => width + WordPadding);

    public static double IconsWidth(double all, int icons) => TrackPadding + all + AllPadding + icons * (IconWidth + IconGap);

    public static Plan Fit(double panel, double clock, double gearLeft, IReadOnlyList<double> words)
    {
        double clockRight = (panel + clock) / 2 + ClockGap;
        double boxRight = gearLeft - GearGap;
        double box = Math.Max(0, Math.Min(BoxMost, boxRight - clockRight));
        if (words.Count == 0) return new(NoticeFilterForm.None, 0, box);
        double room = boxRight - SearchButton - FilterGap - clockRight;
        double text = TextWidth(words);
        if (text <= room) return new(NoticeFilterForm.Text, text, box);
        double icons = IconsWidth(words[0], words.Count - 1);
        return icons <= room ? new(NoticeFilterForm.Icons, icons, box) : new(NoticeFilterForm.None, 0, box);
    }
}
