using System.IO;
using Microsoft.Win32;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "EdgeBar";
    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key is not null && IsEnabled(key);
    }
    internal static bool IsEnabled(RegistryKey key) => key.GetValue(ValueName) is string value && value.Length > 0;
    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        SetEnabled(key, enabled, Environment.ProcessPath);
    }
    internal static void SetEnabled(RegistryKey key, bool enabled, string? executable)
    {
        if (!enabled) { key.DeleteValue(ValueName, false); return; }
        if (executable is null) throw new IOException(Loc.S("startupregistration.the_application_location_could_not_be"));
        if (!string.Equals(Path.GetFileNameWithoutExtension(executable), ValueName, StringComparison.OrdinalIgnoreCase))
            throw new IOException(Loc.S("startupregistration.start_the_app_from_edgebar_exe"));
        var command = '"' + executable + '"';
        if (command.Length > 260) throw new IOException(Loc.S("startupregistration.the_application_path_is_too_long"));
        key.SetValue(ValueName, command, RegistryValueKind.String);
    }
}
