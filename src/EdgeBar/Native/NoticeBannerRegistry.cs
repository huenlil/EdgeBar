using System.IO;
using System.Runtime.InteropServices;
using EdgeBar.Core.Notices;
using Microsoft.Win32;

namespace EdgeBar.Native;

internal sealed class NoticeBannerRegistry : IBannerRegistry
{
    private const string ShowBanner = "ShowBanner", Enabled = "Enabled";
    private const int MostKeys = 2000;

    private static string Path(string appId) => NoticeBanners.Usable(appId) ? NoticeBanners.SettingsKey + "\\" + appId : throw new ArgumentException("Unusable application id.", nameof(appId));

    public BannerReading Read(string appId)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Path(appId));
            if (key is null) return new(false, null, null);
            return new(true, Dword(key, ShowBanner), Dword(key, Enabled), Other(key));
        }
        catch (ArgumentException) { throw new IOException("Unusable application id."); }
    }

    private static int? Dword(RegistryKey key, string name) => key.GetValue(name) is int value && key.GetValueKind(name) == RegistryValueKind.DWord ? value : null;

    private static BannerValue? Other(RegistryKey key)
    {
        if (key.GetValue(ShowBanner, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not { } value) return null;
        var kind = key.GetValueKind(ShowBanner);
        return kind switch
        {
            RegistryValueKind.DWord => null,
            RegistryValueKind.String or RegistryValueKind.ExpandString => new(kind.ToString(), (string)value),
            RegistryValueKind.MultiString => new(kind.ToString(), string.Join('\n', (string[])value)),
            RegistryValueKind.QWord => new(kind.ToString(), ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            RegistryValueKind.Binary => new(kind.ToString(), Convert.ToBase64String((byte[])value)),
            _ => new(RegistryValueKind.Binary.ToString(), Convert.ToBase64String(value as byte[] ?? []))
        };
    }

    public void WriteValue(string appId, BannerValue value)
    {
        try
        {
            if (!Enum.TryParse<RegistryValueKind>(value.Kind, out var kind)) throw new IOException("Unknown value kind.");
            object data = kind switch
            {
                RegistryValueKind.String or RegistryValueKind.ExpandString => value.Data,
                RegistryValueKind.MultiString => value.Data.Split('\n'),
                RegistryValueKind.QWord => long.Parse(value.Data, System.Globalization.CultureInfo.InvariantCulture),
                RegistryValueKind.Binary => Convert.FromBase64String(value.Data),
                _ => throw new IOException("Unknown value kind.")
            };
            using var key = Registry.CurrentUser.CreateSubKey(Path(appId), writable: true);
            key.SetValue(ShowBanner, data, kind);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException) { throw new IOException("The earlier value cannot be written back.", ex); }
    }

    public void Write(string appId, int? showBanner)
    {
        try
        {
            if (showBanner is { } value)
            {
                using var key = Registry.CurrentUser.CreateSubKey(Path(appId), writable: true);
                key.SetValue(ShowBanner, value, RegistryValueKind.DWord);
            }
            else
            {
                using var key = Registry.CurrentUser.OpenSubKey(Path(appId), writable: true);
                key?.DeleteValue(ShowBanner, throwOnMissingValue: false);
            }
        }
        catch (ArgumentException) { throw new IOException("Unusable application id."); }
    }

    public void DeleteKeyIfEmpty(string appId)
    {
        try
        {
            string path = Path(appId);
            using (var key = Registry.CurrentUser.OpenSubKey(path))
                if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0) return;
            Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
    }

    public static List<string> StartMenu()
    {
        var found = new List<string>();
        var thread = new Thread(() =>
        {
            try
            {
                if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return;
                dynamic shell = Activator.CreateInstance(type)!;
                try
                {
                    dynamic? folder = shell.NameSpace("shell:AppsFolder");
                    if (folder is null) return;
                    foreach (dynamic item in folder.Items())
                    {
                        if (item.Path is not string id || id.Length == 0) continue;
                        lock (found) { if (found.Count >= MostKeys) break; found.Add(id); }
                    }
                }
                finally { Marshal.FinalReleaseComObject(shell); }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidOperationException) { }
        }) { IsBackground = true, Name = "EdgeBar Start menu apps" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(10));
        lock (found) return [.. found];
    }

    public static string LedgerPath(string dataFolder) => System.IO.Path.Combine(dataFolder, BannerLedger.FileName);

    public static bool RestoreAll(string dataFolder)
    {
        string path = LedgerPath(dataFolder);
        if (BannerLedger.Load(path) is not { } ledger) return false;
        NoticeBanners.Reconcile(new HashSet<string>(), switchOn: false, ledger, new NoticeBannerRegistry(), () => ledger.Save(path));
        return ledger.Records.Count == 0;
    }
}
