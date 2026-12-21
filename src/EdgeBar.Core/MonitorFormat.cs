using System.Globalization;

namespace EdgeBar.Core;

// MIT License; see ThirdPartyNotices.txt). Numbers and units come apart because the page draws units smaller and
public static class MonitorFormat
{
    public readonly record struct Quantity(string Number, string Unit)
    {
        public string Text => Number + " " + Unit;
    }

    public static string Percent(double fraction) => WholePercent(fraction).ToString(CultureInfo.InvariantCulture);
    public static int WholePercent(double fraction) => (int)Math.Round(Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1) * 100);

    public static string ProcessShare(double percentOfOneCore, int cores)
    {
        double value = Math.Clamp(double.IsFinite(percentOfOneCore) ? percentOfOneCore / Math.Max(cores, 1) : 0, 0, 100);
        return value < 9.95 ? Decimal(value) : ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
    }

    public static string ProcessGpu(double? percent)
    {
        if (percent is not { } read) return "—";
        double value = Math.Clamp(double.IsFinite(read) ? read : 0, 0, 100);
        return (value < 9.95 ? Decimal(value) : ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture)) + "%";
    }

    public static Quantity Rate(double bytesPerSecond)
    {
        double value = double.IsFinite(bytesPerSecond) ? Math.Max(0, bytesPerSecond) : 0;
        if (value >= 999_500_000) return new(Decimal(value / 1_000_000_000), "GB/s");
        if (value >= 999_500) return new(Decimal(value / 1_000_000), "MB/s");
        return new(((int)Math.Round(value / 1000)).ToString(CultureInfo.InvariantCulture), "KB/s");
    }

    public static Quantity Total(double bytes)
    {
        double value = double.IsFinite(bytes) ? Math.Max(0, bytes) : 0;
        static string Short(double v) => v < 9.995 ? v.ToString("0.00", CultureInfo.InvariantCulture)
            : v < 99.95 ? Decimal(v) : ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
        if (value >= 999_500_000_000) return new(Short(value / 1_000_000_000_000), "TB");
        if (value >= 999_500_000) return new(Short(value / 1_000_000_000), "GB");
        if (value >= 999_500) return new(Short(value / 1_000_000), "MB");
        if (value >= 999.5) return new(Short(value / 1000), "KB");
        return new(((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture), "B");
    }

    public static Quantity CompactTotal(double bytes) => Total(bytes) is var total ? new(total.Number, total.Unit[..1]) : default;

    public static Quantity CompactRate(double bytesPerSecond)
    {
        double value = double.IsFinite(bytesPerSecond) ? Math.Max(0, bytesPerSecond) : 0;
        if (value < 500) return new("0", "K");
        static string Short(double v) => v < 9.995 ? v.ToString("0.00", CultureInfo.InvariantCulture)
            : v < 99.95 ? Decimal(v) : ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
        if (value >= 999_500_000) return new(Short(value / 1_000_000_000), "G");
        if (value >= 999_500) return new(Short(value / 1_000_000), "M");
        return new(Short(value / 1000), "K");
    }

    public static string Gigabytes(ulong bytes) => Decimal(bytes / 1_073_741_824d);

    public static string GigabytesCompact(ulong bytes)
    {
        double value = bytes / 1_073_741_824d;
        return Math.Abs(value - Math.Round(value)) < .05 ? ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture) : Decimal(value);
    }

    public static string ProcessMemory(ulong bytes)
    {
        double megabytes = bytes / 1_048_576d;
        return megabytes >= 999.5 ? Decimal(megabytes / 1024) + "G" : ((int)Math.Round(megabytes)).ToString(CultureInfo.InvariantCulture) + "M";
    }

    public static string Gigahertz(double megahertz) => (megahertz / 1000).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Decimal(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);
}
