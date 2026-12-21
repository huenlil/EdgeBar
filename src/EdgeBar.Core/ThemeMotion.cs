using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public enum HoverFx { None, Reveal, Lift, Underline }

public static class MotionStyles
{
    public static HoverFx Hover(string? value, HoverFx fallback) => TryHover(value, out var style) ? style : fallback;

    public static bool TryHover(string? value, out HoverFx style)
    {
        style = HoverFx.None;
        if (string.IsNullOrWhiteSpace(value)) return false;
        value = value.Trim();
        return char.IsLetter(value[0]) && Enum.TryParse(value, true, out style) && Enum.IsDefined(style);
    }
}

public sealed record ThemeMotion(HoverFx Hover, double HoverStrength, double Pace, string Color, string Secondary)
{
    public static readonly ThemeMotion Default = new(HoverFx.None, .12, 1, "accent", "accent");
    public bool AnyInteraction => Hover != HoverFx.None && HoverStrength > 0;

    public static ThemeColor ResolveColor(PanelPalette palette, string value)
    {
        ThemeColor color;
        if (palette.Colors.Keys.FirstOrDefault(key => string.Equals(key, value, StringComparison.OrdinalIgnoreCase)) is { } key) color = palette[key];
        else if (!ThemeColor.TryParse(value, out color)) color = palette["accent"];
        return palette.Readable(color.Over(palette.Surface), PanelThemes.GraphicContrast);
    }
}

public static class MotionSafety
{
    public const double HoverMax = .3, PaceMin = .6, PaceMax = 1.6;

    public static double Amount(double? value, double max, double fallback) => value is { } v && double.IsFinite(v) ? Math.Clamp(v, 0, max) : fallback;
    public static double Pace(double? value, double fallback) => value is { } v && double.IsFinite(v) ? Math.Clamp(v, PaceMin, PaceMax) : fallback;
}

public static class HoverMarkOpacity
{
    public static double LiftHighlight(double strength, double presence)
        => .9 * Math.Clamp(strength, 0, MotionSafety.HoverMax) / MotionSafety.HoverMax * Math.Clamp(presence, 0, 1);
}

public static class MotionGate
{
    public static bool Interaction(bool allowed, ThemeMotion motion) => allowed && motion.AnyInteraction;
}

public readonly record struct MotionTiming(int HoverIn, int HoverOut, int Glide)
{
    public static MotionTiming For(double pace)
    {
        double p = Math.Clamp(double.IsFinite(pace) ? pace : 1, MotionSafety.PaceMin, MotionSafety.PaceMax);
        int hover = Ms(Eased.Hover * 1000 * p, 80, 450);
        return new(hover, Ms(hover * Eased.HoverOut / Eased.Hover, 56, 315), Ms(GlideBase * p, 90, 600));
    }

    private const double GlideBase = 360 * .6;
    private static int Ms(double value, double min, double max) => (int)Math.Round(Math.Clamp(value, min, max));
}

public static class MotionCurve
{
    public static double Linear(double elapsed, double duration) => duration <= 0 ? 1 : Math.Clamp(elapsed / duration, 0, 1);
    public static double Ease(double t) => Curves.Bezier(.22, .8, .28, 1, Math.Clamp(t, 0, 1));
    public static double HoverOut(double t) { double e = Ease(t); return e > 1 - 1e-9 ? 1 : e; }
}

public sealed class HoverTimeline
{
    public double ShownAt { get; private set; } = double.NaN;
    public double ShownFrom { get; private set; }
    public double LeftAt { get; private set; } = double.NaN;
    public double LeftFrom { get; private set; }
    public bool Leaving => !double.IsNaN(LeftAt);

    public void Arrive(double now, double from) { ShownAt = now; ShownFrom = Math.Clamp(from, 0, 1); LeftAt = double.NaN; }
    public void Leave(double now, double presence) { LeftFrom = Math.Clamp(presence, 0, 1); LeftAt = now; }

    public double Presence(double now, MotionTiming timing)
    {
        if (Leaving) return LeftFrom * (1 - MotionCurve.HoverOut(MotionCurve.Linear(now - LeftAt, timing.HoverOut / 1000.0)));
        if (double.IsNaN(ShownAt)) return 0;
        return ShownFrom + (1 - ShownFrom) * MotionCurve.Ease(MotionCurve.Linear(now - ShownAt, timing.HoverIn / 1000.0));
    }

    public bool Moving(double now, MotionTiming timing)
        => Leaving ? Presence(now, timing) > 0 : !double.IsNaN(ShownAt) && now - ShownAt < timing.HoverIn / 1000.0;
}

[JsonConverter(typeof(PanelThemeMotionConverter))]
public sealed class PanelThemeMotion
{
    public string? Hover { get; set; }
    public double? HoverStrength { get; set; }
    public double? Pace { get; set; }
    public string? Color { get; set; }
    public string? Secondary { get; set; }
    [JsonIgnore] public List<string> Problems { get; } = [];
}

internal sealed class PanelThemeMotionConverter : JsonConverter<PanelThemeMotion>
{
    public override PanelThemeMotion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var motion = new PanelThemeMotion();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            string raw = Raw(ref reader);
            motion.Problems.Add(Loc.S("thememotion.motion_must_be_an_object_not", raw));
            return motion;
        }
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string name = reader.GetString() ?? "";
            reader.Read();
            switch (name.ToLowerInvariant())
            {
                case "hover": motion.Hover = Text(ref reader, "hover", motion.Problems); break;
                case "hoverstrength": motion.HoverStrength = Number(ref reader, "hoverStrength", motion.Problems); break;
                case "pace": motion.Pace = Number(ref reader, "pace", motion.Problems); break;
                case "color": motion.Color = Text(ref reader, "color", motion.Problems); break;
                case "secondary": motion.Secondary = Text(ref reader, "secondary", motion.Problems); break;
                default: reader.Skip(); break;
            }
        }
        return motion;
    }

    private static string? Text(ref Utf8JsonReader reader, string field, List<string> problems)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.GetString();
        if (reader.TokenType != JsonTokenType.Null) problems.Add(Wrong(field, Raw(ref reader), Loc.S("thememotion.text")));
        return null;
    }

    private static double? Number(ref Utf8JsonReader reader, string field, List<string> problems)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out double value)) return value;
        if (reader.TokenType != JsonTokenType.Null) problems.Add(Wrong(field, Raw(ref reader), Loc.S("thememotion.a_number")));
        return null;
    }

    private static string Wrong(string field, string raw, string kind)
        => Loc.S("thememotion.the_motion_value_is_not_it", field, raw, kind);

    private static string Raw(ref Utf8JsonReader reader)
    {
        using var value = JsonDocument.ParseValue(ref reader);
        string raw = value.RootElement.GetRawText();
        return raw.Length > 40 ? raw[..40] + "…" : raw;
    }

    public override void Write(Utf8JsonWriter writer, PanelThemeMotion value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Hover is { } hover) writer.WriteString("hover", hover);
        if (value.HoverStrength is { } strength) writer.WriteNumber("hoverStrength", strength);
        if (value.Pace is { } pace) writer.WriteNumber("pace", pace);
        if (value.Color is { } color) writer.WriteString("color", color);
        if (value.Secondary is { } secondary) writer.WriteString("secondary", secondary);
        writer.WriteEndObject();
    }
}

public static partial class PanelThemes
{
    public static IReadOnlyList<string> Warnings(PanelThemeFile file)
    {
        var warnings = new List<string>();
        void Look(PanelThemeFile? look, string prefix)
        {
            if (look?.Motion is not { } motion) return;
            warnings.AddRange(motion.Problems.Select(problem => prefix + problem));
            if (motion.Hover is { } hover && !string.IsNullOrWhiteSpace(hover) && !MotionStyles.TryHover(hover, out _))
                warnings.Add(prefix + Loc.S("thememotion.unknown_hover_style_use_none_reveal", hover));
        }
        Look(file, "");
        Look(file.Night, Loc.S("panelthemes_files.night_look"));
        Look(file.Dusk, Loc.S("panelthemes_files.dusk_look"));
        return warnings;
    }

    private static ThemeMotion MotionValues(IEnumerable<PanelThemeFile> chain)
    {
        var m = ThemeMotion.Default;
        foreach (var layer in chain)
        {
            if (layer.Motion is not { } motion) continue;
            m = m with
            {
                Hover = MotionStyles.Hover(motion.Hover, m.Hover),
                HoverStrength = MotionSafety.Amount(motion.HoverStrength, MotionSafety.HoverMax, m.HoverStrength),
                Pace = MotionSafety.Pace(motion.Pace, m.Pace),
                Color = motion.Color is { Length: > 0 } color && color.Trim() is { Length: > 0 } c ? c : m.Color,
                Secondary = motion.Secondary is { Length: > 0 } secondary && secondary.Trim() is { Length: > 0 } s ? s : m.Secondary
            };
        }
        return m;
    }
}
