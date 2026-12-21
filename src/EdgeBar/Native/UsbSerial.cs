using System.IO;
using System.IO.Ports;
using Microsoft.Win32;

namespace EdgeBar.Native;

internal static class UsbSerial
{
    public static IReadOnlyList<string> Ports(int vendor, int product)
    {
        var found = new List<string>();
        try
        {
            using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            if (usb is null) return found;
            string prefix = $"VID_{vendor:X4}&PID_{product:X4}";
            var present = SerialPort.GetPortNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var name in usb.GetSubKeyNames().Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                using var device = usb.OpenSubKey(name);
                if (device is null) continue;
                foreach (var instance in device.GetSubKeyNames())
                {
                    using var parameters = device.OpenSubKey(instance + @"\Device Parameters");
                    if (parameters?.GetValue("PortName") is string port && present.Contains(port) && !found.Contains(port, StringComparer.OrdinalIgnoreCase))
                        found.Add(port);
                }
            }
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return found;
    }

    public static T? AskStream<T>(string port, int baud, byte[] request, ParseStream<T> parse, int settleMs, int timeoutMs) where T : struct
    {
        try
        {
            using var serial = new SerialPort(port, baud, Parity.None, 8, StopBits.One)
            {
                Handshake = Handshake.None, DtrEnable = true, RtsEnable = true, ReadTimeout = 100, WriteTimeout = 1000,
            };
            serial.Open();
            Thread.Sleep(settleMs);
            serial.DiscardInBuffer();
            serial.Write(request, 0, request.Length);
            var received = new List<byte>();
            var chunk = new byte[256];
            long deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline && received.Count < 4096)
            {
                int read;
                try { read = serial.Read(chunk, 0, chunk.Length); }
                catch (TimeoutException) { continue; }
                received.AddRange(chunk.AsSpan(0, read));
                var value = parse(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(received), out bool whole);
                if (whole || value is not null) return value;
            }
            return null;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            return null;
        }
    }
    public delegate T? ParseStream<T>(ReadOnlySpan<byte> received, out bool whole) where T : struct;

    public static T? Exchange<T>(string port, int baud, byte[] request, int packetLength, Func<byte[], T?> parse, int timeoutMs) where T : struct
    {
        try
        {
            using var serial = new SerialPort(port, baud, Parity.None, 8, StopBits.One)
            {
                Handshake = Handshake.None, DtrEnable = false, RtsEnable = false, ReadTimeout = 100, WriteTimeout = 1000,
            };
            serial.Open();
            serial.DiscardInBuffer();
            serial.Write(request, 0, request.Length);
            var packet = new byte[packetLength];
            int filled = 0;
            long deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                int read;
                try { read = serial.Read(packet, filled, packetLength - filled); }
                catch (TimeoutException) { continue; }
                filled += read;
                if (filled < packetLength) continue;
                if (parse(packet) is { } value) return value;
                filled = 0;
            }
            return null;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            return null;
        }
    }
}
