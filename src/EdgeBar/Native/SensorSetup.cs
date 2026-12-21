using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using EdgeBar.Core;
using Microsoft.Win32;

namespace EdgeBar.Native;

internal static class SensorSetup
{
    internal const string ElevatedSwitch = "--sensor-service";
    public const string ServiceName = "EdgeBarSensors", ExeName = "EdgeBar.Sensors.exe";
    private const string ModulesUrl = "https://github.com/namazso/PawnIO.Modules/releases/download/0.2.11/release_0_2_11.zip";
    private const string ModulesSha256 = "43608cb89bc84247fef1368a139013f7d043e17db6d6c8dfc9b46bf0905a81f4";
    private static readonly string[] Modules = ["IntelMSR.bin", "AMDFamily17.bin", "COPYING"];
    private const string ServiceSecurity = "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPLOCRRC;;;IU)";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2), DefaultRequestHeaders = { { "User-Agent", "EdgeBar" } } };

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EdgeBar Sensors");
    public static string ServiceExe => Path.Combine(Folder, ExeName);
    private static string? ExpectedSha256 => typeof(SensorSetup).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == "SensorsSha256")?.Value is { Length: 64 } hash ? hash.ToLowerInvariant() : null;

    public static string? PawnIoVersion
    {
        get
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
                return key is null ? null : key.GetValue("DisplayVersion") as string ?? "";
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
        }
    }

    public static bool ServiceInstalled
    {
        get
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + ServiceName);
                return key is not null && File.Exists(ServiceExe);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
        }
    }

    private static int _generation;
    public static int Generation => Volatile.Read(ref _generation);

    public static async Task<bool> RunWingetAsync(bool install)
    {
        var info = new ProcessStartInfo("winget.exe") { UseShellExecute = true };
        foreach (var argument in new[] { install ? "install" : "uninstall", "--id", "namazso.PawnIO", "--exact" }) info.ArgumentList.Add(argument);
        if (install)
        {
            info.ArgumentList.Add("--source");
            info.ArgumentList.Add("winget");
        }
        Process? process;
        try { process = Process.Start(info); }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3) { return false; }
        using (process)
        {
            if (process is null) return false;
            await process.WaitForExitAsync();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(Loc.S("sensorsetup.winget_exit_code") + $" 0x{process.ExitCode:X8}");
            if ((PawnIoVersion is not null) != install)
                throw new InvalidOperationException(install
                    ? Loc.S("sensorsetup.pawnio_was_not_found_after_installation")
                    : Loc.S("sensorsetup.pawnio_is_still_installed_after_uninstal"));
            return true;
        }
    }
    public const string PawnIoDownload = "https://github.com/namazso/PawnIO.Setup/releases/latest";

    public static async Task EnableAsync(CancellationToken cancel)
    {
        string staging = Path.Combine(Path.GetTempPath(), "EdgeBar-sensors-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            string exe = Path.Combine(staging, ExeName);
            if (ExpectedSha256 is null)
            {
                string beside = Path.Combine(AppContext.BaseDirectory, ExeName);
                if (!File.Exists(beside)) throw new InvalidOperationException(Loc.S("sensorsetup.a_local_build_needs_edgebar_sensors"));
                File.Copy(beside, exe);
            }
            else await DownloadAsync(new Uri($"{Updates.GitHubUpdates.RepositoryUrl}/releases/download/v{ApplicationVersion.Current}/{ExeName}"), exe, ExpectedSha256, cancel);
            await DownloadAsync(new Uri(ModulesUrl), Path.Combine(staging, "modules.zip"), ModulesSha256, cancel);
            await RunElevatedAsync(["install", staging], cancel);
        }
        finally { try { Directory.Delete(staging, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    public static Task DisableAsync(CancellationToken cancel) => RunElevatedAsync(["remove"], cancel);

    private static async Task DownloadAsync(Uri uri, string path, string sha256, CancellationToken cancel)
    {
        try
        {
            using (var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(path);
                await response.Content.CopyToAsync(file, cancel);
            }
            if (Sha256(path) != sha256) throw new InvalidOperationException(Loc.S("sensorsetup.the_downloaded_file_did_not_check"));
        }
        catch (HttpRequestException ex) { throw new InvalidOperationException(Loc.S("sensorsetup.download_failed") + ex.Message, ex); }
    }

    private static async Task RunElevatedAsync(string[] arguments, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        info.ArgumentList.Add(ElevatedSwitch);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        Process? process;
        try { process = Process.Start(info); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new InvalidOperationException(Loc.S("framepermission.administrator_rights_were_not_given")); }
        using (process)
        {
            if (process is null) throw new InvalidOperationException(Loc.S("framepermission.could_not_run_as_administrator"));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            finally { Interlocked.Increment(ref _generation); }
            if (process.ExitCode != 0) throw new InvalidOperationException(ElevatedFailure(process.ExitCode));
        }
    }
    private static string ElevatedFailure(int code) => code switch
    {
        3 => Loc.S("sensorsetup.the_sensor_service_did_not_check"),
        4 => Loc.S("sensorsetup.the_pawnio_modules_did_not_check"),
        5 => Loc.S("sensorsetup.could_not_register_the_service"),
        _ => Loc.S("sensorsetup.could_not_finish_the_setup")
    };

    private static string Sha256(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
    }

    public static int RunElevated(string[] arguments)
    {
        try
        {
            switch (arguments)
            {
                case ["install", var staging] when Directory.Exists(staging): return Install(staging);
                case ["remove"]: Remove(); return 0;
                default: return 2;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine(ex);
            return ex is Win32Exception ? 5 : 1;
        }
    }

    private static int Install(string staging)
    {
        StopService();
        Directory.CreateDirectory(Folder);
        string exe = ServiceExe + ".new";
        File.Copy(Path.Combine(staging, ExeName), exe, true);
        if (ExpectedSha256 is { } expected && Sha256(exe) != expected) { File.Delete(exe); return 3; }
        string zip = Path.Combine(Folder, "modules.zip");
        File.Copy(Path.Combine(staging, "modules.zip"), zip, true);
        try
        {
            if (Sha256(zip) != ModulesSha256) { File.Delete(exe); return 4; }
            string modules = Path.Combine(Folder, "modules");
            Directory.CreateDirectory(modules);
            using var archive = ZipFile.OpenRead(zip);
            foreach (var name in Modules)
                (archive.GetEntry(name) ?? throw new InvalidDataException(name)).ExtractToFile(Path.Combine(modules, name), true);
        }
        finally { File.Delete(zip); }
        File.Move(exe, ServiceExe, true);
        Register();
        return 0;
    }

    private static void Remove()
    {
        RemoveService(ServiceName, Folder);
    }

    private static void RemoveService(string serviceName, string folder)
    {
        StopService(serviceName);
        IntPtr manager = OpenSCManagerW(null, null, ScManagerAll);
        if (manager != IntPtr.Zero)
        {
            try
            {
                IntPtr service = OpenServiceW(manager, serviceName, Delete);
                if (service != IntPtr.Zero) { DeleteService(service); CloseServiceHandle(service); }
            }
            finally { CloseServiceHandle(manager); }
        }
        for (int attempt = 0; attempt < 10 && Directory.Exists(folder); attempt++)
        {
            try { Directory.Delete(folder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
        }
    }

    private static void StopService(string serviceName = ServiceName)
    {
        try
        {
            using var service = new ServiceController(serviceName);
            if (service.Status != ServiceControllerStatus.Stopped) { service.Stop(); service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or System.ServiceProcess.TimeoutException) { }
    }

    private static void Register()
    {
        IntPtr manager = OpenSCManagerW(null, null, ScManagerAll);
        if (manager == IntPtr.Zero) throw new Win32Exception();
        try
        {
            string command = "\"" + ServiceExe + "\"";
            IntPtr service = OpenServiceW(manager, ServiceName, ServiceAll);
            if (service == IntPtr.Zero)
                service = CreateServiceW(manager, ServiceName, "EdgeBar Sensors", ServiceAll, OwnProcess, DemandStart, ErrorNormal, command, null, IntPtr.Zero, null, null, null);
            else if (!ChangeServiceConfigW(service, OwnProcess, DemandStart, ErrorNormal, command, null, IntPtr.Zero, null, null, null, "EdgeBar Sensors"))
                throw new Win32Exception();
            if (service == IntPtr.Zero) throw new Win32Exception();
            try
            {
                if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(ServiceSecurity, 1, out var descriptor, IntPtr.Zero)) throw new Win32Exception();
                try { if (!SetServiceObjectSecurity(service, DaclSecurityInformation, descriptor)) throw new Win32Exception(); }
                finally { LocalFree(descriptor); }
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    private const uint ScManagerAll = 0xF003F, ServiceAll = 0xF01FF, Delete = 0x10000, OwnProcess = 0x10, DemandStart = 3, ErrorNormal = 1, DaclSecurityInformation = 4;
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenServiceW(IntPtr manager, string name, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateServiceW(IntPtr manager, string name, string display, uint access, uint type, uint start, uint error, string command,
        string? group, IntPtr tag, string? dependencies, string? account, string? password);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfigW(IntPtr service, uint type, uint start, uint error, string command, string? group, IntPtr tag,
        string? dependencies, string? account, string? password, string display);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DeleteService(IntPtr service);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool SetServiceObjectSecurity(IntPtr service, uint information, IntPtr descriptor);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out IntPtr descriptor, IntPtr size);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
}
