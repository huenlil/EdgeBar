using System.Text.Json;
using EdgeBar.Core;

internal static class MonitorPresetTests
{
    public static void Run(Action<string, bool> check)
    {
        // Capture snapshot preserves collapsed + expanded configurations.
        var settings = new AppSettings
        {
            CompactCombineRates = true,
            CompactCombineTotals = true,
            ExpandedCustomCards = true,
            MonitorTemperatures = false,
            MonitorMain = MonitorMain.Gpu,
            ExpandedGridTiles =
            [
                new ExpandedGridTile(ExpandedItem.Cpu, null, 0, 0, 2, 2),
                new ExpandedGridTile(ExpandedItem.Memory, null, 2, 0, 2, 1),
                new ExpandedGridTile(ExpandedItem.Storage, "C:", 0, 2, 2, 1)
            ]
        };
        settings.CompactReadings = CompactMonitor.Normalize(
        [
            new CompactReading { Item = CompactMonitorItems.Gpu, Visible = true, ShowValue = true, Figures = [CompactFigures.Usage, CompactFigures.Temperature] },
            new CompactReading { Item = CompactMonitorItems.Download, Visible = true },
            new CompactReading { Item = CompactMonitorItems.Upload, Visible = true },
            new CompactReading { Item = CompactMonitorItems.Storage, Visible = true, Sources = ["D:", "C:"] }
        ]);
        settings.ExpandedReadings = ExpandedMonitor.Normalize(
        [
            new ExpandedReading { Item = ExpandedItem.Gpu, Visible = true },
            new ExpandedReading { Item = ExpandedItem.Cpu, Visible = true },
            new ExpandedReading { Item = ExpandedItem.Memory, Visible = true },
            new ExpandedReading { Item = ExpandedItem.Frames, Visible = true },
            new ExpandedReading { Item = ExpandedItem.Storage, Visible = false }
        ]);

        var preset = MonitorPresets.Capture(settings, "  Gaming   Rig  ");
        check("MonitorPresets.Capture trims and preserves collapsed and expanded fields",
            preset.Name == "Gaming Rig"
            && preset.CompactCombineRates
            && preset.CompactCombineTotals
            && preset.CompactReadings[0].Item == CompactMonitorItems.Gpu
            && preset.CompactReadings[0].Figures?.SequenceEqual([CompactFigures.Usage, CompactFigures.Temperature]) == true
            && preset.ExpandedCustomCards
            && !preset.MonitorTemperatures
            && preset.MonitorMain == MonitorMain.Gpu
            && preset.ExpandedGridTiles?.Count == 3
            && preset.ExpandedReadings.First(r => r.Item == ExpandedItem.Frames).Visible
            && !preset.ExpandedReadings.First(r => r.Item == ExpandedItem.Storage).Visible);

        check("MonitorPresets.Matches detects full and scoped matches cleanly",
            MonitorPresets.Matches(settings, preset, MonitorPresetScope.Both)
            && MonitorPresets.Matches(settings, preset, MonitorPresetScope.Collapsed)
            && MonitorPresets.Matches(settings, preset, MonitorPresetScope.Expanded));

        // Mutate expanded only -> collapsed still matches, expanded & both do not.
        settings.MonitorTemperatures = true;
        check("MonitorPresets.Matches differentiates collapsed-only vs expanded mismatch",
            !MonitorPresets.Matches(settings, preset, MonitorPresetScope.Both)
            && MonitorPresets.Matches(settings, preset, MonitorPresetScope.Collapsed)
            && !MonitorPresets.Matches(settings, preset, MonitorPresetScope.Expanded));

        // Apply Collapsed scope only onto fresh settings preserves fresh expanded state.
        var fresh = new AppSettings
        {
            ExpandedCustomCards = false,
            MonitorTemperatures = true,
            MonitorMain = MonitorMain.Cpu
        };
        MonitorPresets.Apply(fresh, preset, MonitorPresetScope.Collapsed);
        check("MonitorPresets.Apply(Collapsed) updates collapsed readings without overwriting expanded layout",
            MonitorPresets.Matches(fresh, preset, MonitorPresetScope.Collapsed)
            && !MonitorPresets.Matches(fresh, preset, MonitorPresetScope.Expanded)
            && !fresh.ExpandedCustomCards
            && fresh.MonitorMain == MonitorMain.Cpu);

        // Apply Expanded scope only onto another target preserves its collapsed readings.
        var expandedTarget = new AppSettings { CompactCombineRates = false };
        MonitorPresets.Apply(expandedTarget, preset, MonitorPresetScope.Expanded);
        check("MonitorPresets.Apply(Expanded) updates expanded layout without overwriting collapsed strip",
            MonitorPresets.Matches(expandedTarget, preset, MonitorPresetScope.Expanded)
            && !MonitorPresets.Matches(expandedTarget, preset, MonitorPresetScope.Collapsed)
            && !expandedTarget.CompactCombineRates
            && expandedTarget.MonitorFrames
            && !expandedTarget.MonitorStorage);

        // Apply Both brings fresh settings to a complete match, isolated from mutations to preset.
        MonitorPresets.Apply(fresh, preset, MonitorPresetScope.Both);
        check("MonitorPresets.Apply(Both) restores full match",
            MonitorPresets.Matches(fresh, preset, MonitorPresetScope.Both));

        // DefaultName increments cleanly without collisions.
        var existing = new List<MonitorPreset>
        {
            new() { Name = "Custom 1" },
            new() { Name = "custom 2" }
        };
        check("MonitorPresets.DefaultName finds next unused number case-insensitively",
            MonitorPresets.DefaultName(existing, "Custom") == "Custom 3");

        // Normalize handles null items, duplicate IDs, invalid MonitorMain, empty names, and MaxPresets cap.
        var dupId = Guid.NewGuid();
        var rawList = new List<MonitorPreset?> { null };
        rawList.Add(new MonitorPreset { Id = dupId, Name = "", MonitorMain = (MonitorMain)99 });
        rawList.Add(new MonitorPreset { Id = dupId, Name = "Duplicate" });
        for (int i = 0; i < MonitorPresets.MaxPresets + 4; i++)
            rawList.Add(new MonitorPreset { Name = $"Extra {i}" });
        var normalized = MonitorPresets.Normalize(rawList);
        check("MonitorPresets.Normalize enforces valid fields, unique IDs, and MaxPresets",
            normalized.Count == MonitorPresets.MaxPresets
            && normalized[0].Name == "Set 1"
            && normalized[0].MonitorMain == MonitorMain.Cpu
            && normalized.All(p => p.Id != Guid.Empty)
            && normalized.Select(p => p.Id).Distinct().Count() == normalized.Count);

        // JSON serialization, Copy() isolation, and Profiles.GlobalKeys sharing.
        var holder = new AppSettings { MonitorPresets = [preset] };
        var copied = holder.Copy();
        copied.MonitorPresets[0].Name = "Changed";
        copied.MonitorPresets[0].ExpandedGridTiles = null;
        var roundTrip = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(holder));
        check("AppSettings serializes MonitorPresets, isolates Copy(), and shares across profiles",
            holder.MonitorPresets[0].Name == "Gaming Rig"
            && holder.MonitorPresets[0].ExpandedGridTiles?.Count == 3
            && roundTrip is not null
            && roundTrip.MonitorPresets.Count == 1
            && roundTrip.MonitorPresets[0].Name == "Gaming Rig"
            && MonitorPresets.Matches(fresh, roundTrip.MonitorPresets[0], MonitorPresetScope.Both)
            && Profiles.GlobalKeys.Contains(nameof(AppSettings.MonitorPresets)));
    }
}
