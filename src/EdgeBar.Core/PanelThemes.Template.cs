using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public static partial class PanelThemes
{
    private const string TemplateId = "my-theme", TemplateName = "我的主题", TemplateNameEn = "My theme",
        TemplateDescription = "一句话描述这个主题。", TemplateDescriptionEn = "One sentence about this theme.";
    private static string? _template;
    public static string Template => _template ??= Resource(typeof(PanelThemes).Assembly.GetManifestResourceNames()
        .Single(name => name.EndsWith(".Templates.theme-template.json", StringComparison.Ordinal)));

    public static string CreateFromTemplate(string folder, PanelPalette? start = null, string? baseId = null, PanelThemeFile? source = null)
    {
        Directory.CreateDirectory(folder);
        var existing = LoadFolder(folder);
        var ids = existing.Select(theme => theme.Id).Concat(existing.Select(theme => NormalizeId(theme.File.Id))).ToHashSet(StringComparer.Ordinal);
        string path; int n = 1;
        do { path = Path.Combine(folder, n == 1 ? TemplateId + ".json" : $"{TemplateId}-{n}.json"); n++; }
        while (File.Exists(path) || Directory.Exists(Path.ChangeExtension(path, null)) || ids.Contains(Path.GetFileNameWithoutExtension(path)));
        File.WriteAllText(path, FillTemplate(Path.GetFileNameWithoutExtension(path), start, baseId, source));
        File.SetCreationTimeUtc(path, DateTime.UtcNow);
        return path;
    }

    public static string FillTemplate(string id, PanelPalette? start = null, string? baseId = null, PanelThemeFile? source = null)
    {
        string number = Regex.Match(id, @"-(\d+)$") is { Success: true } suffix ? " " + suffix.Groups[1].Value : "";
        var text = Template.Replace($"\"id\": \"{TemplateId}\"", $"\"id\": \"{id}\"", StringComparison.Ordinal)
            .Replace($"\"name\": \"{TemplateName}\"", $"\"name\": \"{TemplateName}{number}\"", StringComparison.Ordinal)
            .Replace($"\"nameEn\": \"{TemplateNameEn}\"", $"\"nameEn\": \"{TemplateNameEn}{number}\"", StringComparison.Ordinal)
            .Replace($"\"description\": \"{TemplateDescription}\"", "\"description\": \"\"", StringComparison.Ordinal)
            .Replace($"\"descriptionEn\": \"{TemplateDescriptionEn}\"", "\"descriptionEn\": \"\"", StringComparison.Ordinal);
        if (baseId is { Length: > 0 } && IsBuiltIn(baseId)) text = text.Replace($"\"base\": \"{Dark}\"", $"\"base\": \"{baseId}\"", StringComparison.Ordinal);
        if (start is null) return text;
        text = Regex.Replace(text, @"""(\w+)"": ""#[0-9A-Fa-f]{6,8}""", match => Tokens.Any(token => token.Key == match.Groups[1].Value) || AppKeys.Contains(match.Groups[1].Value)
            ? $"\"{match.Groups[1].Value}\": \"{TemplateColor(start, match.Groups[1].Value)}\"" : match.Value);
        if (start.Clock is { } clock) text = FillClock(text, start, clock);
        if (start.HasOwnSwatches) text = Regex.Replace(text, @"// ""swatches"": \[[^\]]*\]", "\"swatches\": " + ColorList(start.Swatches));
        string written = baseId is { Length: > 0 } && IsBuiltIn(baseId) ? baseId : Dark;
        if (start.Motion != Resolve(BuiltIn(written)!).Motion) text = Regex.Replace(text, @"// ""motion"": \{[^}]*\}", MotionJson(start.Motion));
        var effects = start.Effects;
        text = Regex.Replace(text, @"""surfaceGradient"": \[\]", "\"surfaceGradient\": " + ColorList(effects.SurfaceGradient));
        text = Regex.Replace(text, @"""rimGradient"": \[\]", "\"rimGradient\": " + ColorList(effects.RimGradient));
        foreach (var key in EffectKeys)
            text = Regex.Replace(text, $"\"{key}\": [0-9.]+", $"\"{key}\": {Effect(effects, key).ToString("0.###", CultureInfo.InvariantCulture)}");
        if (effects.Decor is { } decor)
            text = new Regex(@"(""texture"": [0-9.]+)(,?)").Replace(text, match => match.Groups[1].Value + ", \"decor\": " + DecorJson(decor) + match.Groups[2].Value, 1);
        return source?.Night is { } night ? AppendNight(text, night, source.Dusk, source.Daylight) : text;
    }

    private static string AppendNight(string text, PanelThemeFile night, PanelThemeFile? dusk, PanelThemeDaylight? daylight)
    {
        static string? Layer(PanelThemeFile look)
        {
            var layer = new PanelThemeFile { Colors = look.Colors, Apps = look.Apps, Effects = look.Effects, Clock = look.Clock, Motion = look.Motion };
            if (JsonSerializer.SerializeToNode(layer, Json) is not JsonObject json) return null;
            json.Remove("formatVersion");
            static void Trim(JsonNode? node)
            {
                if (node is JsonArray array) { foreach (var item in array) Trim(item); return; }
                if (node is not JsonObject members) return;
                foreach (var key in members.Where(pair => pair.Key == "displayName" || pair.Value is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text) && text.Length == 0)
                    .Select(pair => pair.Key).ToList()) members.Remove(key);
                foreach (var (_, value) in members) Trim(value);
            }
            Trim(json);
            return json.ToJsonString(Json).ReplaceLineEndings("\n  ");
        }
        if (Layer(night) is not { } nightJson) return text;
        var members = new List<string>();
        if (daylight is { } hours)
        {
            var fields = new List<string>();
            if (hours.Mode.Length > 0) fields.Add($"\"mode\": {Quote(hours.Mode)}");
            fields.Add($"\"day\": {Quote(hours.Day)}");
            fields.Add($"\"night\": {Quote(hours.Night)}");
            if (hours.DuskMinutes is { } minutes) fields.Add($"\"duskMinutes\": {minutes.ToString(CultureInfo.InvariantCulture)}");
            members.Add($"\"daylight\": {{ {string.Join(", ", fields)} }}");
        }
        members.Add("\"night\": " + nightJson);
        if (dusk is not null && Layer(dusk) is { } duskJson) members.Add("\"dusk\": " + duskJson);
        int end = text.LastIndexOf('}');
        return end < 0 ? text : text[..end].TrimEnd() + ",\n  " + string.Join(",\n  ", members) + "\n}\n";
    }

    private static string MotionJson(ThemeMotion m) => FormattableString.Invariant(
        $"\"motion\": {{ \"hover\": {Quote(m.Hover.ToString().ToLowerInvariant())}, \"hoverStrength\": {m.HoverStrength:R}, \"pace\": {m.Pace:R}, \"color\": {Quote(m.Color)}, \"secondary\": {Quote(m.Secondary)} }}");

    private static string DecorJson(PanelDecor decor)
    {
        var file = new PanelThemeDecor
        {
            Horizon = decor.Horizon is { } h ? new PanelThemeHorizon { At = h.At, Sea = h.Sea.ToString(), Line = h.Line?.ToString() } : null,
            Caustics = decor.Caustics is { } caustics ? new PanelThemeMotif { Color = caustics.ToString() } : null,
            Palm = decor.Palm is { } palm ? new PanelThemeMotif { Color = palm.ToString() } : null
        };
        return Regex.Replace(JsonSerializer.Serialize(file, Json), @"\s*\n\s*", " ");
    }

    private static string TemplateColor(PanelPalette start, string key) => start.Colors.TryGetValue(key, out var color) ? color.ToString() : start.Apps[key].ToString();

    private static string FillClock(string text, PanelPalette start, PanelThemeClock clock)
    {
        if (ClockStyles.TryParse(clock.Style, out var style)) text = Regex.Replace(text, @"""style"": ""\w+""", $"\"style\": \"{style.ToString().ToLowerInvariant()}\"");
        if (ParseClockColor(clock.Color) is { } color) text = Regex.Replace(text, @"""color"": ""\w+""", $"\"color\": \"{ClockColorKey(color)}\"");
        if (clock.Custom.Length > 0) text = Regex.Replace(text, @"""custom"": ""#[0-9A-Fa-f]{6}""", $"\"custom\": \"{clock.Custom}\"");
        if (clock.Gradient is { Count: 3 } gradient) text = Regex.Replace(text, @"""gradient"": \[[^\]]*\]", "\"gradient\": " + ColorList(gradient));
        var swatches = string.Join(", ", ClockColors.Swatches.Select(swatch => $"\"{ClockColors.Key(swatch)}\": \"{start.ClockPreset(swatch)}\""));
        text = Regex.Replace(text, @"""palette"": \{[^}]*\}", "\"palette\": { " + swatches + " }");
        var presets = string.Join(",\n", start.ClockGradients.Select(g => $"      {{ \"name\": {Quote(g.Name)}, \"nameEn\": {Quote(g.NameEn)}, \"stops\": {ColorList(g.Stops)} }}"));
        return Regex.Replace(text, @"""gradients"": \[\s*\n(?:.*\n)*?    \]", "\"gradients\": [\n" + presets + "\n    ]");
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value, Json);
    private static string ColorList<T>(IEnumerable<T> colors) => "[" + string.Join(", ", colors.Select(color => $"\"{color}\"")) + "]";
}
