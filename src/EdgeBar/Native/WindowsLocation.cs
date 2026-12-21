using System.Threading;
using Windows.Devices.Geolocation;

namespace EdgeBar;
internal static class WindowsLocation
{
    internal readonly record struct Fix(double Latitude, double Longitude, double AccuracyMeters, PositionSource Source)
    {
        internal bool District => AccuracyMeters is > 0 and <= 2000
            && Source is PositionSource.Satellite or PositionSource.WiFi or PositionSource.Cellular;
    }

    private static readonly object Lock = new();
    private static (DateTime At, Fix Value)? _last;
    public static async Task<Fix?> PositionAsync(CancellationToken token)
    {
        bool cached;
        lock (Lock) cached = _last is { } kept && DateTime.UtcNow - kept.At < TimeSpan.FromMinutes(5);
        if (cached && await AllowedAsync(token))
        {
            lock (Lock)
            {
                if (_last is { } kept && DateTime.UtcNow - kept.At < TimeSpan.FromMinutes(5)) return kept.Value;
            }
        }
        try
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is { } d && !d.CheckAccess()) return await await d.InvokeAsync(() => ReadAsync(token), System.Windows.Threading.DispatcherPriority.Normal, token);
            return await ReadAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    private static async Task<bool> AllowedAsync(CancellationToken token)
    {
        try
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is { } d && !d.CheckAccess()) return await await d.InvokeAsync(() => AllowedAsync(token), System.Windows.Threading.DispatcherPriority.Normal, token);
            token.ThrowIfCancellationRequested();
            if (System.Windows.Application.Current?.Windows.OfType<System.Windows.Window>().Any(window => window.IsActive) != true)
                return Windows.Security.Authorization.AppCapabilityAccess.AppCapability.Create("location").CheckAccess()
                    == Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus.Allowed;
            return await Geolocator.RequestAccessAsync().AsTask(token) == GeolocationAccessStatus.Allowed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return false; }
    }

    private static async Task<Fix?> ReadAsync(CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (!await AllowedAsync(token)) return null;
            var locator = new Geolocator { DesiredAccuracy = PositionAccuracy.Default };
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(TimeSpan.FromSeconds(12));
            var position = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(10)).AsTask(cts.Token);
            var coordinate = position.Coordinate;
            var point = coordinate.Point.Position;
            var fix = new Fix(point.Latitude, point.Longitude, coordinate.Accuracy, coordinate.PositionSource);
            lock (Lock) _last = (DateTime.UtcNow, fix);
            return fix;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return null; }
    }
}
