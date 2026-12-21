using System.Text.Json;

namespace EdgeBar.Core;

public static partial class PanelThemes
{
    private const int MaximumFileBytes = 256 * 1024;

    public static string FileName(string path) => Path.GetFileName(path) == "theme.json" ? Path.GetFileName(Path.GetDirectoryName(path)) ?? "" : Path.GetFileNameWithoutExtension(path);
    public static string DisplayFileName(string path) => Path.GetFileName(path) == "theme.json" ? FileName(path) + "/theme.json" : Path.GetFileName(path);

    public static IReadOnlyList<PanelThemeInfo> LoadFolder(string folder)
    {
        List<string> files;
        try
        {
            if (!Directory.Exists(folder)) return [];
            files = Directory.EnumerateFiles(folder, "*.json").Concat(Directory.EnumerateDirectories(folder).Select(dir => Path.Combine(dir, "theme.json")).Where(File.Exists))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        var read = new List<(string Path, string Name, PanelThemeFile File, string Id, string? Error)>();
        foreach (var path in files)
        {
            string name = NormalizeId(FileName(path));
            try
            {
                if (new FileInfo(path).Length > MaximumFileBytes)
                    throw new InvalidDataException(Loc.S("panelthemes_files.the_file_is_larger_than_kb", MaximumFileBytes / 1024));
                var file = Parse(File.ReadAllText(path));
                var id = NormalizeId(file.Id.Length > 0 ? file.Id : name);
                read.Add((path, name, file, id, FileProblem(file, id)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException or ArgumentException)
            {
                read.Add((path, name, new PanelThemeFile { Name = Path.GetFileName(path) }, name, ex.Message));
            }
        }
        var taken = BuiltInIndex.Select(entry => entry.Id).Append(SystemId).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in read) if (entry.Error is not null && entry.Name == entry.Id && entry.Id.Length > 0) taken.Add(entry.Id);
        var owner = new bool[read.Count];
        foreach (int i in Enumerable.Range(0, read.Count).OrderBy(i => read[i].Name == read[i].Id ? 0 : 1).ThenBy(i => i))
            owner[i] = read[i].Error is null && taken.Add(read[i].Id);
        var found = new List<PanelThemeInfo>();
        for (int i = 0; i < read.Count; i++)
        {
            var (path, name, file, id, error) = read[i];
            if (error is null && !owner[i]) error = Loc.S("panelthemes_files.the_theme_id_is_already_used", id);
            found.Add(new PanelThemeInfo(error is null ? id : "file:" + (id.Length > 0 ? id : name) + ":" + i, PanelThemeKind.Custom, file, path, error));
        }
        return found;
    }

    public static IEnumerable<PanelThemeInfo> InAddedOrder(IEnumerable<PanelThemeInfo> themes)
    {
        static DateTime Created(string? path)
        {
            try { return path is not null && File.Exists(path) ? File.GetCreationTimeUtc(path) : DateTime.MaxValue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return DateTime.MaxValue; }
        }
        return themes.Select(theme => (Theme: theme, Created: Created(theme.Path))).OrderBy(entry => entry.Created)
            .ThenBy(entry => entry.Theme.Path, StringComparer.OrdinalIgnoreCase).Select(entry => entry.Theme);
    }

    private static string? FileProblem(PanelThemeFile file, string id)
    {
        if (file.Id.Any(ch => ch > 127))
            return Loc.S("panelthemes_files.the_theme_id_may_only_use", file.Id);
        if (id.Length == 0) return Loc.S("panelthemes_files.the_theme_has_no_id");
        if (file.FormatVersion > 1) return Loc.S("panelthemes_files.this_theme_needs_a_newer_edgebar");
        var baseId = NormalizeId(file.Base);
        if (baseId.Length > 0 && !IsBuiltIn(baseId)) return Loc.S("panelthemes_files.the_base_theme_does_not_exist", file.Base);
        if (LayerProblem(file) is { } problem) return problem;
        if (file.Night is { } night && LayerProblem(night) is { } nightProblem) return Loc.S("panelthemes_files.night_look") + nightProblem;
        if (file.Dusk is { } dusk && LayerProblem(dusk) is { } duskProblem) return Loc.S("panelthemes_files.dusk_look") + duskProblem;
        if (file.Dusk is not null && file.Night is null) return Loc.S("panelthemes_files.a_dusk_look_dusk_needs_a");
        foreach (var time in new[] { file.Daylight?.Day, file.Daylight?.Night })
            if (time is { Length: > 0 } && ParseTimeOfDay(time) is null) return Loc.S("panelthemes_files.the_time_is_not_hh_mm", time);
        if (file.Daylight?.Mode is { } mode && ParseDaylightMode(mode) is null)
            return Loc.S("panelthemes_files.unknown_daylight_mode_clock_or_system", mode);
        if (file.Daylight?.DuskMinutes is { } minutes && minutes is < MinDuskMinutes or > MaxDuskMinutes)
            return Loc.S("panelthemes_files.duskminutes_must_be_from_to", MinDuskMinutes, MaxDuskMinutes);
        return null;
    }

    private static string? LayerProblem(PanelThemeFile file)
    {
        foreach (var (key, value) in file.Colors ?? [])
        {
            if (Tokens.All(token => !string.Equals(token.Key, key, StringComparison.OrdinalIgnoreCase))) return Loc.S("panelthemes_files.unknown_color", key);
            if (!ThemeColor.TryParse(value, out _)) return Loc.S("panelthemes_files.the_color_has_the_value_which", key, value);
        }
        foreach (var (key, value) in file.Apps ?? [])
        {
            if (AppKeys.All(app => !string.Equals(app, key, StringComparison.OrdinalIgnoreCase))) return Loc.S("panelthemes_files.unknown_app_color", key);
            if (!ThemeColor.TryParse(value, out _)) return Loc.S("panelthemes_files.the_app_color_has_the_invalid", key, value);
        }
        if (file.Swatches is { } swatches && (swatches.Count > 12 || swatches.Any(value => !ThemeColor.TryParse(value, out _))))
            return Loc.S("panelthemes_files.the_picker_swatches_must_be_at");
        var decor = file.Effects?.Decor;
        var decorColors = new[] { decor?.Horizon?.Sea, decor?.Horizon?.Line, decor?.Caustics?.Color, decor?.Palm?.Color }.OfType<string>();
        foreach (var value in (file.Effects?.SurfaceGradient ?? []).Concat(file.Effects?.RimGradient ?? []).Concat(decorColors))
            if (!ThemeColor.TryParse(value, out _)) return Loc.S("panelthemes_files.the_effect_color_is_invalid", value);
        return file.Clock is { } clock ? ClockProblem(clock) : null;
    }

    private static string? ClockProblem(PanelThemeClock clock)
    {
        if (clock.Style.Length > 0 && !ClockStyles.TryParse(clock.Style, out _)) return Loc.S("panelthemes_files.unknown_clock_style", clock.Style);
        if (clock.Color.Length > 0 && ParseClockColor(clock.Color) is null) return Loc.S("panelthemes_files.unknown_clock_color", clock.Color);
        if (clock.Custom.Length > 0 && !ThemeColor.TryParse(clock.Custom, out _)) return Loc.S("panelthemes_files.the_custom_clock_color_is_invalid", clock.Custom);
        if (clock.Gradient is { } stops && (stops.Count != 3 || stops.Any(stop => !ThemeColor.TryParse(stop, out _))))
            return Loc.S("panelthemes_files.the_clock_gradient_must_be_exactly");
        foreach (var (key, value) in clock.Palette ?? [])
        {
            if (ClockColors.Swatches.All(color => ClockColors.Key(color) != key)) return Loc.S("panelthemes_files.unknown_clock_swatch", key);
            if (!ThemeColor.TryParse(value, out _)) return Loc.S("panelthemes_files.the_clock_swatch_has_the_invalid", key, value);
        }
        if (clock.Gradients is { } gradients && (gradients.Count is 0 or > 8 || gradients.Any(g => g.Stops is not { Count: 3 } || g.Stops.Any(stop => !ThemeColor.TryParse(stop, out _)))))
            return Loc.S("panelthemes_files.the_preset_gradients_must_be_one");
        return null;
    }
}
