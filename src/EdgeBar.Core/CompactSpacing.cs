namespace EdgeBar.Core;

public static class CompactSpacing
{
    public const double MaxGap = 2;
    public const double TitleMax = 160;

    public readonly record struct Part(double Width);

    public sealed record Placement(double[] Left, double[] Room, double Gap);

    public static Placement Arrange(IReadOnlyList<Part> parts, int title, double titleText, double titleShortest, double width, double unit, double scale, double dpi, double titleFirst = double.NaN)
    {
        dpi = double.IsFinite(dpi) && dpi > 0 ? dpi : 1;
        int n = parts?.Count ?? 0;
        var left = new double[n]; var room = new double[n];
        double Px(double dips) => double.IsFinite(dips) && dips > 0 ? dips * dpi : 0;
        double available = Math.Floor(Px(width) + 1e-6), u = Math.Round(Px(unit));
        bool hasTitle = title >= 0 && title < n;
        double fixedRoom = 0, gaps = Math.Max(0, n - 1);
        for (int i = 0; i < n; i++)
            if (i != title) fixedRoom += room[i] = Math.Ceiling(Px(parts![i].Width) - 1e-6);
        double want = Math.Ceiling(Px(titleText) - 1e-6), shortest = hasTitle ? Math.Min(want, Math.Round(Px(titleShortest))) : 0;
        if (available - fixedRoom - shortest - u * gaps < 0 && gaps > 0) u = Math.Max(0, Math.Floor((available - fixedRoom - shortest) / gaps));
        double free = Math.Max(0, available - fixedRoom - u * gaps);
        double maxExtra = Math.Floor(u * (MaxGap - 1));
        double Extra(double rest) => gaps > 0 ? Math.Max(0, Math.Min(maxExtra, Math.Floor(rest / gaps + 1e-9))) : 0;
        double titleRoom = 0;
        if (hasTitle)
        {
            double cap = Math.Round(Px(double.IsFinite(titleFirst) && titleFirst > 0 ? titleFirst : TitleMax * CompactMusicLayout.SafeScale(scale)));
            titleRoom = Math.Floor(Math.Min(free, Math.Max(shortest, Math.Min(want, cap))));
            double rest = free - titleRoom;
            rest -= Extra(rest) * gaps;
            if (want > titleRoom) titleRoom += Math.Floor(Math.Max(0, Math.Min(rest, want - titleRoom)));
            room[title] = titleRoom;
            free -= titleRoom;
        }
        double extra = Extra(free);
        free -= extra * gaps;
        double gap = u + extra;
        double x = Math.Floor(Math.Max(0, free) / 2);
        for (int i = 0; i < n; i++)
        {
            left[i] = x / dpi;
            x += room[i] + gap;
            room[i] /= dpi;
        }
        return new(left, room, gap / dpi);
    }

    public static (int Count, double Window, int Gaps, double Travel) Window(IReadOnlyList<double> widths, double gap, double span)
    {
        int n = widths?.Count ?? 0;
        if (n == 0 || !double.IsFinite(span) || span <= 0) return (0, 0, 0, 0);
        gap = Safe(gap);
        int count = 0; double window = 0;
        for (int i = 0; i < n; i++)
        {
            double next = window + (i > 0 ? gap : 0) + Safe(widths![i]);
            if (next > span + 1e-6) break;
            window = next; count++;
        }
        if (count == 0 || count == n) return (count, window, Math.Max(0, count - 1), 0);
        double last = Safe(widths![n - 1]);
        if (last > window && last <= Math.Min(span, window + gap) + 1e-6) return (count, last, 0, Travel(widths, gap, last));
        return last <= window + 1e-6 ? (count, window, count - 1, Travel(widths, gap, window)) : (0, 0, 0, 0);
    }

    public static double Minimum(IReadOnlyList<double> widths, double gap)
    {
        int n = widths?.Count ?? 0;
        double prefix = 0;
        for (int i = 0; i < n; i++)
        {
            prefix += (i > 0 ? Safe(gap) : 0) + Safe(widths![i]);
            double last = Safe(widths[n - 1]);
            if (last > prefix && Window(widths, gap, last) is { Count: > 0 } own) return own.Window;
            if (Window(widths, gap, prefix) is { Count: > 0 } fit) return fit.Window;
        }
        return 0;
    }

    public static IReadOnlyList<double> DetailSlots(IReadOnlyList<double> widths, double gap, double ringSize, double room, double readingMinimum)
    {
        double available = Math.Max(ringSize, room - readingMinimum);
        return Minimum(widths, gap) <= available ? widths : [available];
    }

    public static ((int Count, double Window, int Gaps, double Travel) First, (int Count, double Window, int Gaps, double Travel) Second)
        Share(IReadOnlyList<double> first, double firstGap, IReadOnlyList<double> second, double secondGap, double room)
    {
        room = double.IsFinite(room) ? Math.Max(0, room) : 0;
        var a = Steps(first, firstGap); var b = Steps(second, secondGap);
        int ia = -1, ib = -1;
        if (a.Count > 0 && b.Count > 0 && a[0] + b[0] <= room + 1e-6) { ia = 0; ib = 0; }
        else if (a.Count > 0 && a[0] <= room + 1e-6) ia = 0;
        else if (b.Count > 0 && b[0] <= room + 1e-6) ib = 0;
        double Width(List<double> steps, int i) => i < 0 ? 0 : steps[i];
        int Shown(IReadOnlyList<double> widths, double gap, List<double> steps, int i) => i < 0 ? 0 : Window(widths, gap, steps[i]).Count;
        bool together = (ia >= 0 || a.Count == 0) && (ib >= 0 || b.Count == 0);
        while (together)
        {
            bool canA = ia >= 0 && ia + 1 < a.Count, canB = ib >= 0 && ib + 1 < b.Count;
            if (!canA && !canB) break;
            bool takeA = canA && (!canB || Shown(first, firstGap, a, ia) <= Shown(second, secondGap, b, ib));
            double used = Width(a, ia) + Width(b, ib);
            if ((takeA ? used - a[ia] + a[ia + 1] : used - b[ib] + b[ib + 1]) > room + 1e-6) break;
            if (takeA) ia++; else ib++;
        }
        return (ia < 0 ? (0, 0, 0, 0) : Window(first, firstGap, a[ia]), ib < 0 ? (0, 0, 0, 0) : Window(second, secondGap, b[ib]));
    }

    public static ((int Count, double Window, int Gaps, double Travel) First, (int Count, double Window, int Gaps, double Travel) Second)
        ShareFlowing(IReadOnlyList<double> first, double firstGap, IReadOnlyList<double> second, double secondGap, double room)
    {
        room = double.IsFinite(room) ? Math.Max(0, room) : 0;
        var a = Steps(first, firstGap); var b = Steps(second, secondGap);
        double left = room, wa = 0, wb = 0;
        int ia = -1, ib = -1;
        bool partial = false;
        double Take(ref double window, List<double> steps, int index, ref int at)
        {
            double wanted = steps[index] - (index == 0 ? 0 : steps[index - 1]);
            double take = Math.Min(left, wanted);
            window += take; left -= take;
            if (take >= wanted - 1e-9) at = index; else partial = true;
            return take;
        }
        if (a.Count > 0) { Take(ref wa, a, 0, ref ia); }
        if (!partial && b.Count > 0) { Take(ref wb, b, 0, ref ib); }
        bool together = !partial && (ia >= 0 || a.Count == 0) && (ib >= 0 || b.Count == 0);
        while (together && !partial)
        {
            bool canA = ia >= 0 && ia + 1 < a.Count, canB = ib >= 0 && ib + 1 < b.Count;
            if (!canA && !canB) break;
            bool takeA = canA && (!canB || Window(first, firstGap, a[ia]).Count <= Window(second, secondGap, b[ib]).Count);
            if (takeA) Take(ref wa, a, ia + 1, ref ia); else Take(ref wb, b, ib + 1, ref ib);
        }
        return ((Whole(first, firstGap, wa), wa, 0, 0), (Whole(second, secondGap, wb), wb, 0, 0));
    }

    public static int Whole(IReadOnlyList<double> widths, double gap, double window)
    {
        int count = 0; double used = 0;
        for (int i = 0; i < (widths?.Count ?? 0); i++)
        {
            double next = used + (i > 0 ? Safe(gap) : 0) + Safe(widths![i]);
            if (next > window + 1e-6) break;
            used = next; count++;
        }
        return count;
    }

    public static double CutFade(IReadOnlyList<double> widths, double gap, double window, double edge)
    {
        double x = 0;
        for (int i = 0; i < (widths?.Count ?? 0); i++)
        {
            double start = x, end = x + Safe(widths![i]);
            if (window > start + 1e-6 && window < end - 1e-6) return Math.Max(0, Math.Min(edge, Math.Min(window - start, end - window)));
            x = end + Safe(gap);
        }
        return 0;
    }

    private static List<double> Steps(IReadOnlyList<double> widths, double gap)
    {
        var steps = new List<double>();
        int n = widths?.Count ?? 0;
        double prefix = 0, minimum = Minimum(widths!, gap);
        if (minimum > 0) steps.Add(minimum);
        for (int i = 0; i < n; i++)
        {
            prefix += (i > 0 ? Safe(gap) : 0) + Safe(widths![i]);
            if (prefix > minimum + 1e-6 && Window(widths, gap, prefix) is { Count: > 0 } fit && fit.Window > steps[^1] + 1e-6) steps.Add(fit.Window);
        }
        return steps;
    }

    public static double Travel(IReadOnlyList<double> widths, double gap, double window)
    {
        int n = widths?.Count ?? 0;
        gap = Safe(gap);
        var lefts = new double[n];
        for (int i = 1; i < n; i++) lefts[i] = lefts[i - 1] + Safe(widths![i - 1]) + gap;
        int furthest = -1; double best = 0;
        for (int j = 0; j < n; j++)
        {
            double edge = lefts[j] + window;
            int k = j - 1; bool clean = true;
            for (int i = j; i < n && clean; i++)
            {
                double right = lefts[i] + Safe(widths![i]);
                if (right <= edge + 1e-6) k = i;
                else clean = lefts[i] >= edge - 1e-6;
            }
            if (clean && k > furthest) { furthest = k; best = lefts[j]; }
        }
        return best;
    }

    private static double Safe(double value) => double.IsFinite(value) && value > 0 ? value : 0;
}
