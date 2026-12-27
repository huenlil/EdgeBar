using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgeBar.Core;
using EdgeBar.Core.Agents;
using EdgeBar.Core.Notices;
using EdgeBar.Native;

namespace EdgeBar;

public partial class App
{
    internal IReadOnlyDictionary<Guid, string> ReadKeys()
    {
        var keys = new Dictionary<Guid, string>();
        foreach (var app in ConfigBackup.KeyedRows(Settings))
            if (ReadKey(app.InstanceId) is { Length: > 0 } key) keys[app.InstanceId] = key;
        return keys;
    }

    private string? ReadKey(Guid id)
    {
        try { return Secrets.Read(id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException or FormatException) { return null; }
    }

    internal string SoundFolder => Path.Combine(Store.DirectoryPath, NoticeSounds.Folder);

    internal BackupContent ExportContent(bool themes, bool sounds, bool prices, bool keys, bool beforeImport = false)
    {
        FinishWriting();
        Profiles.Keep(Settings);
        var manifest = new BackupManifest { Version = ApplicationVersion.Current, Exported = DateTimeOffset.Now, Computer = Environment.MachineName, BeforeImport = beforeImport };
        byte[]? secrets = null;
        if (beforeImport)
        {
            var file = Path.Combine(Store.DirectoryPath, "secrets.dat");
            try { if (File.Exists(file)) secrets = File.ReadAllBytes(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new BackupContent(manifest, ConfigBackup.SettingsText(Settings),
            themes ? ConfigBackup.ReadThemes(PanelTheme.Folder) : new Dictionary<string, byte[]>(),
            prices ? Prices.ManualModels : null, keys ? ReadKeys() : null, secrets)
            { Sounds = sounds ? ConfigBackup.ReadSounds(SoundFolder, Settings) : new Dictionary<string, byte[]>() };
    }

    internal static void WritePackage(string path, BackupContent content)
    {
        var temporary = path + ".tmp";
        using (var stream = File.Create(temporary)) ConfigBackup.Write(stream, content);
        File.Move(temporary, path, true);
    }

    internal static BackupPackage OpenPackage(string path)
    {
        BackupPackage package;
        using (var stream = File.OpenRead(path)) package = ConfigBackup.Read(stream, ApplicationVersion.Parse(ApplicationVersion.Current));
        if (package.ProtectedSecrets is not { Length: > 0 } file || package.Keys.Count > 0) return package;
        var keys = new Dictionary<Guid, string>();
        try
        {
            foreach (var (id, encrypted) in JsonSerializer.Deserialize<Dictionary<Guid, string>>(file) ?? [])
            {
                if (!Keyed(package.Settings, id)) continue;
                try
                {
                    var plain = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser);
                    try { keys[id] = Encoding.UTF8.GetString(plain); }
                    finally { CryptographicOperations.ZeroMemory(plain); }
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException) { }
            }
        }
        catch (JsonException) { }
        return package.WithKeys(keys);
    }

    private static bool Keyed(AppSettings settings, Guid id) => settings.Entry(id) is not null || settings.MailAccounts.Any(account => account.Id == id);

    internal sealed record ImportOutcome(string BackupPath, IReadOnlyList<ImportNote> Notes);

    internal ImportOutcome Import(BackupPackage package, IReadOnlyDictionary<string, BackupDisplay?> map)
    {
        var folder = ConfigBackup.BackupFolder(DataHome.Folder(DataPart.Backups));
        Directory.CreateDirectory(folder);
        var backup = Path.Combine(folder, ConfigBackup.BackupName(DateTime.Now));
        WritePackage(backup, ExportContent(themes: true, sounds: true, prices: true, keys: false, beforeImport: true));
        ConfigBackup.PruneBackups(folder);

        var prepared = ConfigBackup.Prepare(package, Settings, map, here => ReadKey(here.InstanceId) is { Length: > 0 });
        var notes = new List<ImportNote>();
        if (package.Themes.Count > 0)
        {
            try { ConfigBackup.WriteThemes(PanelTheme.Folder, package.Themes); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notes.Add(ConfigBackup.ThemesNotWritten); }
        }
        if (package.Sounds.Count > 0)
        {
            try { ConfigBackup.WriteSounds(SoundFolder, package.Sounds); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        if (package.Prices.Count > 0 && Prices.MergeManual(package.Prices) < 0)
            notes.Add(ConfigBackup.PricesNotWritten);
        try { if (prepared.LaunchAtStartup != StartupRegistration.IsEnabled()) StartupRegistration.SetEnabled(prepared.LaunchAtStartup); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        try { prepared.LaunchAtStartup = StartupRegistration.IsEnabled(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }

        foreach (var account in prepared.MailAccounts)
            if (package.Keys.TryGetValue(account.Id, out var code))
            {
                try { Secrets.Write(account.Id, code); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException) { }
            }
        UpdateSettings(prepared);
        foreach (var (id, key) in package.Keys)
            if (Settings.Entry(id) is not null)
            {
                try { Secrets.Write(id, key); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException) { }
            }
        if (package.Themes.Count > 0) ApplyPanelTheme(reload: true);
        FlushSettings();
        notes.AddRange(ImportNotes(package, prepared, map));
        return new(backup, notes);
    }

    internal static IReadOnlyList<string> AgentsToTurnOn(AppSettings imported)
    {
        var paths = AgentPaths.Current();
        return [.. imported.AgentHarnessesSeen.Select(AgentHarnesses.Find).OfType<AgentHarness>()
            .Where(harness => AgentHookFiles.State(harness, paths, EdgeBarCommand.HookFile) is not (HookState.Installed or HookState.Outdated))
            .Select(harness => harness.Name).Distinct()];
    }

    private List<ImportNote> ImportNotes(BackupPackage package, AppSettings prepared, IReadOnlyDictionary<string, BackupDisplay?> map)
    {
        var here = Native.Displays.Current().Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unmatched = ConfigBackup.DisplaysToMatch(package.Settings, here).Where(d => !map.TryGetValue(d.Id, out var to) || to is null)
            .Select(d => d.Name.Length > 0 ? d.Name : Loc.S("common.display")).ToList();
        var absent = new List<string>();
        if (Devices is { Settled: true, Demand: DeviceDemand.Watch } devices)
        {
            var connected = devices.All.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
            absent = prepared.DeviceChoices.Where(c => !connected.Contains(c.Key)).Select(c => string.IsNullOrWhiteSpace(c.Label) ? c.Name : c.Label!).Where(n => n.Length > 0).Distinct().ToList();
        }
        var signIns = new List<string>();
        if (prepared.Apps.Any(a => a.Enabled && a.QuotaSource == ProviderId.Muse && !Muse.SignedIn(Guid.Empty)))
            signIns.Add(AppPresets.Name(ProviderId.Muse));
        var keys = ConfigBackup.KeysToEnter(package, prepared).Select(a => prepared.Entry(a.InstanceId)?.Name ?? a.Name).Distinct().ToList();
        var sync = new List<string>();
        var mailboxes = Settings.MailAccounts.Where(account => account.Enabled && ReadKey(account.Id) is not { Length: > 0 }).Select(account => account.Address).Distinct().ToList();
        return ConfigBackup.Notes(unmatched, absent, signIns, keys, mailboxes, sync, AgentsToTurnOn(package.Settings),
            ConfigBackup.SoundsMissing(SoundFolder, prepared));
    }
}
