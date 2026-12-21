using System.Text.Json;

namespace EdgeBar.Core.Notices;

public readonly record struct BannerReading(bool KeyExists, int? ShowBanner, int? Enabled, BannerValue? Other = null)
{
    public bool NotificationsOff => Enabled == 0;
    public bool BannerOff => ShowBanner == 0;
}

public sealed record BannerValue(string Kind, string Data);

public interface IBannerRegistry
{
    BannerReading Read(string appId);
    void Write(string appId, int? showBanner);
    void WriteValue(string appId, BannerValue value);
    void DeleteKeyIfEmpty(string appId);
}

public sealed class BannerRecord
{
    public string AppId { get; set; } = "";
    public int? Previous { get; set; }
    public BannerValue? PreviousValue { get; set; }
    public bool CreatedKey { get; set; }
    public bool Pending { get; set; }

    internal bool Unchanged(BannerReading reading) => !reading.BannerOff && reading.ShowBanner == Previous && Equals(reading.Other, PreviousValue);
}

public enum BannerState
{
    None,
    TurnedOff,
    AlreadyOff,
    NotificationsOff,
    Released,
    Failed
}

public sealed class BannerLedger
{
    public const string FileName = "notice-banners.json", BackupSuffix = ".bak";
    public const int MaxRecords = 2000;
    public List<BannerRecord> Records { get; set; } = [];
    public List<string> Released { get; set; } = [];

    public BannerRecord? Find(string appId) => Records.FirstOrDefault(record => string.Equals(record.AppId, appId, StringComparison.OrdinalIgnoreCase));
    public bool IsReleased(string appId) => Released.Contains(appId, StringComparer.OrdinalIgnoreCase);

    public static BannerLedger? Load(string path)
    {
        if (!File.Exists(path) && !File.Exists(path + BackupSuffix)) return new BannerLedger();
        return Read(path) ?? Read(path + BackupSuffix);
    }

    private static BannerLedger? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var ledger = JsonSerializer.Deserialize<BannerLedger>(File.ReadAllText(path));
            if (ledger is null) return null;
            ledger.Records = (ledger.Records ?? []).Where(record => record is not null && NoticeBanners.Usable(record.AppId)
                    && (record.PreviousValue is null ? record.Previous is not 0 :record.Previous is null && record.PreviousValue.Kind.Length > 0 && record.PreviousValue.Data is not null))
                .DistinctBy(record => record.AppId, StringComparer.OrdinalIgnoreCase).Take(MaxRecords).ToList();
            ledger.Released = (ledger.Released ?? []).Where(NoticeBanners.Usable).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxRecords).ToList();
            return ledger;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    public bool Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (Records.Count == 0 && Released.Count == 0) { File.Delete(path); File.Delete(path + BackupSuffix); return true; }
            var temporary = path + ".tmp";
            var bytes = JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { WriteIndented = true });
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(temporary, path, path + BackupSuffix, ignoreMetadataErrors: true);
            else File.Move(temporary, path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

public static class NoticeBanners
{
    public const string SettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

    public static bool Usable(string? appId)
    {
        if (string.IsNullOrEmpty(appId) || appId.Length > 256 || appId.Any(char.IsControl)) return false;
        int bang = appId.IndexOf('!');
        if (appId.IndexOfAny([':', '/']) is var odd and >= 0 && (bang < 0 || odd < bang)) return false;
        if (appId.StartsWith(WindowsNoticeApps.TrayPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        return appId.Split('\\').All(part => part.Length > 0 && part.Trim().Length > 0 && part is not "." and not "..");
    }

    public static bool? Shown(IBannerRegistry registry, string appId)
    {
        var reading = registry.Read(appId);
        return reading.NotificationsOff ? null : !reading.BannerOff;
    }

    public static bool SetShown(IBannerRegistry registry, string appId, bool shown)
    {
        if (!Usable(appId)) return false;
        try
        {
            var reading = registry.Read(appId);
            if (reading.NotificationsOff) return false;
            if (reading.BannerOff == !shown) return true;
            registry.Write(appId, shown ? null : 0);
            return registry.Read(appId).BannerOff == !shown;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    public static Dictionary<string, BannerState> Reconcile(IReadOnlySet<string> wanted, bool switchOn, BannerLedger ledger, IBannerRegistry registry, Func<bool> save)
    {
        var states = new Dictionary<string, BannerState>(StringComparer.OrdinalIgnoreCase);
        bool changed = !switchOn && ledger.Released.Count > 0;
        if (!switchOn) ledger.Released.Clear();
        void Release(string appId) { if (switchOn && !ledger.IsReleased(appId)) ledger.Released.Add(appId); }
        foreach (var record in ledger.Records.ToList())
        {
            try
            {
                var reading = registry.Read(record.AppId);
                bool keep = wanted.Contains(record.AppId) && !reading.NotificationsOff;
                if (record.Pending)
                {
                    if (reading.BannerOff || record.Unchanged(reading))
                    {
                        record.Pending = false; changed = true;
                        if (keep && !reading.BannerOff && !TurnOff(record, registry)) { ledger.Records.Remove(record); states[record.AppId] = BannerState.Failed; continue; }
                        if (keep) { states[record.AppId] = BannerState.TurnedOff; continue; }
                        if (reading.BannerOff) Restore(record, registry);
                        else if (record.CreatedKey && record.Previous is null && record.PreviousValue is null) registry.DeleteKeyIfEmpty(record.AppId);
                        ledger.Records.Remove(record);
                        states[record.AppId] = reading.NotificationsOff ? BannerState.NotificationsOff : BannerState.None;
                        continue;
                    }
                }
                if (keep)
                {
                    if (reading.BannerOff) { states[record.AppId] = BannerState.TurnedOff; continue; }
                    ledger.Records.Remove(record); changed = true;
                    Release(record.AppId);
                    states[record.AppId] = BannerState.Released;
                    continue;
                }
                if (reading.BannerOff) Restore(record, registry);
                ledger.Records.Remove(record); changed = true;
                if (!reading.BannerOff && !reading.NotificationsOff) Release(record.AppId);
                states[record.AppId] = reading.NotificationsOff ? BannerState.NotificationsOff : BannerState.None;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { states[record.AppId] = BannerState.Failed; }
        }
        var fresh = new List<BannerRecord>();
        foreach (var appId in wanted)
        {
            if (states.ContainsKey(appId) || ledger.Find(appId) is not null || !Usable(appId)) continue;
            try
            {
                var reading = registry.Read(appId);
                if (reading.NotificationsOff) { states[appId] = BannerState.NotificationsOff; continue; }
                if (reading.BannerOff) { states[appId] = BannerState.AlreadyOff; continue; }
                if (ledger.Records.Count >= BannerLedger.MaxRecords) { states[appId] = BannerState.Failed; continue; }
                var record = new BannerRecord { AppId = appId, Previous = reading.ShowBanner, PreviousValue = reading.Other, CreatedKey = !reading.KeyExists, Pending = true };
                ledger.Records.Add(record); fresh.Add(record);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { states[appId] = BannerState.Failed; }
        }
        if (!changed && fresh.Count == 0) return states;
        if (!save())
        {
            foreach (var record in fresh) { ledger.Records.Remove(record); states[record.AppId] = BannerState.Failed; }
            return states;
        }
        if (fresh.Count == 0) return states;
        foreach (var record in fresh)
        {
            if (TurnOff(record, registry)) { record.Pending = false; states[record.AppId] = BannerState.TurnedOff; continue; }
            ledger.Records.Remove(record);
            states[record.AppId] = BannerState.Failed;
        }
        save();
        return states;
    }

    private static bool TurnOff(BannerRecord record, IBannerRegistry registry)
    {
        try
        {
            registry.Write(record.AppId, 0);
            return registry.Read(record.AppId).BannerOff;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static void Restore(BannerRecord record, IBannerRegistry registry)
    {
        if (record.PreviousValue is { } value) registry.WriteValue(record.AppId, value);
        else if (record.Previous != 0) registry.Write(record.AppId, record.Previous);
        if (record.CreatedKey && record.Previous is null && record.PreviousValue is null) registry.DeleteKeyIfEmpty(record.AppId);
    }
}
