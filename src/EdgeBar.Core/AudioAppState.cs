using System.IO;

namespace EdgeBar.Core;

public sealed record AudioAppSample(string Key, string Name, string ImagePath, float Peak, float Volume, bool Muted, bool Active);

public sealed record AudioAppInfo(string Key, string Name, string ImagePath, float Peak, float Volume, bool Muted, bool Sounding, long LastSoundAtMs);

public static class AudioAppNames
{
    public static string NormalizeKey(string? imagePath, string? processName)
    {
        if (!string.IsNullOrWhiteSpace(imagePath)) return imagePath.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(processName)) return processName.Trim().ToLowerInvariant();
        return "";
    }

    public static string CleanDisplayName(string? sessionDisplayName, string? fileDescription, string? productName, string? processName)
    {
        if (Usable(sessionDisplayName) is { } display) return display;
        if (Usable(fileDescription) is { } description) return description;
        if (Usable(productName) is { } product) return product;
        if (!string.IsNullOrWhiteSpace(processName))
        {
            string trimmed = processName.Trim();
            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[..^4];
            if (trimmed.Length > 0) return trimmed;
        }
        return "Unknown";
    }

    public static string FormatCompactLabel(AudioAppInfo primary, int extraSoundingCount)
        => extraSoundingCount > 0 ? $"{primary.Name} +{extraSoundingCount}" : primary.Name;

    private static string? Usable(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return null;
        string trimmed = candidate.Trim();
        if (trimmed.StartsWith('@') || trimmed.Contains("%SystemRoot%", StringComparison.OrdinalIgnoreCase)) return null;
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (Guid.TryParse(trimmed, out _)) return null;
        if (trimmed.Equals("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("UnrealEngine", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Application", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Host Process", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Microsoft Windows", StringComparison.OrdinalIgnoreCase))
            return null;
        return trimmed;
    }

    public static string FallbackProcessName(string? imagePath)
        => string.IsNullOrWhiteSpace(imagePath) ? "" : Path.GetFileNameWithoutExtension(imagePath.Trim());
}

public sealed class AudioAppTracker
{
    public const float SoundPeakThreshold = 0.002f;
    public const long SoundHoldMs = 2500;

    private readonly Dictionary<string, long> _lastSoundAt = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<AudioAppInfo> Update(IReadOnlyList<AudioAppSample> rawSessions, long nowMs)
    {
        if (rawSessions.Count == 0)
        {
            _lastSoundAt.Clear();
            return [];
        }

        var groups = new Dictionary<string, List<AudioAppSample>>(StringComparer.OrdinalIgnoreCase);
        foreach (var sample in rawSessions)
        {
            if (string.IsNullOrWhiteSpace(sample.Key)) continue;
            if (!groups.TryGetValue(sample.Key, out var list))
            {
                list = [];
                groups[sample.Key] = list;
            }
            list.Add(sample);
        }

        foreach (var existing in _lastSoundAt.Keys.ToList())
            if (!groups.ContainsKey(existing)) _lastSoundAt.Remove(existing);

        var result = new List<AudioAppInfo>(groups.Count);
        foreach (var (key, list) in groups)
        {
            float peak = 0f;
            bool active = false;
            bool allMuted = true;
            AudioAppSample? volumeSource = null;
            string name = "";
            string imagePath = "";

            foreach (var item in list)
            {
                float itemPeak = float.IsFinite(item.Peak) ? Math.Clamp(item.Peak, 0f, 1f) : 0f;
                if (itemPeak > peak) peak = itemPeak;
                if (item.Active) active = true;
                if (!item.Muted) allMuted = false;
                if (volumeSource is null
                    || (!volumeSource.Active && item.Active)
                    || (volumeSource.Muted && !item.Muted && (item.Active || !volumeSource.Active)))
                {
                    volumeSource = item;
                }
                if (name.Length == 0 && !string.IsNullOrWhiteSpace(item.Name)) name = item.Name.Trim();
                if (imagePath.Length == 0 && !string.IsNullOrWhiteSpace(item.ImagePath)) imagePath = item.ImagePath.Trim();
            }

            if (name.Length == 0) name = AudioAppNames.FallbackProcessName(imagePath);
            if (name.Length == 0) name = key;

            float rawVol = volumeSource is null ? 1f : volumeSource.Volume;
            float volume = float.IsFinite(rawVol) ? Math.Clamp(rawVol, 0f, 1f) : 1f;

            if (!allMuted && active && peak >= SoundPeakThreshold) _lastSoundAt[key] = nowMs;

            long lastAt = _lastSoundAt.TryGetValue(key, out var seen) ? seen : 0;
            bool sounding = !allMuted && lastAt > 0 && nowMs >= lastAt && (nowMs - lastAt) <= SoundHoldMs;
            if (!active && !sounding) continue;

            result.Add(new AudioAppInfo(key, name, imagePath, peak, volume, allMuted, sounding, lastAt));
        }

        result.Sort(static (a, b) =>
        {
            int bySounding = b.Sounding.CompareTo(a.Sounding);
            if (bySounding != 0) return bySounding;
            int byName = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            if (byName != 0) return byName;
            return StringComparer.OrdinalIgnoreCase.Compare(a.Key, b.Key);
        });
        return result;
    }

    public static AudioAppInfo? SelectPrimary(IReadOnlyList<AudioAppInfo> apps, string? previousKey, out int extraSoundingCount)
    {
        AudioAppInfo? loudest = null;
        AudioAppInfo? previous = null;
        int count = 0;

        foreach (var app in apps)
        {
            if (!app.Sounding || app.Muted) continue;
            count++;
            if (!string.IsNullOrEmpty(previousKey) && string.Equals(app.Key, previousKey, StringComparison.OrdinalIgnoreCase))
                previous = app;
            if (loudest is null
                || app.Peak > loudest.Peak
                || (app.Peak == loudest.Peak && app.LastSoundAtMs > loudest.LastSoundAtMs))
            {
                loudest = app;
            }
        }

        extraSoundingCount = Math.Max(0, count - 1);
        if (loudest is null) return null;
        if (previous is not null && (previous.Peak >= SoundPeakThreshold || loudest.Peak < SoundPeakThreshold * 2f))
            return previous;
        return loudest;
    }

    public void Reset() => _lastSoundAt.Clear();
}
