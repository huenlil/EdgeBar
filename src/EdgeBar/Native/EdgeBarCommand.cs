using System.IO;
using System.Runtime.InteropServices;
using EdgeBar.Core;
using Microsoft.Win32;

namespace EdgeBar.Native;

internal static class EdgeBarCommand
{
    private const string UserKey = "Environment", MachineKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment", Value = "Path";

    public static string Folder => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    public static string File => Path.Combine(AppContext.BaseDirectory, "edgebar-cli.exe");
    public static bool Installed => System.IO.File.Exists(File);
    public static string HookFile => EdgeBar.Core.Agents.HookCli.Choose(File, Environment.GetEnvironmentVariable(EdgeBar.Core.Agents.HookCli.Variable), System.IO.File.Exists);

    public static bool OnPath()
    {
        try { return CommandPath.Contains(Read(Registry.CurrentUser, UserKey), Folder) || CommandPath.Contains(Read(Registry.LocalMachine, MachineKey), Folder); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    public static bool HasUserPathEntries()
    {
        try { return CommandPath.ContainsAnyAppFolder(Read(Registry.CurrentUser, UserKey), Folder, fileExists: System.IO.File.Exists); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    public static string? AddForUser()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UserKey, writable: true);
            string? current = key.GetValue(Value, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            string changed = CommandPath.With(current, Folder);
            if (changed != (current ?? "")) key.SetValue(Value, changed, RegistryValueKind.ExpandString);
            if (!CommandPath.Contains(key.GetValue(Value, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string, Folder)) return Loc.S("edgebarcommand.path_did_not_keep_the_entry");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return ex.Message; }
        SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "Environment", 0x0002, 3000, out _);
        return null;
    }

    public static string? RemoveForUser(bool allAppFolders = true)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UserKey, writable: true);
            if (key is null) return null;
            string? current = key.GetValue(Value, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            if (string.IsNullOrEmpty(current)) return null;
            string changed = allAppFolders
                ? CommandPath.WithoutAppFolders(current, Folder, fileExists: System.IO.File.Exists)
                : CommandPath.Without(current, Folder);
            if (string.Equals(changed, current, StringComparison.Ordinal)) return null;
            if (changed.Length == 0) key.DeleteValue(Value, throwOnMissingValue: false);
            else key.SetValue(Value, changed, RegistryValueKind.ExpandString);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return ex.Message; }
        SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "Environment", 0x0002, 3000, out _);
        return null;
    }

    private static string? Read(RegistryKey root, string name)
    {
        using var key = root.OpenSubKey(name);
        return key?.GetValue(Value, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
