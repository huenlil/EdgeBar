namespace EdgeBar.Core.Notices;

public enum NoticeEmptyPart { Bell, Title, SmallTitle, Hint, State, Buttons }

public static class NoticeEmptyFit
{
    public const double Above = 6, Top = 8, Below = 14;
    public const double Between = 4;

    private sealed record Set(NoticeEmptyPart[] Parts, double[] Wide, double[] Tight);
    private static readonly Set[] Sets =
    [
        new([NoticeEmptyPart.Bell, NoticeEmptyPart.Title, NoticeEmptyPart.Hint, NoticeEmptyPart.State, NoticeEmptyPart.Buttons], [16, 5, 14, 18], [12, 4, 10, 14]),
        new([NoticeEmptyPart.Title, NoticeEmptyPart.Hint, NoticeEmptyPart.State, NoticeEmptyPart.Buttons], [5, 12, 16], [4, 8, 10]),
        new([NoticeEmptyPart.SmallTitle, NoticeEmptyPart.State, NoticeEmptyPart.Buttons], [6, 14], [4, 10])
    ];

    public static double?[] Tops(double height, IReadOnlyList<double> heights)
    {
        double Parts(Set set) => set.Parts.Sum(part => heights[(int)part]);
        var set = Sets.FirstOrDefault(set => Above + Parts(set) + set.Tight.Sum() <= height + .01) ?? Sets[^1];
        double parts = Parts(set), wide = set.Wide.Sum(), tight = set.Tight.Sum();
        double share = Math.Clamp((height - Above - parts - tight) / (wide - tight), 0, 1);
        var gaps = set.Wide.Zip(set.Tight, (w, t) => Math.Floor(t + (w - t) * share)).ToArray();
        double free = Math.Max(0, height - parts - gaps.Sum());
        double y = Math.Min(free, Math.Round(Math.Max((free - Below) / 2, Top)));
        var tops = new double?[heights.Count];
        for (int i = 0; i < set.Parts.Length; i++)
        {
            tops[(int)set.Parts[i]] = y;
            y += heights[(int)set.Parts[i]] + (i < gaps.Length ? gaps[i] : 0);
        }
        return tops;
    }
}
