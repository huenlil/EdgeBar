using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public enum MonitorPresetScope
{
    Both,
    Collapsed,
    Expanded
}

public sealed class MonitorPreset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";

    public List<CompactReading> CompactReadings { get; set; } = [];
    public bool CompactCombineRates { get; set; }
    public bool CompactCombineTotals { get; set; }

    public bool ExpandedCustomCards { get; set; }
    public List<ExpandedReading> ExpandedReadings { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ExpandedGridTile>? ExpandedGridTiles { get; set; }
    public List<ExpandedCard> ExpandedCardOrder { get; set; } = [];
    public bool MonitorTemperatures { get; set; } = true;
    public MonitorMain MonitorMain { get; set; }

    public MonitorPreset Copy() => new()
    {
        Id = Id,
        Name = Name,
        CompactReadings = [.. (CompactReadings ?? []).Select(reading => reading.Copy())],
        CompactCombineRates = CompactCombineRates,
        CompactCombineTotals = CompactCombineTotals,
        ExpandedCustomCards = ExpandedCustomCards,
        ExpandedReadings = [.. (ExpandedReadings ?? []).Select(reading => reading.Copy())],
        ExpandedGridTiles = ExpandedGridTiles is null ? null : [.. ExpandedGridTiles],
        ExpandedCardOrder = [.. ExpandedCardOrder ?? []],
        MonitorTemperatures = MonitorTemperatures,
        MonitorMain = MonitorMain
    };
}

public static class MonitorPresets
{
    public const int MaxPresets = 16;
    public const int MaxNameLength = 32;

    public static string CleanName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string collapsed = string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return collapsed.Length > MaxNameLength ? collapsed[..MaxNameLength].TrimEnd() : collapsed;
    }

    public static string DefaultName(IEnumerable<MonitorPreset> existing, string prefix)
    {
        string cleanPrefix = CleanName(prefix);
        if (cleanPrefix.Length == 0) cleanPrefix = "Custom";
        var taken = new HashSet<string>(
            existing.Select(preset => CleanName(preset.Name)).Where(name => name.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        for (int n = 1; ; n++)
        {
            string candidate = CleanName($"{cleanPrefix} {n}");
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    public static MonitorPreset Capture(AppSettings settings, string name, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string clean = CleanName(name);
        return new MonitorPreset
        {
            Id = id is { } given && given != Guid.Empty ? given : Guid.NewGuid(),
            Name = clean.Length > 0 ? clean : "Set 1",
            CompactReadings = [.. CompactMonitor.Normalize(settings.CompactReadings).Select(reading => reading.Copy())],
            CompactCombineRates = settings.CompactCombineRates,
            CompactCombineTotals = settings.CompactCombineTotals,
            ExpandedCustomCards = settings.ExpandedCustomCards,
            ExpandedReadings = [.. ExpandedMonitor.Normalize(settings.ExpandedReadings).Select(reading => reading.Copy())],
            ExpandedGridTiles = settings.ExpandedGridTiles is null ? null : ExpandedGrid.Normalize(settings.ExpandedGridTiles),
            ExpandedCardOrder = ExpandedCards.Normalize(settings.ExpandedCardOrder),
            MonitorTemperatures = settings.MonitorTemperatures,
            MonitorMain = Enum.IsDefined(settings.MonitorMain) ? settings.MonitorMain : MonitorMain.Cpu
        };
    }

    public static List<MonitorPreset> Normalize(IEnumerable<MonitorPreset?>? presets)
    {
        var result = new List<MonitorPreset>();
        var seen = new HashSet<Guid>();
        foreach (var raw in presets ?? [])
        {
            if (raw is null) continue;
            Guid id = raw.Id == Guid.Empty ? Guid.NewGuid() : raw.Id;
            if (!seen.Add(id)) continue;

            string clean = CleanName(raw.Name);
            result.Add(new MonitorPreset
            {
                Id = id,
                Name = clean.Length > 0 ? clean : $"Set {result.Count + 1}",
                CompactReadings = [.. CompactMonitor.Normalize(raw.CompactReadings).Select(reading => reading.Copy())],
                CompactCombineRates = raw.CompactCombineRates,
                CompactCombineTotals = raw.CompactCombineTotals,
                ExpandedCustomCards = raw.ExpandedCustomCards,
                ExpandedReadings = [.. ExpandedMonitor.Normalize(raw.ExpandedReadings).Select(reading => reading.Copy())],
                ExpandedGridTiles = raw.ExpandedGridTiles is null ? null : ExpandedGrid.Normalize(raw.ExpandedGridTiles),
                ExpandedCardOrder = ExpandedCards.Normalize(raw.ExpandedCardOrder),
                MonitorTemperatures = raw.MonitorTemperatures,
                MonitorMain = Enum.IsDefined(raw.MonitorMain) ? raw.MonitorMain : MonitorMain.Cpu
            });
            if (result.Count >= MaxPresets) break;
        }
        return result;
    }

    public static void Apply(AppSettings settings, MonitorPreset preset, MonitorPresetScope scope = MonitorPresetScope.Both)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(preset);

        if (scope is MonitorPresetScope.Both or MonitorPresetScope.Collapsed)
        {
            settings.CompactReadings = [.. CompactMonitor.Normalize(preset.CompactReadings).Select(reading => reading.Copy())];
            settings.CompactCombineRates = preset.CompactCombineRates;
            settings.CompactCombineTotals = preset.CompactCombineTotals;
        }

        if (scope is MonitorPresetScope.Both or MonitorPresetScope.Expanded)
        {
            var expanded = ExpandedMonitor.Normalize(preset.ExpandedReadings);
            settings.ExpandedCustomCards = preset.ExpandedCustomCards;
            settings.ExpandedReadings = [.. expanded.Select(reading => reading.Copy())];
            (settings.MonitorProcesses, settings.MonitorStorage, settings.MonitorPower, settings.MonitorFrames) = ExpandedMonitor.Switches(expanded);
            settings.ExpandedGridTiles = preset.ExpandedGridTiles is null ? null : ExpandedGrid.Normalize(preset.ExpandedGridTiles);
            settings.ExpandedCardOrder = ExpandedCards.Normalize(preset.ExpandedCardOrder);
            settings.MonitorTemperatures = preset.MonitorTemperatures;
            settings.MonitorMain = Enum.IsDefined(preset.MonitorMain) ? preset.MonitorMain : MonitorMain.Cpu;
        }
    }

    public static bool Matches(AppSettings settings, MonitorPreset preset, MonitorPresetScope scope = MonitorPresetScope.Both)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(preset);

        return scope switch
        {
            MonitorPresetScope.Collapsed => MatchesCollapsed(settings, preset),
            MonitorPresetScope.Expanded => MatchesExpanded(settings, preset),
            _ => MatchesCollapsed(settings, preset) && MatchesExpanded(settings, preset)
        };
    }

    private static bool MatchesCollapsed(AppSettings settings, MonitorPreset preset)
    {
        if (settings.CompactCombineRates != preset.CompactCombineRates
            || settings.CompactCombineTotals != preset.CompactCombineTotals)
            return false;

        var left = CompactMonitor.Normalize(settings.CompactReadings);
        var right = CompactMonitor.Normalize(preset.CompactReadings);
        if (left.Count != right.Count) return false;

        for (int i = 0; i < left.Count; i++)
        {
            var a = left[i];
            var b = right[i];
            if (a.Item != b.Item
                || a.Visible != b.Visible
                || a.ShowValue != b.ShowValue
                || a.FiguresInLine != b.FiguresInLine
                || a.Gauge != b.Gauge
                || a.OnlyHighest != b.OnlyHighest)
                return false;

            if (a.Item == CompactMonitorItems.Frames)
            {
                if (!CompactFrames.Of(a).SequenceEqual(CompactFrames.Of(b), StringComparer.OrdinalIgnoreCase))
                    return false;
            }
            else if (CompactFigures.Has(a.Item))
            {
                if (!CompactFigures.Of(a).SequenceEqual(CompactFigures.Of(b), StringComparer.OrdinalIgnoreCase))
                    return false;
            }

            if (a.Item == CompactMonitorItems.Storage
                && !CompactSources.Of(a).SequenceEqual(CompactSources.Of(b), StringComparer.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static bool MatchesExpanded(AppSettings settings, MonitorPreset preset)
    {
        var leftMain = Enum.IsDefined(settings.MonitorMain) ? settings.MonitorMain : MonitorMain.Cpu;
        var rightMain = Enum.IsDefined(preset.MonitorMain) ? preset.MonitorMain : MonitorMain.Cpu;
        if (settings.ExpandedCustomCards != preset.ExpandedCustomCards
            || settings.MonitorTemperatures != preset.MonitorTemperatures
            || leftMain != rightMain)
            return false;

        var leftReadings = ExpandedMonitor.Normalize(settings.ExpandedReadings);
        var rightReadings = ExpandedMonitor.Normalize(preset.ExpandedReadings);
        if (leftReadings.Count != rightReadings.Count) return false;
        for (int i = 0; i < leftReadings.Count; i++)
        {
            if (leftReadings[i].Item != rightReadings[i].Item || leftReadings[i].Visible != rightReadings[i].Visible)
                return false;
        }

        if (settings.ExpandedCustomCards)
        {
            if ((settings.ExpandedGridTiles is null) != (preset.ExpandedGridTiles is null))
                return false;
            if (settings.ExpandedGridTiles is not null && preset.ExpandedGridTiles is not null)
            {
                var leftTiles = ExpandedGrid.Normalize(settings.ExpandedGridTiles);
                var rightTiles = ExpandedGrid.Normalize(preset.ExpandedGridTiles);
                if (!leftTiles.SequenceEqual(rightTiles))
                    return false;
            }
        }

        return true;
    }
}
