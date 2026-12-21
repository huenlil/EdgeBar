using System.Reflection;

namespace EdgeBar.Core;

public readonly record struct HidShape(int Vendor, int Product, int UsagePage, int Usage, int Interface, int InputLength, int OutputLength,
    int FeatureLength, IReadOnlySet<byte> OutputIds, IReadOnlySet<byte> FeatureIds, string Name)
{
    private static readonly IReadOnlySet<byte> NoIds = new HashSet<byte>();
    public IReadOnlySet<byte> InputIds { get; init; } = NoIds;

    public bool Unlisted(byte id) => OutputIds.Count == 0 && InputIds is { } ids && ids.Contains(id);

    public bool Declares(BrandWay way) => way.Transport switch
    {
        WayTransport.Output or WayTransport.OutputListen or WayTransport.OutputGetInput or WayTransport.Converse
            => OutputIds.Contains(way.Request.Length > 0 ? way.Request[0] : (byte)0)
                || way.Undeclared && way.Request.Length > 0 && Unlisted(way.Request[0]) && OutputLength >= way.Request.Length,
        WayTransport.Feature or WayTransport.FeatureListen or WayTransport.FeatureGet => FeatureIds.Contains(way.Request.Length > 0 ? way.Request[0] : (byte)0),
        WayTransport.Listen => InputLength > 0,
        _ => false
    };
}

public enum WayTransport { Output, Feature, FeatureListen, OutputListen, Listen, OutputGetInput, FeatureGet, Converse }

public interface IHidExchange
{
    string Key { get; }
    void Write(byte[] report);
    byte[]? Read(int timeoutMs);
}

public sealed record BrandWay(string Name, WayTransport Transport, byte[] Request, Func<byte[], BatteryRead?> Parse)
{
    public int TimeoutMs { get; init; } = 600;
    public int Attempts { get; init; } = 2;
    public int GapMs { get; init; } = 30;
    public int FeatureLength { get; init; }
    public IReadOnlyList<byte[]> Before { get; init; } = [];
    public IReadOnlyList<byte[]> After { get; init; } = [];
    public bool StripZero { get; init; }
    public bool Undeclared { get; init; }
    public byte ReplyId { get; init; }
    public byte[]? Gate { get; init; }
    public Func<byte[], bool?>? Gated { get; init; }
    public int MinIntervalMs { get; init; }
    public byte[]? Then { get; init; }
    public Func<byte[], bool?>? Charging { get; init; }
    public bool ProbeOnAsleep { get; init; }
    // WayTransport.Converse: the whole exchange, its reading or null. It must keep to its own time limit.
    public Func<IHidExchange, BatteryRead?>? Converse { get; init; }
    public byte[]? Identify { get; init; }
    public Func<byte[], string?>? Identity { get; init; }
    public const int IdentifyTries = 2;

    public static BatteryRead WithCharging(BatteryRead level, bool? charging) => charging is true ? level with { Charging = true } : level;

    public WayStep Step => Transport switch
    {
        WayTransport.Feature => WayStep.SetThenGet,
        WayTransport.FeatureGet => WayStep.Get,
        WayTransport.OutputGetInput => WayStep.WriteThenFetch,
        WayTransport.Listen => WayStep.Listen,
        _ => WayStep.SendThenListen
    };
    public int GetLength(byte[] question, int collectionLength)
        => FeatureLength > 0 ? FeatureLength : Transport == WayTransport.FeatureGet ? collectionLength : Math.Max(question.Length, collectionLength);
}

public enum WayStep { SendThenListen, SetThenGet, Get, WriteThenFetch, Listen }

public static class GetInputExchange
{
    public const int DrainMost = 16;
    public static T? Run<T>(Func<byte[]?> fetch, Action send, Func<byte[], T?> parse, int timeoutMs, int gapMs, Action<int> sleep, Func<long> clock) where T : struct
    {
        byte[]? stale = null;
        for (int i = 0; i < DrainMost; i++)
        {
            var old = fetch();
            if (old is null || stale is not null && old.AsSpan().SequenceEqual(stale)) break;
            stale = old;
        }
        send();
        int gap = Math.Max(10, gapMs);
        long deadline = clock() + timeoutMs;
        while (true)
        {
            sleep(gap);
            bool last = clock() + gap >= deadline;
            if (fetch() is { } reply && (last || stale is null || !reply.AsSpan().SequenceEqual(stale)) && parse(reply) is { } value) return value;
            if (last) return null;
        }
    }
}

public sealed record BrandFamily(string Brand, Func<HidShape, bool> Takes, Func<HidShape, IReadOnlyList<BrandWay>> Ways)
{
    public Func<HidShape, DeviceKind?> Kind { get; init; } = _ => null;
    public Func<string, DeviceKind?> WayKind { get; init; } = _ => null;
    public string Prefix { get; init; } = "brand";
    public Func<HidShape, string?> DisplayName { get; init; } = _ => null;
    public IReadOnlyList<string> StandAsideFor { get; init; } = [];
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class BrandFamiliesAttribute : Attribute;

public static class BrandFamilies
{
    private static readonly Lazy<IReadOnlyList<BrandFamily>> Loaded = new(() => [.. typeof(BrandFamilies).Assembly.GetTypes()
        .Where(type => type.GetCustomAttribute<BrandFamiliesAttribute>() is not null)
        .OrderBy(type => type.Name, StringComparer.Ordinal)
        .SelectMany(type => type.GetProperty("Families", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as IEnumerable<BrandFamily> ?? [])]);

    public static IReadOnlyList<BrandFamily> All => Loaded.Value;

    public static (BrandFamily Family, IReadOnlyList<BrandWay> Ways)? Find(HidShape shape)
    {
        foreach (var family in All)
        {
            if (!family.Takes(shape)) continue;
            var ways = family.Ways(shape).Where(shape.Declares).ToList();
            return (family, ways);
        }
        return null;
    }

    public static byte[] Frame(int length, params byte[] head) { var frame = new byte[Math.Max(length, head.Length)]; head.CopyTo(frame, 0); return frame; }
}
