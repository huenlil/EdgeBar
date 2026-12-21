namespace EdgeBar.Core.Notices;

public enum NoticeShapeMotion { None, Liquid, Rebound }

public sealed class NoticeStyle
{
    public const string AppColor = "app";
    public const string DefaultCustom = "#5FC4D0";
    public const double DefaultSeconds = 3;
    public static readonly double[] SecondsSteps = [.5, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
    public static readonly string[] Swatches = ["#6FA0F2", "#6CC892", "#EDA067", "#EC7B7B", "#A88DEE"];
    private static readonly Dictionary<string, string> Replaced = new(StringComparer.Ordinal)
    {
        ["#6E9CF0"] = "#6FA0F2", ["#5DC98C"] = "#6CC892", ["#F0A35E"] = "#EDA067", ["#EF6A6A"] = "#EC7B7B", ["#B58CF0"] = "#A88DEE",
        ["#9CB9FF"] = "#6FA0F2", ["#98DBB0"] = "#6CC892", ["#F0B37E"] = "#EDA067", ["#E78284"] = "#EC7B7B", ["#B9A8FF"] = "#A88DEE"
    };

    public double Seconds { get; set; } = DefaultSeconds;
    public NoticeShapeMotion? Motion { get; set; }
    public bool Liquid { get; set; }
    public bool Light { get; set; } = true;
    public string Color { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomColor { get; set; }
    public string? Sound { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCustom => Color.Length > 0 && Color != AppColor && Array.IndexOf(Swatches, Color) < 0;

    [System.Text.Json.Serialization.JsonIgnore]
    public string Custom => IsCustom ? Color : CustomColor is { Length: > 0 } kept ? kept : DefaultCustom;

    [System.Text.Json.Serialization.JsonIgnore]
    public NoticeShapeMotion EffectiveMotion => Motion ?? (Liquid ? NoticeShapeMotion.Liquid : NoticeShapeMotion.None);

    public NoticeStyle Copy() => (NoticeStyle)MemberwiseClone();

    public static double Step(double seconds)
        => double.IsFinite(seconds) ? SecondsSteps.MinBy(step => Math.Abs(step - seconds)) : DefaultSeconds;

    internal void Normalize() => Normalize(allowLiquid: true, allowLight: true, requireVisual: false);

    internal void Normalize(bool allowLiquid, bool allowLight, bool requireVisual)
    {
        Seconds = Step(Seconds);
        var motion = EffectiveMotion;
        if (!Enum.IsDefined(motion)) motion = NoticeShapeMotion.None;
        if (!allowLiquid && motion == NoticeShapeMotion.Liquid) motion = NoticeShapeMotion.None;
        if (!allowLight) Light = false;
        if (requireVisual && motion == NoticeShapeMotion.None && !Light) Light = true;
        Motion = motion;
        Liquid = motion == NoticeShapeMotion.Liquid;
        var color = (Color ?? "").Trim();
        Color = color == AppColor ? AppColor : AppPresets.NormalizeColor(color);
        if (Replaced.TryGetValue(Color, out var replacement)) Color = replacement;
        CustomColor = AppPresets.NormalizeColor(CustomColor) is { Length: > 0 } custom ? custom : null;
    }
}

public sealed class NoticeLevelStyles
{
    private static NoticeStyle DefaultText() => new() { Motion = NoticeShapeMotion.None, Light = false };

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NoticeStyle? Text { get; set; } = DefaultText();
    public NoticeStyle Flash { get; set; } = new();
    public NoticeStyle Stay { get; set; } = new() { Motion = NoticeShapeMotion.Liquid, Liquid = true };
    public NoticeStyle? Call { get; set; }

    public NoticeStyle For(NoticeLevel level) => level switch { NoticeLevel.Plain => Text ??= DefaultText(), NoticeLevel.Persistent => Stay, _ => Flash };

    public NoticeStyle ForCall() => Call ?? Stay;

    public NoticeLevelStyles Copy() => new() { Text = Text?.Copy(), Flash = Flash.Copy(), Stay = Stay.Copy(), Call = Call?.Copy() };

    public NoticeLevelStyles CopyForApp() { var copy = Copy(); copy.Text = null; return copy; }

    internal void Normalize(bool own = false)
    {
        if (own) Text = null;
        else (Text ??= DefaultText()).Normalize(allowLiquid: false, allowLight: false, requireVisual: false);
        Flash ??= new();
        Stay ??= new() { Motion = NoticeShapeMotion.Liquid, Liquid = true };
        Flash.Normalize(allowLiquid: true, allowLight: true, requireVisual: false);
        Stay.Normalize(allowLiquid: true, allowLight: true, requireVisual: true);
        Call?.Normalize(allowLiquid: true, allowLight: true, requireVisual: true);
    }

    public static NoticeStyle Of(NoticeLevel level, NoticeAppRule? rule, NoticeLevelStyles settings, bool call = false)
    {
        if (level == NoticeLevel.Plain) return settings.For(NoticeLevel.Plain);
        var styles = rule?.Styles ?? settings;
        return call && level == NoticeLevel.Persistent ? styles.ForCall() : styles.For(level);
    }
}
