namespace EdgeBar.Core;

public sealed record QuotaRing(IReadOnlyList<double?> Shares, string Detail)
{
    public const int MaximumRings = 3;
    public const double Nested = 20, Single = 12;
    public const double NestedMinimum = 16;
    public static double Diameter(QuotaRingStyle style) => style == QuotaRingStyle.Nested ? Nested : Single;

    public static QuotaRing For(ProviderSnapshot snapshot) => For(snapshot, null, QuotaRingStyle.Nested, false);

    public static QuotaRing For(ProviderSnapshot snapshot, AppEntry? entry, QuotaRingStyle style, bool remaining)
    {
        var metrics = snapshot.Metrics;
        var choices = Choices(snapshot);
        double? ComputeShown(UsageMetric metric) => Used(metric, entry) is { } used ? remaining ? 100 - used : used : null;
        var shownMap = new Dictionary<UsageMetric, double?>(metrics.Count, ReferenceEqualityComparer.Instance);
        double? Shown(UsageMetric metric) => shownMap.TryGetValue(metric, out var cached) ? cached : shownMap[metric] = ComputeShown(metric);
        string Share(double shown) => remaining ? Loc.S("quotaring.left", shown) : Loc.S("quotaring.used", shown);
        string Text(UsageMetric metric) => metric.ValueText.Length > 0 && metric.ValueText != "—" ? metric.ValueText + " " + metric.ValueSuffix : Loc.Label(metric.Label);
        var listed = new List<(UsageMetric Metric, double? Shown)>(metrics.Count);
        for (int i = 0; i < metrics.Count; i++)
        {
            var metric = metrics[i];
            var shown = Shown(metric);
            if (shown is not null || metric.Kind is MetricKind.Balance or MetricKind.Spend && metric.Amount is not null)
                listed.Add((metric, shown));
        }
        string detail;
        if (metrics.Count == 0) detail = snapshot.StatusLabel;
        else if (listed.Count == 0) detail = string.Join(Loc.S("common.text_8"), metrics.Select(Text));
        else if (listed.Count == 1 && listed[0].Shown is { } lone) detail = Share(lone);
        else detail = string.Join(Loc.S("common.text_8"), listed.Select(item => item.Shown is { } shown ? Loc.Label(item.Metric.Label) + " " + Share(shown) : Text(item.Metric)));

        QuotaRing Rings(IEnumerable<UsageMetric?> ringMetrics)
        {
            var shares = new List<double?>(MaximumRings);
            bool anyValid = false;
            foreach (var metric in ringMetrics)
            {
                if (shares.Count >= MaximumRings) break;
                var share = metric is null ? null : Shown(metric);
                shares.Add(share);
                if (share is { } value && !double.IsNaN(value)) anyValid = true;
            }
            return anyValid ? new(shares, detail) : new([metrics.Count > 0 ? 100 : 0], detail);
        }
        UsageMetric? Find(string id)
        {
            for (int i = 0; i < choices.Count; i++) if (choices[i].Id == id) return choices[i];
            return null;
        }

        if (style != QuotaRingStyle.Nested)
            return Rings([PrimaryMetric(choices, entry)]);

        if (entry?.RingQuotas is { Count: > 0 } picked && picked.Any(id => Find(id) is not null))
        {
            var shares = new List<double?>(Math.Min(MaximumRings, picked.Count));
            for (int i = 0; i < picked.Count && shares.Count < MaximumRings; i++)
            {
                var id = picked[i];
                shares.Add(id.Length == 0 ? double.NaN : Find(id) is { } metric ? Shown(metric) : null);
            }
            return new(shares, detail);
        }
        return Rings(choices);
    }

    public static List<string> Slots(IEnumerable<string>? quotas)
    {
        var slots = new List<string>();
        foreach (var quota in (quotas ?? []).Take(MaximumRings))
        {
            var id = quota?.Trim() ?? "";
            slots.Add(id.Length > 500 || slots.Contains(id) ? "" : id);
        }
        while (slots.Count > 0 && slots[^1].Length == 0) slots.RemoveAt(slots.Count - 1);
        return slots;
    }

    public static double? Used(UsageMetric metric, AppEntry? entry)
    {
        if (TakesTarget(metric) && metric.Amount is { } amount && entry?.QuotaTargets is { } targets && targets.TryGetValue(metric.Id, out var target) && target > 0)
            return Math.Clamp((double)((metric.Kind == MetricKind.Balance ? target - amount : amount) / target * 100), 0, 100);
        return metric.UsedPercent is { } used && double.IsFinite(used) ? Math.Clamp(used, 0, 100) : null;
    }

    public static bool TakesTarget(UsageMetric metric) => metric.Kind is MetricKind.Balance or MetricKind.Spend && metric.Amount is not null && !IsAccountBalance(metric);

    public static UsageMetric? PrimaryMetric(ProviderSnapshot snapshot, AppEntry? entry) => PrimaryMetric(Choices(snapshot), entry);

    private static UsageMetric? PrimaryMetric(IReadOnlyList<UsageMetric> choices, AppEntry? entry, bool chosen = true)
    {
        UsageMetric? Find(string id)
        {
            for (int i = 0; i < choices.Count; i++) if (choices[i].Id == id) return choices[i];
            return null;
        }
        if (chosen && entry?.SingleRingQuota is { Length: > 0 } single && Find(single) is { } picked) return picked;
        for (int i = 0; i < choices.Count; i++) if (IsAccountBalance(choices[i])) return choices[i];
        UsageMetric? maxMetric = null; double maxUsed = double.NegativeInfinity;
        for (int i = 0; i < choices.Count; i++)
            if (Used(choices[i], entry) is { } used && used > maxUsed) { maxUsed = used; maxMetric = choices[i]; }
        return maxMetric;
    }

    public static string PrimaryFigure(ProviderSnapshot snapshot, AppEntry? entry, bool remaining)
        => MetricFigure(PrimaryMetric(snapshot, entry), entry, remaining);

    public static string MetricFigure(UsageMetric? metric, AppEntry? entry, bool remaining)
    {
        if (metric is { Kind: MetricKind.Balance or MetricKind.Spend or MetricKind.Text })
            return metric.ValueText is var value && value != "—" ? value : "";
        if (metric is null || Used(metric, entry) is not { } used) return "";
        double shown = remaining ? 100 - used : used;
        return $"{shown:0}%";
    }

    public static IReadOnlyList<UsageMetric> DetailMetrics(ProviderSnapshot snapshot, AppEntry? entry, QuotaRingStyle style)
    {
        var choices = DetailChoices(snapshot);
        if (choices.Count == 0) return [];
        if (entry?.CompactQuotas is { Count: > 0 } picked)
        {
            var matched = choices.Where(metric => picked.Contains(metric.Id, StringComparer.Ordinal)).ToList();
            if (matched.Count > 0) return matched;
        }
        var ringChoices = Choices(snapshot);
        if (style == QuotaRingStyle.Nested && ringChoices.Count > 0)
        {
            if (entry?.RingQuotas is { Count: > 0 } rings)
            {
                var shown = rings.Take(MaximumRings).Select(id => ringChoices.FirstOrDefault(metric => metric.Id == id)).OfType<UsageMetric>().ToList();
                if (shown.Count > 0) return shown;
            }
            return [.. ringChoices.Take(MaximumRings)];
        }
        return PrimaryMetric(ringChoices, entry, chosen: style != QuotaRingStyle.None) is { } primary ? [primary] : [choices[0]];
    }

    public static List<string> MoveGroupOrder(IReadOnlyList<string>? existingOrder, IReadOnlyList<string> visibleGroups, int from, int to)
    {
        var order = SwapGroupOrder(existingOrder, visibleGroups, -1, -1);
        var visible = visibleGroups.ToList();
        if (from < 0 || to < 0 || from >= visible.Count || to >= visible.Count) return order;
        int step = to > from ? 1 : -1;
        for (int i = from; i != to; i += step)
        {
            order = SwapGroupOrder(order, visible, i, i + step);
            (visible[i], visible[i + step]) = (visible[i + step], visible[i]);
        }
        return order;
    }

    public static string CompactReset(DateTimeOffset? date, DateTimeOffset now)
    {
        if (date is null) return "";
        var remaining = date.Value - now;
        if (remaining <= TimeSpan.Zero) return Loc.S("quotaring.reset_due");
        if (remaining.TotalDays >= 1) return $"{(int)remaining.TotalDays}d {remaining.Hours}h";
        if (remaining.TotalHours >= 1) return $"{remaining.Hours}h {remaining.Minutes}m";
        int minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        return $"{minutes}m";
    }

    public static string CompactMetricLabel(UsageMetric? metric, bool omitGroup = false)
    {
        if (metric is null) return "";
        string group = omitGroup ? "" : Loc.Label(GroupName(metric.Label));
        string rawSuffix = (metric.Label.Contains('·') ? metric.Label.Split('·')[^1] : metric.Label).Trim();
        string normalizedPeriod = rawSuffix.Replace("额度", "", StringComparison.Ordinal).Trim();
        static bool IsGenericPeriod(string text) => text.ToLowerInvariant() switch
        {
            "" or "5 小时" or "5小时" or "5h" or "每日" or "每天" or "daily" or "1d" or "每周" or "weekly" or "1w" or "7d" or "双周" or "每月" or "monthly" or "1m" or "30d" => true,
            _ => false
        };
        if (metric.Window is > 0 and var minutes && IsGenericPeriod(normalizedPeriod))
        {
            const int week = 7 * 24 * 60;
            string span = minutes == week ? Loc.S("quotaring.1w")
                : minutes % week == 0 ? Loc.S("quotaring.w", minutes / week)
                : minutes % (24 * 60) == 0 ? $"{minutes / (24 * 60)}d"
                : minutes % 60 == 0 ? $"{minutes / 60}h"
                : $"{minutes}m";
            return group.Length > 0 ? $"{group} {span}" : span;
        }
        string localized = Loc.Label(rawSuffix);
        return group.Length > 0 && localized.Length > 0 ? $"{group} {localized}" : localized;
    }

    public static string DetailText(string? name, string? label, string? figure, string? reset, bool showName, bool showLabel, bool showFigure, bool showReset)
    {
        var parts = new List<string>(4);
        if (showName && !string.IsNullOrWhiteSpace(name)) parts.Add(name.Trim());
        if (showLabel && !string.IsNullOrWhiteSpace(label)) parts.Add(label.Trim());
        if (showFigure && !string.IsNullOrWhiteSpace(figure)) parts.Add(figure.Trim());
        if (showReset && !string.IsNullOrWhiteSpace(reset)) parts.Add(reset.Trim());
        return string.Join(" ", parts);
    }

    public static string DetailText(string? name, string? figure, string? reset, bool showName, bool showFigure, bool showReset)
        => DetailText(name, null, figure, reset, showName, false, showFigure, showReset);

    public static string GroupName(string? label) => label is not null && label.Contains('·') ? label.Split('·')[0].Trim() : "";

    public static List<List<T>> OrderGroups<T>(IReadOnlyList<T> items, Func<T, string> labelOf, IReadOnlyList<string>? preferredOrder, ProviderId id, Func<T, int?>? windowOf = null)
    {
        var originalOrder = items.Select(item => GroupName(labelOf(item))).Distinct(StringComparer.Ordinal).ToList();
        int DefaultRank(string group) => id == ProviderId.Antigravity
            ? group switch { "Gemini" => 0, "Argon" => 1, { Length: > 0 } => 2, _ => 3 }
            : originalOrder.IndexOf(group);
        int PriorityRank(string group)
        {
            if (preferredOrder is { Count: > 0 } && group.Length > 0)
            {
                for (int i = 0; i < preferredOrder.Count; i++)
                    if (string.Equals(preferredOrder[i], group, StringComparison.Ordinal)) return i;
            }
            return int.MaxValue;
        }
        int ShortestWindow(IGrouping<string, T> group) => id == ProviderId.Antigravity && windowOf is not null
            ? group.Min(item => windowOf(item) is > 0 and var w ? w : int.MaxValue)
            : 0;
        return items.GroupBy(item => GroupName(labelOf(item)), StringComparer.Ordinal)
            .OrderBy(g => PriorityRank(g.Key))
            .ThenBy(g => DefaultRank(g.Key))
            .ThenBy(ShortestWindow)
            .ThenBy(g => originalOrder.IndexOf(g.Key))
            .Select(g => g.ToList())
            .ToList();
    }

    public static List<string> SwapGroupOrder(IReadOnlyList<string>? existingOrder, IReadOnlyList<string> visibleGroups, int indexA, int indexB)
    {
        var merged = new List<string>();
        if (existingOrder is not null)
        {
            foreach (var group in existingOrder)
                if (!string.IsNullOrWhiteSpace(group) && !merged.Contains(group, StringComparer.Ordinal)) merged.Add(group);
        }
        foreach (var group in visibleGroups)
            if (!string.IsNullOrWhiteSpace(group) && !merged.Contains(group, StringComparer.Ordinal)) merged.Add(group);
        if (indexA < 0 || indexB < 0 || indexA >= visibleGroups.Count || indexB >= visibleGroups.Count || indexA == indexB)
            return merged;
        int posA = merged.IndexOf(visibleGroups[indexA]);
        int posB = merged.IndexOf(visibleGroups[indexB]);
        if (posA >= 0 && posB >= 0) (merged[posA], merged[posB]) = (merged[posB], merged[posA]);
        return merged;
    }

    public static bool IsAccountBalance(UsageMetric metric) => metric is { Kind: MetricKind.Balance, Label: "账户余额" } && (metric.Total is null || metric.TotalIsTarget);

    public static IReadOnlyList<string> Automatic(ProviderSnapshot snapshot) => [.. Choices(snapshot).Take(MaximumRings).Select(metric => metric.Id)];

    public static IReadOnlyList<UsageMetric> Choices(ProviderSnapshot snapshot) => Ordered(snapshot.Metrics.Where(metric =>
        metric.UsedPercent is { } used && double.IsFinite(used) || metric.Kind is MetricKind.Balance or MetricKind.Spend && metric.Amount is not null));

    public static IReadOnlyList<UsageMetric> DetailChoices(ProviderSnapshot snapshot) => Ordered(snapshot.Metrics.Where(metric =>
        metric.UsedPercent is { } used && double.IsFinite(used)
        || metric.Kind is MetricKind.Balance or MetricKind.Spend && metric.Amount is not null
        || !string.IsNullOrWhiteSpace(metric.Label)));

    private static IReadOnlyList<UsageMetric> Ordered(IEnumerable<UsageMetric> metrics)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var groupIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var items = new List<(UsageMetric Metric, int BalanceRank, int GroupRank, int WindowRank, int Order)>();
        foreach (var metric in metrics)
        {
            if (metric.Id.Length == 0 || !seen.Add(metric.Id)) continue;
            var label = metric.Label;
            int sep = label.IndexOf('·');
            var group = sep >= 0 ? label.AsSpan(0, sep).Trim().ToString() : "";
            if (!groupIndex.TryGetValue(group, out int rank)) groupIndex[group] = rank = groupIndex.Count;
            items.Add((metric, IsAccountBalance(metric) ? 0 : 1, rank, metric.Window is > 0 ? metric.Window.Value : int.MaxValue, items.Count));
        }
        if (items.Count <= 1) return items.Count == 1 ? [items[0].Metric] : [];
        items.Sort(static (a, b) =>
        {
            int c = a.BalanceRank.CompareTo(b.BalanceRank);
            if (c != 0) return c;
            c = a.GroupRank.CompareTo(b.GroupRank);
            if (c != 0) return c;
            c = a.WindowRank.CompareTo(b.WindowRank);
            return c != 0 ? c : a.Order.CompareTo(b.Order);
        });
        var result = new UsageMetric[items.Count];
        for (int i = 0; i < items.Count; i++) result[i] = items[i].Metric;
        return result;
    }
}
