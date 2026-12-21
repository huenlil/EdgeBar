using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal sealed record CleanupStatus(
    bool HasUserPath,
    bool HasStartup,
    bool HasSensorService,
    bool HasFrameGroup,
    bool HasDataFolder)
{
    public bool HasAnySystemTrace => HasUserPath || HasStartup || HasSensorService || HasFrameGroup;
}

internal sealed record CleanupReport(List<string> Cleaned, List<string> Warnings, bool ElevatedSkipped);

internal static class SystemCleanup
{
    internal const string ElevatedSwitch = "--clean-elevated";
    internal const string CleanTracesSwitch = "--clean-traces";
    internal const string CleanUninstallSwitch = "--clean-uninstall";

    public static CleanupStatus Inspect()
    {
        bool hasPath = EdgeBarCommand.HasUserPathEntries();
        bool hasStartup = false;
        try
        {
            hasStartup = StartupRegistration.IsEnabled();
        }
        catch { }

        bool hasSensor = SensorSetup.ServiceInstalled;
        bool hasFrameGroup = FramePermission.IsUserInGroup();
        bool hasData = Directory.Exists(DataHome.Default);

        return new(hasPath, hasStartup, hasSensor, hasFrameGroup, hasData);
    }

    public static int RunElevatedCleanup(string[] args)
    {
        int code = 0;
        try
        {
            int sensorCode = SensorSetup.RunElevated(["remove"]);
            if (sensorCode != 0) code = sensorCode;
        }
        catch { code = 1; }

        if (args is [var sid] && sid.Length > 0)
        {
            int groupCode = FramePermission.RunElevatedRemove(sid);
            if (groupCode != 0 && code == 0) code = groupCode;
        }
        return code;
    }

    public static async Task<CleanupReport> CleanAsync(bool includeUserData, bool includeElevated = true)
    {
        var cleaned = new List<string>();
        var warnings = new List<string>();
        bool elevatedSkipped = false;

        if (EdgeBarCommand.HasUserPathEntries())
        {
            string? err = EdgeBarCommand.RemoveForUser(allAppFolders: true);
            if (err is null) cleaned.Add(Loc.S("systemcleanup.user_path_entries"));
            else warnings.Add(Loc.S("systemcleanup.path_cleanup_failed", err));
        }

        try
        {
            if (StartupRegistration.IsEnabled())
            {
                StartupRegistration.SetEnabled(false);
                cleaned.Add(Loc.S("systemcleanup.startup_registry_entries"));
            }
        }
        catch (Exception ex)
        {
            warnings.Add(Loc.S("systemcleanup.startup_cleanup_failed", ex.Message));
        }

        try
        {
            NoticeBannerRegistry.RestoreAll(DataHome.Default);
            cleaned.Add(Loc.S("systemcleanup.windows_notification_banner_settings"));
        }
        catch (Exception ex)
        {
            warnings.Add(Loc.S("systemcleanup.banner_restore_failed", ex.Message));
        }

        bool needService = SensorSetup.ServiceInstalled;
        bool needGroup = FramePermission.IsUserInGroup();
        if (includeElevated && (needService || needGroup))
        {
            string? userSid = null;
            if (needGroup)
            {
                try { using var id = WindowsIdentity.GetCurrent(); userSid = id.User?.Value; }
                catch { }
            }

            if (Environment.ProcessPath is { Length: > 0 } exe && File.Exists(exe))
            {
                try
                {
                    var info = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
                    info.ArgumentList.Add(ElevatedSwitch);
                    if (userSid is { Length: > 0 }) info.ArgumentList.Add(userSid);
                    using var proc = Process.Start(info);
                    if (proc is not null)
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                        await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                        if (proc.ExitCode == 0)
                        {
                            if (needService) cleaned.Add(Loc.S("systemcleanup.sensor_services"));
                            if (needGroup) cleaned.Add(Loc.S("systemcleanup.performance_log_users_group_membership"));
                        }
                        else
                        {
                            warnings.Add(Loc.S("systemcleanup.elevated_cleanup_exited_with_code", proc.ExitCode));
                        }
                    }
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    elevatedSkipped = true;
                    warnings.Add(Loc.S("systemcleanup.administrator_prompt_cancelled_sensor_se"));
                }
                catch (Exception ex)
                {
                    warnings.Add(Loc.S("systemcleanup.elevated_cleanup_failed", ex.Message));
                }
            }
        }

        if (includeUserData)
        {
            try { DataRemoval.DeleteMoved(DataHome.Default); }
            catch (Exception ex) { warnings.Add(Loc.S("systemcleanup.moved_data_cleanup_failed", ex.Message)); }

            CleanTempLeftovers();
            cleaned.Add(Loc.S("systemcleanup.temporary_files_temp"));
        }

        return new(cleaned, warnings, elevatedSkipped);
    }

    public static void DeleteDefaultDataNow()
    {
        DeleteFolderSafe(DataHome.Default, DataHome.FolderName);
    }

    public static void ScheduleSelfDataDelete()
    {
        string folder = Path.GetFullPath(DataHome.Default);
        if (!IsSafeAppDataFolder(folder, DataHome.FolderName)) return;
        try
        {
            string args = $"/c ping -n 2 127.0.0.1 >nul & rmdir /s /q \"{folder}\"";
            Process.Start(new ProcessStartInfo("cmd.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch { }
    }

    private static bool IsSafeAppDataFolder(string folder, string expectedLeaf)
    {
        try
        {
            string full = Path.GetFullPath(folder);
            string localApp = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            string leaf = Path.GetFileName(Path.TrimEndingDirectorySeparator(full));
            if (!string.Equals(leaf, expectedLeaf, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(full)), Path.TrimEndingDirectorySeparator(localApp), StringComparison.OrdinalIgnoreCase))
                return false;
            if (Directory.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }
        catch { return false; }
    }

    private static void DeleteFolderSafe(string folder, string expectedLeaf)
    {
        if (!Directory.Exists(folder) || !IsSafeAppDataFolder(folder, expectedLeaf)) return;
        for (int i = 0; i < 5 && Directory.Exists(folder); i++)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(150); }
        }
    }

    private static void CleanTempLeftovers()
    {
        try
        {
            string temp = Path.GetTempPath();
            foreach (string entry in Directory.EnumerateFileSystemEntries(temp, "EdgeBar*"))
            {
                try
                {
                    var attrs = File.GetAttributes(entry);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                    if ((attrs & FileAttributes.Directory) != 0) Directory.Delete(entry, recursive: true);
                    else File.Delete(entry);
                }
                catch { }
            }
        }
        catch { }
    }
}
