namespace EdgeBar.Core;

public sealed class ThemeChoices
{
    public sealed class AppColors
    {
        public string Theme { get; set; } = "";
        public string Warning { get; set; } = "";
        public string Critical { get; set; } = "";
    }

    public Dictionary<string, AppColors> Apps { get; set; } = [];
    public ClockStyle ClockStyle { get; set; }
    public ClockColor ClockColor { get; set; }
    public string ClockCustomColor { get; set; } = ClockColors.DefaultCustom;
    public List<string> ClockGradient { get; set; } = [];

    public ThemeChoices Copy() => new()
    {
        Apps = Apps.ToDictionary(pair => pair.Key, pair => new AppColors { Theme = pair.Value.Theme, Warning = pair.Value.Warning, Critical = pair.Value.Critical }),
        ClockStyle = ClockStyle, ClockColor = ClockColor, ClockCustomColor = ClockCustomColor, ClockGradient = [.. ClockGradient]
    };

    public static ThemeChoices From(AppSettings settings) => new()
    {
        Apps = settings.Apps.ToDictionary(app => app.InstanceId.ToString("N"), app => new AppColors { Theme = app.ThemeColor, Warning = app.WarningColor, Critical = app.CriticalColor }),
        ClockStyle = settings.ClockStyle, ClockColor = settings.ClockColor, ClockCustomColor = settings.ClockCustomColor, ClockGradient = [.. settings.ClockGradient]
    };

    public void ApplyTo(AppSettings settings)
    {
        foreach (var app in settings.Apps)
        {
            var colors = Apps.GetValueOrDefault(app.InstanceId.ToString("N"));
            app.ThemeColor = colors?.Theme ?? ""; app.WarningColor = colors?.Warning ?? ""; app.CriticalColor = colors?.Critical ?? "";
        }
        settings.ClockStyle = ClockStyle; settings.ClockColor = ClockColor; settings.ClockCustomColor = ClockCustomColor;
        if (ClockGradient.Count == 3) settings.ClockGradient = [.. ClockGradient];
    }
}

public static partial class PanelThemes
{
    public static void SwitchTheme(AppSettings settings, string from, PanelPalette? previous, string to, PanelPalette next)
    {
        from = NormalizeId(from); to = NormalizeId(to);
        settings.PanelTheme = to;
        if (from == to) return;
        settings.ThemeChoices[from] = ThemeChoices.From(settings);
        if (settings.ThemeChoices.TryGetValue(to, out var saved)) saved.ApplyTo(settings);
        else ApplyMatching(next, settings, previous);
    }

    public static void CarryAppChoices(AppSettings settings, IReadOnlyList<AppEntry> previous)
    {
        foreach (var choices in settings.ThemeChoices.Values)
        {
            var left = previous.ToList();
            var apps = new Dictionary<string, ThemeChoices.AppColors>();
            foreach (var app in settings.Apps)
            {
                int at = left.FindIndex(old => old.QuotaSource == app.QuotaSource);
                if (at < 0) continue;
                if (choices.Apps.TryGetValue(left[at].InstanceId.ToString("N"), out var colors)) apps[app.InstanceId.ToString("N")] = colors;
                left.RemoveAt(at);
            }
            choices.Apps = apps;
        }
    }

    public static void ForgetTheme(AppSettings settings, string id) => settings.ThemeChoices.Remove(NormalizeId(id));
}
