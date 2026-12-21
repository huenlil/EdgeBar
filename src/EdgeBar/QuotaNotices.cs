using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar.Core;
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal static class QuotaNotices
{
    public static readonly string AppKey = NoticeKeys.Internal("usage");
    private const string Prefix = "quota:";

    public static NoticeInput Input(QuotaLevels.Rise rise, string label, AppSettings settings)
    {
        var entry = rise.Entry;
        double used = Math.Clamp(rise.Used, 0, 100);
        string share = settings.QuotaRingRemaining
            ? Loc.S("quotanotices.left", label, 100 - used)
            : Loc.S("quotanotices.used", label, used);
        string reset = Reset(rise.Metric.ResetAt);
        var now = DateTimeOffset.Now;
        return new NoticeInput
        {
            Origin = NoticeOrigin.Internal, AppKey = AppKey, AppName = Loc.S("common.ai_usage"),
            InstanceKey = $"usage:{entry.InstanceId:N}:{rise.Metric.Id}:{now.ToUnixTimeMilliseconds()}",
            IconRef = Prefix + entry.InstanceId.ToString("N") + ":" + used.ToString("0", System.Globalization.CultureInfo.InvariantCulture),
            Title = entry.Name, Body = reset.Length > 0 ? share + " · " + reset : share,
            Category = NoticeCategory.Warning, Level = NoticeLevel.Plain, CreatedAt = now
        };
    }

    private static string Reset(DateTimeOffset? at)
    {
        if (at is not { } time) return "";
        var local = time.ToLocalTime();
        string when = local.Date == DateTime.Today ? local.ToString("HH:mm", Loc.Culture) : local.ToString("MM-dd HH:mm", Loc.Culture);
        return Loc.S("quotanotices.resets", when);
    }

    private static bool Read(Notice notice, out Guid instance, out double used)
    {
        instance = Guid.Empty; used = 0;
        if (notice.Origin != NoticeOrigin.Internal || notice.AppKey != AppKey || notice.IconRef is not { } iconRef || !iconRef.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var parts = iconRef[Prefix.Length..].Split(':');
        return parts.Length == 2 && Guid.TryParseExact(parts[0], "N", out instance)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out used);
    }

    private static Grid? Ring(Notice notice, AppSettings settings, PanelLook look, double size, double thickness)
    {
        if (!Read(notice, out var instance, out double used)) return null;
        var entry = settings.Apps.FirstOrDefault(app => app.InstanceId == instance);
        double share = settings.QuotaRingRemaining ? 100 - used : used;
        return UI.Ring(share, entry is null ? look.Hex("accent") : look.QuotaTheme(entry), size, Math.Max(1.5, size * thickness), look: look);
    }

    public static FrameworkElement? IslandMark(Notice notice, AppSettings settings, PanelLook look, double size)
    {
        if (Ring(notice, settings, look, Math.Round(size * .7), .157) is not { } ring) return null;
        ring.HorizontalAlignment = HorizontalAlignment.Center; ring.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { Width = size, Height = size, Children = { ring } };
    }

    public static FrameworkElement? PagePlate(Notice notice, AppSettings settings, PanelLook look, double size)
    {
        if (Ring(notice, settings, look, Math.Round(size * .6), .12) is not { } ring) return null;
        var entry = Read(notice, out var instance, out _) ? settings.Apps.FirstOrDefault(app => app.InstanceId == instance) : null;
        var color = (Color)ColorConverter.ConvertFromString(entry is null ? look.Hex("accent") : look.QuotaTheme(entry));
        var (bg, border) = NoticeLetter.TintBrushes(color);
        var plate = new Grid { Width = size, Height = size };
        plate.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(Math.Round(size * .28)),
            Background = bg,
            BorderBrush = border,
            BorderThickness = new Thickness(size >= 40 ? 1 : 0)
        });
        ring.HorizontalAlignment = HorizontalAlignment.Center; ring.VerticalAlignment = VerticalAlignment.Center;
        plate.Children.Add(ring);
        return plate;
    }
}
