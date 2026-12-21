namespace EdgeBar;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is [DataMover.Switch]) { Environment.ExitCode = DataMover.Run(); return; }
        if (Core.PortableUpdate.TryRun(args, out var exitCode)) { Environment.ExitCode = exitCode; return; }
        if (args is [Native.FramePermission.ElevatedSwitch, "remove", var removeUser]) { Environment.ExitCode = Native.FramePermission.RunElevatedRemove(removeUser); return; }
        if (args is [Native.FramePermission.ElevatedSwitch, var user]) { Environment.ExitCode = Native.FramePermission.RunElevated(user); return; }
        if (args is [Native.SensorSetup.ElevatedSwitch, .. var sensors]) { Environment.ExitCode = Native.SensorSetup.RunElevated(sensors); return; }
        if (args is [Native.SystemCleanup.ElevatedSwitch, .. var cleanArgs]) { Environment.ExitCode = Native.SystemCleanup.RunElevatedCleanup(cleanArgs); return; }
        if (args is [Native.SystemCleanup.CleanTracesSwitch]) { Native.SystemCleanup.CleanAsync(includeUserData: false).GetAwaiter().GetResult(); return; }
        if (args is [Native.SystemCleanup.CleanUninstallSwitch]) { Native.SystemCleanup.CleanAsync(includeUserData: true).GetAwaiter().GetResult(); Native.SystemCleanup.DeleteDefaultDataNow(); return; }
#if ENABLE_CLIPBOARD
        if (args is [Native.PasteHelper.Switch, var pastePipe, var pasteParent]) { Environment.ExitCode = Native.PasteHelper.Run(pastePipe, pasteParent); return; }
        if (args is [Native.DropHelper.Switch, var dropPipe, var dropParent]) { Environment.ExitCode = Native.DropHelper.Run(dropPipe, dropParent); return; }
#endif
        if (args is [Native.RenderAdapterProbe.Switch]) { Environment.ExitCode = Native.RenderAdapterProbe.Run(); return; }
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
