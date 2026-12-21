using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using EdgeBar.Core;

namespace EdgeBar.Sensors;

internal static class Program
{
    public const string PipeName = "EdgeBar.Sensors";

    public static int Main(string[] args)
    {
        if (args is ["--console"])
        {
            using var reader = new CpuReader(AppContext.BaseDirectory);
            var clock = Stopwatch.StartNew();
            reader.Read(clock.Elapsed.TotalSeconds);
            Thread.Sleep(1000);
            Console.Write(reader.Read(clock.Elapsed.TotalSeconds).Format());
            return 0;
        }
        ServiceBase.Run(new SensorService());
        return 0;
    }
}

internal sealed class SensorService : ServiceBase
{
    private const double IdleSeconds = 60, RetrySeconds = 30;
    private readonly CancellationTokenSource _stop = new();
    private Thread? _worker;

    public SensorService() { ServiceName = "EdgeBarSensors"; CanStop = true; CanShutdown = true; }

    protected override void OnStart(string[] args)
    {
        _worker = new Thread(Serve) { IsBackground = true, Name = "Sensors" };
        _worker.Start();
    }

    protected override void OnStop() { _stop.Cancel(); _worker?.Join(3000); }
    protected override void OnShutdown() => OnStop();

    private void Serve()
    {
        var clock = Stopwatch.StartNew();
        double lastAsked = 0, builtAt = 0;
        var reader = Reader();
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        var request = new byte[64];
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = NamedPipeServerStreamAcl.Create(Program.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 256, 4096, security);
                var waiting = pipe.WaitForConnectionAsync(_stop.Token);
                if (!waiting.Wait(TimeSpan.FromSeconds(Math.Max(1, IdleSeconds - (clock.Elapsed.TotalSeconds - lastAsked))))) { if (clock.Elapsed.TotalSeconds - lastAsked >= IdleSeconds) break; continue; }
                bool first = true;
                while (!_stop.IsCancellationRequested && pipe.IsConnected)
                {
                    int read;
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                    {
                        timeout.CancelAfter(first ? 2000 : 5000);
                        read = pipe.ReadAsync(request, timeout.Token).AsTask().GetAwaiter().GetResult();
                    }
                    first = false;
                    if (read == 0) break;
                    string command = Encoding.ASCII.GetString(request, 0, read);
                    bool keepAlive = command.StartsWith("read2", StringComparison.Ordinal);
                    if (!keepAlive && !command.StartsWith("read", StringComparison.Ordinal)) break;
                    lastAsked = clock.Elapsed.TotalSeconds;
                    if (reader?.Status is null or SensorStatus.NoDriver && lastAsked - builtAt >= RetrySeconds) { reader?.Dispose(); reader = Reader(); builtAt = lastAsked; }
                    string formatted = (reader?.Read(lastAsked) ?? new SensorReport(SensorStatus.Failed)).Format();
                    var reply = Encoding.UTF8.GetBytes(keepAlive ? formatted + "\n" : formatted);
                    pipe.Write(reply);
                    pipe.Flush();
                    pipe.WaitForPipeDrain();
                    if (!keepAlive) break;
                }
            }
            catch (OperationCanceledException) { if (_stop.IsCancellationRequested) break; }
            catch (AggregateException ex) when (ex.InnerException is OperationCanceledException) { if (_stop.IsCancellationRequested) break; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { if (clock.Elapsed.TotalSeconds - lastAsked >= IdleSeconds) break; Thread.Sleep(1000); }
        }
        reader?.Dispose();
        if (!_stop.IsCancellationRequested) ThreadPool.QueueUserWorkItem(_ => Stop());
    }

    private static CpuReader? Reader()
    {
        try { return new CpuReader(AppContext.BaseDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Debug.WriteLine(ex); return null; }
    }
}
