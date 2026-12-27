using System.Text.Json;
using System.Text.Json.Nodes;

namespace EdgeBar.Core;

public sealed class AppProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public JsonObject? Values { get; set; }
    public AppProfile Copy() => new() { Id = Id, Name = Name, Values = (JsonObject?)Values?.DeepClone() };
}

public enum ProfileTrigger { Running, Foreground }

public sealed class ProfileRuleDisplay
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Hidden { get; set; }
    public Guid? Profile { get; set; }
    public ProfileRuleDisplay Copy() => new() { Id = Id, Name = Name, Hidden = Hidden, Profile = Profile };
}

public sealed class ProfileRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public ProfileTrigger Trigger { get; set; }
    public Guid? Profile { get; set; }
    public List<ProfileRuleDisplay> Displays { get; set; } = [];
    public bool ClickThrough { get; set; }
    public ProfileRule Copy() => new() { Id = Id, Enabled = Enabled, Name = Name, Path = Path, Trigger = Trigger, Profile = Profile, Displays = [.. Displays.Select(d => d.Copy())], ClickThrough = ClickThrough };
    public bool Matches(string? processName, string? imagePath) => ScreenPolicy.Matches(new FullscreenRule(Name, Path), processName, imagePath);
}

public static class Profiles
{
    public const int Maximum = 20;
    public const int MaximumRules = 32;
    public const int MaximumName = 40;

    public static readonly IReadOnlySet<string> GlobalKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(AppSettings.AppVersion), nameof(AppSettings.LaunchAtStartup), nameof(AppSettings.ShowTrayIcon), nameof(AppSettings.Theme),
        nameof(AppSettings.ThemeChoices), nameof(AppSettings.Language), nameof(AppSettings.UiFont), nameof(AppSettings.SettingsFollowsFont),
        nameof(AppSettings.HideHotkey), nameof(AppSettings.ExpandHotkey), nameof(AppSettings.ResizeHotkey), nameof(AppSettings.MoveHotkey),
        nameof(AppSettings.ClickThroughHotkey), nameof(AppSettings.SettingsHotkey), nameof(AppSettings.Page1Hotkey), nameof(AppSettings.Page2Hotkey),
        nameof(AppSettings.Page3Hotkey), nameof(AppSettings.Page4Hotkey), nameof(AppSettings.Page5Hotkey), nameof(AppSettings.Page6Hotkey),
        nameof(AppSettings.Page7Hotkey), nameof(AppSettings.Page8Hotkey), nameof(AppSettings.Page9Hotkey), nameof(AppSettings.Page10Hotkey),
        nameof(AppSettings.RefreshHotkey), nameof(AppSettings.CycleStyleHotkey), nameof(AppSettings.LineStyleHotkey), nameof(AppSettings.NextProfileHotkey), nameof(AppSettings.HoldClickThroughHotkey), nameof(AppSettings.ReleaseMemoryHotkey),
        nameof(AppSettings.PixelShift), nameof(AppSettings.ClickThrough), nameof(AppSettings.ClickThroughByRule), nameof(AppSettings.ClickThroughPanel), nameof(AppSettings.ClickThroughKeyboard),
        nameof(AppSettings.AppleMusicFullControl), nameof(AppSettings.IgnoredMediaApps),
        nameof(AppSettings.Display), nameof(AppSettings.DisplayMonitors),
        nameof(AppSettings.WeatherCities), nameof(AppSettings.WeatherSelected), nameof(AppSettings.Weather),
        nameof(AppSettings.ClipboardRecord), nameof(AppSettings.ClipboardCopyNotice), nameof(AppSettings.ClipboardClickCopyOnly), nameof(AppSettings.ClipboardExcluded), nameof(AppSettings.ClipboardKeepHistory),
        nameof(AppSettings.ClipboardKeepFor), nameof(AppSettings.TransferDragOut), nameof(AppSettings.TransferRemoveAfterCopyDrop),
        nameof(AppSettings.MonitorTrafficPeriod), nameof(AppSettings.MonitorGpu), nameof(AppSettings.MonitorGpuName), nameof(AppSettings.MonitorGpuUsage), nameof(AppSettings.MonitorPresets),
        nameof(AppSettings.DeviceChoices), nameof(AppSettings.MemoryMode), nameof(AppSettings.TrimMemoryWhenIdle), nameof(AppSettings.UsageAutoSync),
        nameof(AppSettings.SettingsWindowWidth), nameof(AppSettings.SettingsWindowHeight), nameof(AppSettings.SettingsWindowMaximized),
        nameof(AppSettings.IncludeWsl), nameof(AppSettings.Apps),
        nameof(AppSettings.Profiles), nameof(AppSettings.CurrentProfile), nameof(AppSettings.ReturnProfile), nameof(AppSettings.ProfileRules),
        nameof(AppSettings.FullscreenExceptions), nameof(AppSettings.MouseWheelPages),
        nameof(AppSettings.NoticeWslDistros), nameof(AppSettings.NoticeCommandAccess), nameof(AppSettings.NoticeStyles), nameof(AppSettings.NoticeStaySeconds), nameof(AppSettings.NoticeSoundVolume), nameof(AppSettings.NoticeStripIcons), nameof(AppSettings.NoticeStripSummary), nameof(AppSettings.NoticeLineDot), nameof(AppSettings.NoticeStripAgents), nameof(AppSettings.NoticeAgentsMerged), nameof(AppSettings.NoticeHoverStays),
        nameof(AppSettings.NoticeCodeCopy), nameof(AppSettings.NoticeCodes), nameof(AppSettings.NoticeRespectFocus), nameof(AppSettings.NoticesPausedUntil),
        nameof(AppSettings.NoticeHistory), nameof(AppSettings.NoticeHistoryHours), nameof(AppSettings.NoticeHotkey),
        nameof(AppSettings.NoticeApps), nameof(AppSettings.NoticeClockUnlisted), nameof(AppSettings.AgentHarnessesFound), nameof(AppSettings.AgentWslFound), nameof(AppSettings.AgentApprovalsHeld), nameof(AppSettings.AgentQuestionsHeld), nameof(AppSettings.AgentHarnessesSeen), nameof(AppSettings.AgentStyles), nameof(AppSettings.AgentStyleOf), nameof(AppSettings.MailAccounts),
        nameof(AppSettings.AgendaStripMode), nameof(AppSettings.AgendaStripEvents), nameof(AppSettings.AgendaStripTodos), nameof(AppSettings.AgendaStripNote), nameof(AppSettings.AgendaStripEventForm), nameof(AppSettings.AgendaStripTodoForm),
        nameof(AppSettings.AgendaWeekStart), nameof(AppSettings.AgendaEventMinutes), nameof(AppSettings.AgendaRemindTimed), nameof(AppSettings.AgendaRemindAllDay), nameof(AppSettings.AgendaSnoozeMinutes),
        nameof(AppSettings.AgendaLeftTodos), nameof(AppSettings.AgendaDoneTodos), nameof(AppSettings.AgendaFromNotices), nameof(AppSettings.AgendaRemindOthers),
        nameof(AppSettings.DockItems), nameof(AppSettings.DockMenuHotkey)
    };

    public static bool IsProfileKey(string key) => !GlobalKeys.Contains(key);

    public static JsonObject Values(AppSettings settings)
    {
        var all = JsonSerializer.SerializeToNode(settings)!.AsObject();
        return new JsonObject(all.Where(pair => IsProfileKey(pair.Key)).Select(pair => KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
    }

    private static readonly Lazy<JsonObject> Defaults = new(() => Values(new AppSettings()));

    public static AppSettings With(AppSettings settings, JsonObject? values)
    {
        var all = JsonSerializer.SerializeToNode(settings)!.AsObject();
        if (values is not null)
        {
            foreach (var (key, value) in Defaults.Value)
                if (!values.ContainsKey(key)) all[key] = value?.DeepClone();
            foreach (var (key, value) in values)
                if (IsProfileKey(key)) all[key] = value?.DeepClone();
        }
        var merged = all.Deserialize<AppSettings>() ?? new();
        merged.Normalize();
        return merged;
    }

    public static AppProfile? Find(AppSettings settings, Guid? id) => id is { } wanted ? settings.Profiles.FirstOrDefault(p => p.Id == wanted) : null;
    public static AppProfile Current(AppSettings settings) => Find(settings, settings.CurrentProfile) ?? settings.Profiles[0];
    public static string Name(AppSettings settings, Guid? id) => Find(settings, id) is { } profile ? Name(profile) : "";
    public static string Name(AppProfile profile) => profile.Name;
    public static string NextName(AppSettings settings)
    {
        for (int n = 1; ; n++)
        {
            var name = Loc.S("profiles.profile_2", n);
            if (!settings.Profiles.Any(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase))) return name;
        }
    }

    public static AppSettings For(AppSettings settings, Guid id)
    {
        if (id == settings.CurrentProfile || Find(settings, id) is not { } profile) return settings;
        var shown = With(settings, profile.Values);
        AppColorsFor(shown, settings);
        return shown;
    }

    private static void AppColorsFor(AppSettings shown, AppSettings current)
    {
        var theme = PanelThemes.NormalizeId(shown.PanelTheme);
        if (theme == PanelThemes.NormalizeId(current.PanelTheme) || !shown.ThemeChoices.TryGetValue(theme, out var kept)) return;
        foreach (var app in shown.Apps)
            if (kept.Apps.TryGetValue(app.InstanceId.ToString("N"), out var colors))
            { app.ThemeColor = colors.Theme; app.WarningColor = colors.Warning; app.CriticalColor = colors.Critical; }
    }

    public static void Keep(AppSettings settings) => Current(settings).Values = Values(settings);

    public static AppSettings Switch(AppSettings settings, Guid to)
    {
        if (to == settings.CurrentProfile || Find(settings, to) is not { } target) return settings.Copy();
        var left = settings.Copy(); Keep(left);
        var next = With(left, target.Values);
        var from = PanelThemes.NormalizeId(left.PanelTheme);
        var theme = PanelThemes.NormalizeId(next.PanelTheme);
        if (from != theme)
        {
            next.ThemeChoices[from] = ThemeChoices.From(left);
            if (next.ThemeChoices.TryGetValue(theme, out var kept))
                foreach (var app in next.Apps)
                {
                    var colors = kept.Apps.GetValueOrDefault(app.InstanceId.ToString("N"));
                    app.ThemeColor = colors?.Theme ?? ""; app.WarningColor = colors?.Warning ?? ""; app.CriticalColor = colors?.Critical ?? "";
                }
        }
        next.CurrentProfile = to;
        next.Normalize();
        return next;
    }

    public static AppSettings Store(AppSettings settings, Guid id, AppSettings edited)
    {
        if (id == settings.CurrentProfile) return edited;
        var next = With(edited, Values(settings));
        if (PanelThemes.NormalizeId(edited.PanelTheme) != PanelThemes.NormalizeId(settings.PanelTheme))
        {
            next.ThemeChoices[PanelThemes.NormalizeId(edited.PanelTheme)] = ThemeChoices.From(edited);
            foreach (var app in next.Apps)
                if (settings.Entry(app.InstanceId) is { } own) { app.ThemeColor = own.ThemeColor; app.WarningColor = own.WarningColor; app.CriticalColor = own.CriticalColor; }
        }
        next.Profiles = [.. settings.Profiles.Select(p => p.Copy())];
        next.CurrentProfile = settings.CurrentProfile; next.ReturnProfile = settings.ReturnProfile;
        next.ProfileRules = [.. edited.ProfileRules.Select(r => r.Copy())];
        if (Find(next, id) is { } stored) stored.Values = Values(edited);
        next.Normalize();
        return next;
    }

    public static AppProfile Duplicate(AppSettings settings, Guid from, string name)
    {
        var source = Find(settings, from);
        var values = source is null || source.Id == settings.CurrentProfile ? Values(settings) : (JsonObject?)source.Values?.DeepClone() ?? Values(settings);
        return new AppProfile { Name = name, Values = values };
    }
    public static AppProfile Blank(string name) => new() { Name = name, Values = (JsonObject)Defaults.Value.DeepClone() };

    public static string FreeName(AppSettings settings, string name, Guid? except = null)
    {
        name = Clean(name);
        if (name.Length == 0) name = Loc.S("profiles.profile");
        bool Taken(string candidate) => settings.Profiles.Any(p => p.Id != except && string.Equals(Name(p), candidate, StringComparison.CurrentCultureIgnoreCase));
        if (!Taken(name)) return name;
        for (int n = 2; ; n++) { var candidate = $"{name} {n}"; if (!Taken(candidate)) return candidate; }
    }

    public static string Clean(string? name)
    {
        var text = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > MaximumName ? text[..MaximumName] : text;
    }

    public static ProfileRule? Holding(IEnumerable<ProfileRule> rules, Func<string, bool> runs, string? foregroundName, string? foregroundPath)
    {
        foreach (var rule in rules)
        {
            if (!rule.Enabled) continue;
            bool holds = rule.Trigger == ProfileTrigger.Foreground
                ? (foregroundName is { Length: > 0 } || foregroundPath is { Length: > 0 }) && rule.Matches(foregroundName, foregroundPath)
                : RunName(rule) is { Length: > 0 } name && runs(name + ".exe");
            if (holds) return rule;
        }
        return null;
    }

    public static AppSettings? RuleClickThrough(AppSettings current, AppSettings? settings, ProfileRule? rule)
    {
        bool through = rule?.ClickThrough == true;
        if (through && !current.ClickThrough) { settings ??= current.Copy(); settings.ClickThrough = settings.ClickThroughByRule = true; }
        else if (!through && current.ClickThroughByRule) { settings ??= current.Copy(); settings.ClickThrough = settings.ClickThroughByRule = false; }
        return settings;
    }

    public static string RunName(ProfileRule rule)
    {
        var name = ScreenPolicy.NormalizeName(rule.Name);
        return name.Length > 0 ? name : ScreenPolicy.NormalizeName(System.IO.Path.GetFileName(ScreenPolicy.NormalizePath(rule.Path)));
    }

    public static void Normalize(AppSettings settings)
    {
        var seen = new HashSet<Guid>();
        var profiles = (settings.Profiles ?? []).OfType<AppProfile>().Where(p => p.Id != Guid.Empty && seen.Add(p.Id)).Take(Maximum).ToList();
        if (profiles.Count == 0) profiles.Add(new AppProfile { Id = settings.CurrentProfile != Guid.Empty ? settings.CurrentProfile : Guid.NewGuid() });
        if (!profiles.Any(p => p.Id == settings.CurrentProfile)) settings.CurrentProfile = profiles[0].Id;
        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var profile in profiles) { profile.Name = Clean(profile.Name); if (profile.Name.Length > 0) names.Add(profile.Name); }
        var named = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var profile in profiles)
        {
            var name = profile.Name;
            if (name.Length == 0)
            {
                for (int n = 1; ; n++) { name = Loc.S("profiles.profile_2", n); if (!names.Contains(name)) break; }
                names.Add(name);
            }
            var unique = name;
            for (int n = 2; !named.Add(unique); n++) unique = $"{name} {n}";
            profile.Name = unique;
            if (profile.Id == settings.CurrentProfile) profile.Values ??= Values(settings);
            else profile.Values ??= [];
        }
        settings.Profiles = profiles;
        if (settings.ReturnProfile is { } back && (back == settings.CurrentProfile || !profiles.Any(p => p.Id == back))) settings.ReturnProfile = null;
        Guid? Known(Guid? id) => id is { } value && profiles.Any(p => p.Id == value) ? value : null;
        var ruleIds = new HashSet<Guid>();
        settings.ProfileRules = (settings.ProfileRules ?? []).OfType<ProfileRule>()
            .Select(rule =>
            {
                rule.Name = ScreenPolicy.NormalizeName(rule.Name); rule.Path = ScreenPolicy.NormalizePath(rule.Path);
                if (rule.Name.Length == 0 && rule.Path.Length > 0) rule.Name = System.IO.Path.GetFileNameWithoutExtension(rule.Path);
                if (!Enum.IsDefined(rule.Trigger)) rule.Trigger = ProfileTrigger.Running;
                if (rule.Id == Guid.Empty || !ruleIds.Add(rule.Id)) { rule.Id = Guid.NewGuid(); ruleIds.Add(rule.Id); }
                rule.Profile = Known(rule.Profile);
                rule.Displays = (rule.Displays ?? []).OfType<ProfileRuleDisplay>().Where(d => !string.IsNullOrWhiteSpace(d.Id))
                    .Select(d => new ProfileRuleDisplay { Id = d.Id.Trim(), Name = (d.Name ?? "").Trim(), Hidden = d.Hidden, Profile = d.Hidden ? null : Known(d.Profile) })
                    .DistinctBy(d => d.Id).ToList();
                return rule;
            })
            .Where(rule => rule.Name.Length > 0).Take(MaximumRules).ToList();
        settings.DisplayMonitors = settings.DisplayMonitors.Select(d => d.Profile is { } id && Known(id) is null ? d with { Profile = null } : d).ToList();
    }
}
