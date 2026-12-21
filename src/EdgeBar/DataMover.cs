using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using EdgeBar.Core;

namespace EdgeBar;

internal static class DataMover
{
    public const string Switch = "--move-data";
    private static string MutexName => "Local\\EdgeBar.Moving." + Environment.UserName;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private static string ResultPath => Path.Combine(DataHome.Default, DataHome.MoveResultFile);

    private static void WriteResult(DataMoveResult result)
    {
        string path = ResultPath;
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(result, Json));
        File.Move(path + ".tmp", path, true);
    }

    public static bool StartupBlocked(out Exception? error)
    {
        error = null;
        try
        {
            if (!Mutex.TryOpenExisting(MutexName, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { error = ex; return true; }
    }

    public static bool Start(DataMoveRequest request)
    {
        string path = Path.Combine(DataHome.Default, DataHome.MoveRequestFile);
        try
        {
            Directory.CreateDirectory(DataHome.Default);
            File.WriteAllText(path, JsonSerializer.Serialize(request with { Pid = Environment.ProcessId }, Json));
            // Until the helper finishes, the saved location is the commit point. A crash on
            WriteResult(DataMoveJob.Failed(request, "interrupted", ""));
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Switch) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
            if (process is null) throw new IOException();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            try { File.Delete(path); File.Delete(ResultPath); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    public static DataMoveResult? TakeResult()
    {
        string path = ResultPath;
        try
        {
            if (!File.Exists(path)) return null;
            var result = JsonSerializer.Deserialize<DataMoveResult>(File.ReadAllText(path), Json);
            File.Delete(path);
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static int Run()
    {
        var mutex = new Mutex(true, MutexName, out bool first);
        if (!first) { mutex.Dispose(); return 1; }
        DataMoveResult? result = null;
        try
        {
            string requestPath = Path.Combine(DataHome.Default, DataHome.MoveRequestFile);
            DataMoveRequest? request;
            try { request = JsonSerializer.Deserialize<DataMoveRequest>(File.ReadAllText(requestPath), Json); File.Delete(requestPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { request = null; }
            if (request is null) return 1;
            Loc.Use(request.Language);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var window = new DataMoveWindow(Enum.TryParse<SettingsTheme>(request.Theme, out var theme) ? theme : SettingsTheme.System);
            var stop = new CancellationTokenSource();
            window.CancelRequested += stop.Cancel;
            app.Startup += (_, _) =>
            {
                window.Show();
                Task.Run(() => DataMoveJob.Run(request, window, Native.DiskSpace.FreeFor, WaitForExit, stop.Token)).ContinueWith(task =>
                {
                    result = task.IsCompletedSuccessfully ? task.Result : null;
                    app.Dispatcher.BeginInvoke(() => { window.Close(); app.Shutdown(); });
                }, TaskScheduler.Default);
            };
            app.Run();
            try { if (result is not null) WriteResult(result); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return result?.Ok == true ? 0 : 1;
        }
        finally
        {
            mutex.ReleaseMutex(); mutex.Dispose();
            if (result?.Reason == "busy")
                MessageBox.Show(Loc.S("datamover.edgebar_did_not_exit_within_60"),
                    "EdgeBar", MessageBoxButton.OK, MessageBoxImage.Warning);
            else Reopen();
        }
    }

    private static bool WaitForExit(int pid)
    {
        try { using var app = Process.GetProcessById(pid); return app.WaitForExit(TimeSpan.FromSeconds(60)); }
        catch (ArgumentException) { return true; }
        catch (InvalidOperationException) { return true; }
    }

    private static void Reopen()
    {
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory })?.Dispose(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }
}
