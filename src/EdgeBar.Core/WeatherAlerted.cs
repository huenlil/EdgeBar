namespace EdgeBar.Core;

public enum WarningSeen
{
    New,
    Known,
    Extended
}

public static class WeatherAlerted
{
    public static bool FromNws(WarningItem warning) => warning.Id.Contains("urn:oid:2.49.0.1.840", StringComparison.Ordinal);

    public static string Key(string site, WarningItem warning)
    {
        if (FromNws(warning)) return string.Join("|", site, "nws", warning.Type, warning.Sender);
        return warning.Id.Length > 0 ? site + "|" + warning.Id
            : string.Join("|", site, warning.Type, warning.Level, warning.IssuedAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? warning.Title);
    }

    private static readonly TimeSpan Keep = TimeSpan.FromHours(36);
    private static readonly TimeSpan Renew = TimeSpan.FromDays(1);

    public static DateTimeOffset Until(WarningItem warning, DateTimeOffset? known, DateTimeOffset now)
    {
        if (warning.ExpireTime is { } expiry) return expiry;
        return known is { } kept && kept - now >= Renew ? kept : now + Keep;
    }

    public static WarningSeen See(IDictionary<string, DateTimeOffset> record, string key, DateTimeOffset until, DateTimeOffset now)
    {
        if (record.TryGetValue(key, out var known) && known >= now)
        {
            if (until <= known) return WarningSeen.Known;
            record[key] = until;
            return WarningSeen.Extended;
        }
        record[key] = until;
        return WarningSeen.New;
    }

    public static WarningSeen See(
        IDictionary<string, DateTimeOffset> record,
        IDictionary<string, WarningTone>? tones,
        string site,
        WarningItem warning,
        DateTimeOffset now)
        => See(record, tones, site, warning, now, out _);

    public static WarningSeen See(
        IDictionary<string, DateTimeOffset> record,
        IDictionary<string, WarningTone>? tones,
        string site,
        WarningItem warning,
        DateTimeOffset now,
        out bool mutated)
    {
        mutated = false;
        string key = Key(site, warning);
        var currentTone = WeatherText.Tone(warning);
        DateTimeOffset? known = record.TryGetValue(key, out var existing) && existing >= now ? existing : null;

        if (known is null && warning.SupersedesIds is { Length: > 0 } supIds)
        {
            bool matchedAny = false;
            DateTimeOffset maxOldUntil = DateTimeOffset.MinValue;
            bool hasOldTone = false;
            WarningTone maxOldTone = WarningTone.Blue;
            foreach (var rawId in supIds)
            {
                if (string.IsNullOrWhiteSpace(rawId)) continue;
                string oldKey = site + "|" + rawId.Trim();
                if (record.TryGetValue(oldKey, out var oldUntil) && oldUntil >= now)
                {
                    matchedAny = true;
                    if (oldUntil > maxOldUntil) maxOldUntil = oldUntil;
                    if (tones is not null && tones.TryGetValue(oldKey, out var oldTone))
                    {
                        if (!hasOldTone || oldTone > maxOldTone) { maxOldTone = oldTone; hasOldTone = true; }
                    }
                    record.Remove(oldKey);
                    tones?.Remove(oldKey);
                }
            }
            if (matchedAny)
            {
                bool escalated = hasOldTone && currentTone > maxOldTone;
                DateTimeOffset nextUntil = Until(warning, maxOldUntil, now);
                record[key] = nextUntil;
                if (tones is not null) tones[key] = currentTone;
                mutated = true;
                if (escalated) return WarningSeen.New;
                return nextUntil > maxOldUntil ? WarningSeen.Extended : WarningSeen.Known;
            }
        }

        if (known is not null && FromNws(warning) && tones is not null
            && tones.TryGetValue(key, out var prevTone) && currentTone > prevTone)
        {
            DateTimeOffset nextUntil = Until(warning, known, now);
            record[key] = nextUntil;
            tones[key] = currentTone;
            mutated = true;
            return WarningSeen.New;
        }

        DateTimeOffset until = Until(warning, known, now);
        var seen = See(record, key, until, now);
        if (seen != WarningSeen.Known) mutated = true;
        if (tones is not null && (!tones.TryGetValue(key, out var storedTone) || storedTone != currentTone))
        {
            tones[key] = currentTone;
            mutated = true;
        }
        return seen;
    }
}
