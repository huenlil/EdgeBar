namespace EdgeBar.Core.Notices;

public enum NoticeEffect { Still, Brighten, Glow, Liquid, LiquidOnly, Rebound, ReboundGlow }

public static class NoticeLevels
{
    public static NoticeLevel Resolve(Notice notice, NoticeAppRule? rule, DateTimeOffset now)
    {
        var level = Decide(notice, rule, now);
        return level == NoticeLevel.Persistent && (!notice.SourcePresent || notice.Timing is { Stopped: true }) ? NoticeLevel.Glow : level;
    }

    private static NoticeLevel Decide(Notice notice, NoticeAppRule? rule, DateTimeOffset now)
    {
        if (rule?.Level == NoticeLevel.Silent) return NoticeLevel.Silent;
        if (notice.Call || notice.Awaited || NoticeClock.Alerting(notice.Timing, now)) return NoticeLevel.Persistent;
        if (notice.Level == NoticeLevel.Silent) return NoticeLevel.Silent;
        return notice.Level switch
        {
            NoticeLevel.Plain => NoticeLevel.Plain, NoticeLevel.Persistent => NoticeLevel.Persistent, _ => NoticeLevel.Glow
        };
    }

    // What the island plays. subdued: the notice shows beyond the rate limit, so it shows as a plain one. liquid: the style of a
    public static NoticeEffect Effect(NoticeLevel level, bool subdued, IslandForm form, bool? liquid = null, bool light = true, NoticeShapeMotion? motion = null)
    {
        var effective = subdued ? NoticeLevel.Plain : level;
        if (effective == NoticeLevel.Plain)
        {
            if (form == IslandForm.Line) return NoticeEffect.Brighten;
            // A notice beyond the rate limit (subdued) with the rebound springs still, without its backlight: shown still, it took
            return motion == NoticeShapeMotion.Rebound ? NoticeEffect.Rebound : NoticeEffect.Still;
        }
        if (effective == NoticeLevel.Persistent)
        {
            var stay = motion ?? (liquid is false ? NoticeShapeMotion.None : NoticeShapeMotion.Liquid);
            return stay switch
            {
                NoticeShapeMotion.Liquid => light ? NoticeEffect.Liquid : NoticeEffect.LiquidOnly,
                NoticeShapeMotion.Rebound when form != IslandForm.Line => light ? NoticeEffect.ReboundGlow : NoticeEffect.Rebound,
                _ => NoticeEffect.Glow
            };
        }
        if (motion is { } chosenMotion)
        {
            return chosenMotion switch
            {
                NoticeShapeMotion.Rebound => form == IslandForm.Line
                    ? (light ? NoticeEffect.Glow : NoticeEffect.Brighten)
                    : (light ? NoticeEffect.ReboundGlow : NoticeEffect.Rebound),
                NoticeShapeMotion.Liquid => light ? NoticeEffect.Liquid : NoticeEffect.LiquidOnly,
                _ => light ? NoticeEffect.Glow : (form == IslandForm.Line ? NoticeEffect.Brighten : NoticeEffect.Still)
            };
        }
        if (liquid is { } chosen)
            return !chosen ? (light ? NoticeEffect.Glow : (form == IslandForm.Line ? NoticeEffect.Brighten : NoticeEffect.Still)) : light ? NoticeEffect.Liquid : NoticeEffect.LiquidOnly;
        return effective == NoticeLevel.Lively ? NoticeEffect.Liquid : NoticeEffect.Glow;
    }

    public static double EffectLength(NoticeEffect effect, IslandForm form) => effect switch
    {
        NoticeEffect.Brighten => IslandLiquid.Breath,
        NoticeEffect.Glow => form == IslandForm.Line ? 2 * IslandLiquid.Breath : IslandLiquid.GlowLength,
        NoticeEffect.Rebound => NoticeRebound.EnterSeconds,
        NoticeEffect.ReboundGlow => form == IslandForm.Line ? 2 * IslandLiquid.Breath : Math.Max(NoticeRebound.EnterSeconds, NoticeRebound.GlowDelay + IslandLiquid.GlowLength),
        _ => 0
    };
}

public static class NoticeAligns
{
    public static double Shift(double room, double content, NoticeAlign align)
        => content >= room ? 0 : Math.Floor((room - content) * (align switch { NoticeAlign.Left => 0, NoticeAlign.Center => .5, _ => 1 }));
}
