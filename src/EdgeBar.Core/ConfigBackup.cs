using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgeBar.Core.Notices;

namespace EdgeBar.Core;

public static class ConfigBackup
{
    public const string Extension = ".edgebarbackup";
    public const int Format = 1;
    private const string ManifestEntry = "manifest.json", SettingsEntry = "settings.json", PricesEntry = "prices.json", KeysEntry = "keys.json",
        ProtectedEntry = "secrets.dat", ThemesFolder = "themes/", SoundsFolder = "sounds/";
    private const long MaximumEntryBytes = 16L << 20, MaximumSoundBytes = 128L << 20, MaximumTotalBytes = (64L << 20) + MaximumSoundBytes;
    public const int MaximumThemeBytes = 256 * 1024;
    private const int MaximumEntries = 2000;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string SettingsText(AppSettings settings, string? version = null)
        => new SettingsStore(Path.GetTempPath(), version).Serialize(settings.Copy());

    public static void Write(Stream stream, BackupContent content)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
        void Add(string name, byte[] bytes)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var target = entry.Open();
            target.Write(bytes);
        }
        void Text(string name, string text) => Add(name, Encoding.UTF8.GetBytes(text));
        Text(ManifestEntry, JsonSerializer.Serialize(content.Manifest, Indented));
        Text(SettingsEntry, content.Settings);
        foreach (var (path, bytes) in content.Themes.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)) Add(ThemesFolder + path, bytes);
        foreach (var (path, bytes) in content.Sounds.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)) Add(SoundsFolder + path, bytes);
        if (content.Prices is { Count: > 0 } prices) Text(PricesEntry, JsonSerializer.Serialize(prices, Indented));
        if (content.Keys is { Count: > 0 } keys) Text(KeysEntry, JsonSerializer.Serialize(keys.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value), Indented));
        if (content.ProtectedSecrets is { Length: > 0 } secrets) Add(ProtectedEntry, secrets);
    }

    public static BackupPackage Read(Stream stream, Version running)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, Encoding.UTF8);
            if (zip.Entries.Count > MaximumEntries) throw Damaged();
            long total = 0;
            byte[] Bytes(ZipArchiveEntry entry, long limit)
            {
                if (entry.Length > limit || total + entry.Length > MaximumTotalBytes) throw Damaged();
                using var source = entry.Open();
                using var copy = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    if (copy.Length + read > limit || (total += read) > MaximumTotalBytes) throw Damaged();
                    copy.Write(buffer, 0, read);
                }
                return copy.ToArray();
            }
            string? Text(string name) => zip.GetEntry(name) is { } entry ? Encoding.UTF8.GetString(Bytes(entry, MaximumEntryBytes)) : null;

            var manifest = JsonSerializer.Deserialize<BackupManifest>(Text(ManifestEntry) ?? throw Damaged()) ?? throw Damaged();
            if (manifest.Format < 1) throw Damaged();
            var made = ApplicationVersion.Parse(manifest.Version);
            if (manifest.Format > Format || made > running) throw new BackupException(BackupProblem.Newer, manifest.Version);
            var root = SettingsMigrations.Parse(Text(SettingsEntry) ?? throw Damaged());
            root.Remove("Snapshots");
            var savedVersion = SettingsMigrations.VersionOf(root);
            if (savedVersion > running) throw new BackupException(BackupProblem.Newer, savedVersion.ToString(3));
            var settings = SettingsMigrations.Read(root, running, out _);

            var themes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (!name.StartsWith(ThemesFolder, StringComparison.OrdinalIgnoreCase) || name.EndsWith('/')) continue;
                if (ThemePath(name[ThemesFolder.Length..]) is { } path && entry.Length <= MaximumThemeBytes) themes[path] = Bytes(entry, MaximumThemeBytes);
            }
            var sounds = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long soundBytes = 0;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (!name.StartsWith(SoundsFolder, StringComparison.OrdinalIgnoreCase) || name.EndsWith('/')) continue;
                if (SoundPath(name[SoundsFolder.Length..]) is not { } path || entry.Length > NoticeSounds.MaxFileBytes || soundBytes + entry.Length > MaximumSoundBytes) continue;
                var bytes = Bytes(entry, NoticeSounds.MaxFileBytes);
                if ((soundBytes += bytes.Length) <= MaximumSoundBytes) sounds[path] = bytes;
            }
            var prices = Text(PricesEntry) is { } priceText ? JsonSerializer.Deserialize<List<ModelPrice>>(priceText) ?? [] : [];
            var keys = new Dictionary<Guid, string>();
            if (Text(KeysEntry) is { } keyText)
                foreach (var (id, key) in JsonSerializer.Deserialize<Dictionary<string, string>>(keyText) ?? [])
                    if (Guid.TryParse(id, out var guid) && !string.IsNullOrEmpty(key)) keys[guid] = key;
            var secrets = zip.GetEntry(ProtectedEntry) is { } protectedEntry ? Bytes(protectedEntry, MaximumEntryBytes) : null;
            return new BackupPackage(manifest, settings, themes, prices, keys, secrets) { Sounds = sounds };
        }
        catch (Exception ex) when (ex is not BackupException and not OutOfMemoryException)
        { throw Damaged(); }
    }

    private static BackupException Damaged() => new(BackupProblem.NotBackup, null);

    public static string? ThemePath(string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        static bool Plain(string part) => part.Length is > 0 and <= 120 && part != "." && part != ".." && part.Trim() == part && !part.EndsWith('.')
            && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && part.IndexOfAny(['/', '\\', ':']) < 0;
        if (parts.Length == 1 && Plain(parts[0]) && parts[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return parts[0];
        if (parts.Length == 2 && Plain(parts[0]) && parts[1].Equals("theme.json", StringComparison.OrdinalIgnoreCase)) return parts[0] + "/theme.json";
        return null;
    }

    public static Dictionary<string, byte[]> ReadThemes(string folder)
    {
        var themes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(folder)) return themes;
            var files = Directory.EnumerateFiles(folder, "*.json").Select(Path.GetFileName)
                .Concat(Directory.EnumerateDirectories(folder).Where(dir => File.Exists(Path.Combine(dir, "theme.json"))).Select(dir => Path.GetFileName(dir) + "/theme.json"));
            foreach (var file in files)
            {
                if (file is null || ThemePath(file) is not { } path) continue;
                var full = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
                if (new FileInfo(full).Length <= MaximumThemeBytes) themes[path] = File.ReadAllBytes(full);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return themes;
    }

    public static void WriteThemes(string folder, IReadOnlyDictionary<string, byte[]> themes)
    {
        foreach (var (path, bytes) in themes)
        {
            if (ThemePath(path) is not { } safe) continue;
            var full = Path.Combine(folder, safe.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var temporary = full + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, full, true);
        }
    }

    public static string? SoundPath(string path)
        => NoticeSounds.Imported(NoticeSounds.FilePrefix + path.Replace('\\', '/')) is { } file ? NoticeSounds.Group(file.Kind) + "/" + file.Name : null;

    public static IReadOnlyList<string> SoundFiles(AppSettings settings)
    {
        var found = new List<string>();
        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject item:
                    foreach (var (name, value) in item)
                    {
                        if (name == nameof(NoticeStyle.Sound) && value is System.Text.Json.Nodes.JsonValue text && text.TryGetValue(out string? sound)
                            && sound.StartsWith(NoticeSounds.FilePrefix, StringComparison.Ordinal) && SoundPath(sound[NoticeSounds.FilePrefix.Length..]) is { } path)
                            found.Add(path);
                        else Walk(value);
                    }
                    break;
                case JsonArray list:
                    foreach (var value in list) Walk(value);
                    break;
            }
        }
        Walk(JsonSerializer.SerializeToNode(settings));
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<string> SoundsToExport(string folder, AppSettings settings)
    {
        var paths = new List<string>();
        long total = 0;
        foreach (var path in SoundFiles(settings))
        {
            try
            {
                var file = new FileInfo(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
                if (!file.Exists || file.Length > NoticeSounds.MaxFileBytes || total + file.Length > MaximumSoundBytes) continue;
                paths.Add(path);
                total += file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return paths;
    }

    public static Dictionary<string, byte[]> ReadSounds(string folder, AppSettings settings)
    {
        var sounds = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in SoundsToExport(folder, settings))
        {
            try
            {
                var bytes = File.ReadAllBytes(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
                if (bytes.Length <= NoticeSounds.MaxFileBytes) sounds[path] = bytes;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return sounds;
    }

    public static void WriteSounds(string folder, IReadOnlyDictionary<string, byte[]> sounds)
    {
        foreach (var (path, bytes) in sounds)
        {
            if (SoundPath(path) is not { } safe) continue;
            var full = Path.Combine(folder, safe.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var temporary = full + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, full, true);
        }
    }

    public static IReadOnlyList<string> SoundsMissing(string folder, AppSettings settings)
        => [.. SoundFiles(settings).Where(path => !File.Exists(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar))))
            .Select(path => path[(path.IndexOf('/') + 1)..]).Distinct(StringComparer.OrdinalIgnoreCase)];

    public static IEnumerable<AppEntry> KeyedRows(AppSettings settings) => settings.Apps.Where(app => app.SecretRevision != Guid.Empty);

    public static IReadOnlyList<BackupDisplay> DisplaysToMatch(AppSettings imported, IEnumerable<string> here)
    {
        var known = new HashSet<string>(here, StringComparer.OrdinalIgnoreCase);
        var named = (imported.Display == DisplayPlacement.Chosen ? imported.DisplayMonitors.Select(d => new BackupDisplay(d.Id, d.Name)) : [])
            .Concat(imported.ProfileRules.SelectMany(rule => rule.Displays).Select(d => new BackupDisplay(d.Id, d.Name)));
        return named.Where(d => d.Id.Length > 0 && !known.Contains(d.Id)).DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<string?> GuessDisplays(IReadOnlyList<BackupDisplay> missing, IReadOnlyList<BackupDisplay> here, IEnumerable<string> namedInFile)
    {
        var taken = new HashSet<string>(namedInFile, StringComparer.OrdinalIgnoreCase);
        var guesses = new List<string?>();
        foreach (var old in missing)
        {
            var match = here.FirstOrDefault(d => !taken.Contains(d.Id) && old.Name.Length > 0 && string.Equals(d.Name, old.Name, StringComparison.OrdinalIgnoreCase));
            if (match is not null) taken.Add(match.Id);
            guesses.Add(match?.Id);
        }
        return guesses;
    }

    public static AppSettings Prepare(BackupPackage package, AppSettings current, IReadOnlyDictionary<string, BackupDisplay?> map, Func<AppEntry, bool> keptKey)
    {
        var settings = package.Settings.Copy();
        if (settings.ReturnProfile is { } back && Profiles.Find(settings, back) is not null) settings = Profiles.Switch(settings, back);
        settings.ReturnProfile = null;
        if (settings.ClickThroughByRule) settings.ClickThrough = settings.ClickThroughByRule = false;
        BackupDisplay? Target(string id) => map.TryGetValue(id, out var target) ? target : null;
        settings.DisplayMonitors = [.. settings.DisplayMonitors.Select(d => Target(d.Id) is { } to ? d with { Id = to.Id, Name = to.Name } : d)
            .DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase)];
        foreach (var rule in settings.ProfileRules)
        {
            foreach (var display in rule.Displays)
                if (Target(display.Id) is { } to) { display.Id = to.Id; display.Name = to.Name; }
            rule.Displays = [.. rule.Displays.DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase)];
        }
        var keys = package.Keys;
        foreach (var app in settings.Apps)
        {
            if (keys.ContainsKey(app.InstanceId)) { if (app.SecretRevision == Guid.Empty) app.SecretRevision = Guid.NewGuid(); continue; }
            var here = current.Entry(app.InstanceId);
            app.SecretRevision = here is not null && here.QuotaSource == app.QuotaSource && here.SecretRevision != Guid.Empty && keptKey(here) ? here.SecretRevision : Guid.Empty;
        }
        foreach (var account in settings.MailAccounts.Where(account => keys.ContainsKey(account.Id))) account.Secret = Guid.NewGuid();
        settings.AgentHarnessesFound = [.. current.AgentHarnessesFound];
        settings.AgentWslFound = [.. current.AgentWslFound];
        settings.AgentHarnessesSeen = [.. current.AgentHarnessesSeen];
        settings.NoticesPausedUntil = null;
        settings.Normalize();
        return settings;
    }

    public static IReadOnlyList<AppEntry> KeysToEnter(BackupPackage package, AppSettings prepared)
        => [.. package.Settings.Apps.Where(app => app.SecretRevision != Guid.Empty && prepared.Entry(app.InstanceId)?.SecretRevision == Guid.Empty)];

    public static List<ImportNote> Notes(IReadOnlyList<string> unmatchedDisplays, IReadOnlyList<string> absentDevices, IReadOnlyList<string> signIns,
        IReadOnlyList<string> keys, IReadOnlyList<string> mailboxes, IReadOnlyList<string> sync, IReadOnlyList<string> agents,
        IReadOnlyList<string> sounds)
    {
        var notes = new List<ImportNote>();
        if (unmatchedDisplays.Count > 0)
            notes.Add(new(Loc.S("configbackup.these_displays_were_given_no_counterpart"), unmatchedDisplays));
        if (absentDevices.Count > 0)
            notes.Add(new(Loc.S("configbackup.these_devices_are_not_connected_now"), absentDevices));
        if (signIns.Count > 0) notes.Add(new(Loc.S("configbackup.sign_in_again_in_quotas_and"), signIns));
        if (keys.Count > 0) notes.Add(new(Loc.S("configbackup.enter_the_api_key_again_in"), keys));
        if (mailboxes.Count > 0)
            notes.Add(new(Loc.S("configbackup.enter_the_code_again_or_sign"), mailboxes));
        if (sync.Count > 0) notes.Add(new(Loc.S("configbackup.connect_the_clipboard_sync_again_in"), sync));
        if (agents.Count > 0) notes.Add(new(Loc.S("configbackup.turn_these_tools_on_in_agents"), agents));
        if (sounds.Count > 0)
            notes.Add(new(Loc.S("configbackup.these_sound_files_were_not_imported"), sounds));
        return notes;
    }
    public static ImportNote ThemesNotWritten => new(Loc.S("configbackup.the_theme_files_could_not_be"), []);
    public static ImportNote PricesNotWritten => new(Loc.S("configbackup.the_model_prices_added_by_hand"), []);

    public static string FileName(DateTime day, bool keys) =>
        "EdgeBar-" + Loc.S("configbackup.settings") + "-" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        + (keys ? Loc.S("configbackup.with_keys") : "") + Extension;

    public const int KeptBackups = 5;
    public static string BackupFolder(string dataFolder) => Path.Combine(dataFolder, "backups");
    public static string BackupName(DateTime time) => "before-import-" + time.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + Extension;
    public static void PruneBackups(string folder)
    {
        try
        {
            foreach (var old in Directory.EnumerateFiles(folder, "before-import-*" + Extension).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(KeptBackups))
                File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

public sealed class BackupManifest
{
    public int Format { get; set; } = ConfigBackup.Format;
    public string Version { get; set; } = "";
    public DateTimeOffset Exported { get; set; }
    public string Computer { get; set; } = "";
    public bool BeforeImport { get; set; }
}

public sealed record BackupContent(BackupManifest Manifest, string Settings, IReadOnlyDictionary<string, byte[]> Themes,
    IReadOnlyList<ModelPrice>? Prices, IReadOnlyDictionary<Guid, string>? Keys, byte[]? ProtectedSecrets = null)
{
    public IReadOnlyDictionary<string, byte[]> Sounds { get; init; } = new Dictionary<string, byte[]>();
}

public sealed record BackupPackage(BackupManifest Manifest, AppSettings Settings, IReadOnlyDictionary<string, byte[]> Themes,
    IReadOnlyList<ModelPrice> Prices, IReadOnlyDictionary<Guid, string> Keys, byte[]? ProtectedSecrets)
{
    public IReadOnlyDictionary<string, byte[]> Sounds { get; init; } = new Dictionary<string, byte[]>();

    public BackupPackage WithKeys(IReadOnlyDictionary<Guid, string> keys) => this with { Keys = keys };
}

public sealed record BackupDisplay(string Id, string Name);

public sealed record ImportNote(string Text, IReadOnlyList<string> Names);

public enum BackupProblem { NotBackup, Newer }
public sealed class BackupException(BackupProblem problem, string? version) : Exception(problem.ToString())
{
    public BackupProblem Problem { get; } = problem;
    public string? Version { get; } = version;
}
