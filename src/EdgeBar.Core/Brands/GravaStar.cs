using System.Collections.Concurrent;

namespace EdgeBar.Core;

[BrandFamilies]
public static class GravaStar
{
    public const int Vendor = 0x372E, K98ProReceiver = 0x106C, GcomeVendor = 0x19F5, KcVendor = 0x362D;
    public static readonly int[] K98ProCables = [0x10E5, 0x10FE];
    public static readonly int[] V75Ultra = [0xFB8E, 0xFB96, 0xFB97, 0xFB98];
    public static readonly int[] OnGcomeVendor = [.. V75Ultra, 0xB016, 0xAF78];
    public static readonly (int Product, string Name, bool Receiver)[] KcMice =
        [(0xFF1E, "GravaStar S1", false), (0xFF08, "GravaStar S1 Pro", false), (0xFF1A, "GravaStar S1 Pro", false), (0xFF1C, "GravaStar S1 Pro", true),
         (0xFF1B, "GravaStar R1", false), (0xFF1D, "GravaStar R1", true)];

    private static bool K98ProCable(HidShape s) => s.Vendor == Vendor && K98ProCables.Contains(s.Product) && MouseShapes.Collection(s, 0xFF60, 0x61)
        && s.OutputLength >= 64;
    private static bool K98ProDongle(HidShape s) => s.Vendor == Vendor && s.Product == K98ProReceiver && MouseShapes.Collection(s, 0xFF60, 0x61)
        && s.OutputLength == 20 && s.InputLength >= 20;
    private static bool V75UltraShape(HidShape s) => s.Vendor == GcomeVendor && V75Ultra.Contains(s.Product) && s.UsagePage == 0x0001 && s.Usage == 0x0000
        && s.InputLength == 65 && s.OutputLength == 65;
    private static bool Standard(HidShape s) => s.UsagePage == 0x0001 && s.Usage != 0 || s.UsagePage == 0x000C;
    private static bool KcMouse(HidShape s) => s.Vendor == KcVendor && KcMice.Any(m => m.Product == s.Product) && !Standard(s)
        && s.OutputIds.Contains(0xB3) && s.InputLength >= 21;

    public const int FrameLength = 19, PieceLength = 14;
    private const byte Header = 0x66;
    public static byte Sum(ReadOnlySpan<byte> bytes) { int sum = 0; foreach (byte b in bytes) sum += b; return (byte)sum; }

    public static List<byte[]> Frames(byte reportId, byte[] message, ref int sync)
    {
        int count = (message.Length + PieceLength - 1) / PieceLength;
        var frames = new List<byte[]>(count);
        for (int i = 0; i < count; i++)
        {
            sync = (sync + 1) & 7;
            var piece = message.AsSpan(i * PieceLength, Math.Min(PieceLength, message.Length - i * PieceLength));
            var frame = new byte[1 + FrameLength];
            frame[0] = reportId;
            frame[1] = Header;
            frame[2] = (byte)(count & 0x7F | (sync & 4) << 5);
            frame[3] = (byte)((i + 1) & 0x7F | (sync & 2) << 6);
            frame[4] = (byte)(piece.Length & 0x7F | (sync & 1) << 7);
            piece.CopyTo(frame.AsSpan(5));
            frame[5 + piece.Length] = Sum(frame.AsSpan(1, 4 + piece.Length));
            frames.Add(frame);
        }
        return frames;
    }

    public readonly record struct Frame8K(int Count, int Number, int Sync, byte[] Piece, bool Ack);

    public static Frame8K? ParseFrame(byte[] r)
    {
        if (r.Length < 6 || r[1] != Header) return null;
        int count = r[2] & 0x7F, number = r[3] & 0x7F, length = r[4] & 0x7F, sync = (r[2] & 0x80) >> 5 | (r[3] & 0x80) >> 6 | (r[4] & 0x80) >> 7;
        if (length == 0) return r[5] == Sum(r.AsSpan(1, 4)) ? new(count, number, sync, [], true) : null;
        if (5 + length >= r.Length || length > PieceLength || number < 1 || number > count || r[5 + length] != Sum(r.AsSpan(1, 4 + length))) return null;
        return new(count, number, sync, r.AsSpan(5, length).ToArray(), false);
    }

    public static byte[] AckOf(byte reportId, byte[] r)
    {
        var ack = new byte[1 + FrameLength];
        ack[0] = reportId; ack[1] = r[1]; ack[2] = r[2]; ack[3] = r[3]; ack[4] = (byte)(r[4] & 0x80);
        ack[5] = Sum(ack.AsSpan(1, 4));
        return ack;
    }

    public static bool? LinkNotice(byte[] r) => r.Length >= 7 && r[1] == 0x0A && r[5] == 0x02 ? r[6] != 0 : null;

    private static readonly ConcurrentDictionary<string, int> Syncs = new(StringComparer.OrdinalIgnoreCase);
    public const int AckWaitMs = 150, SendTries = 3, ExchangeMs = 2500, ReplyMs = 1200;

    public static BatteryRead? ReceiverBattery(IHidExchange link, byte reportId) => ReceiverBattery(link, reportId, () => Environment.TickCount64);
    public static BatteryRead? ReceiverBattery(IHidExchange link, byte reportId, Func<long> clock)
    {
        var (read, linked) = Converse(link, reportId, AtkOfficial.BytechRequest(reportId, reportId), AtkOfficial.BytechBattery, clock);
        var result = read ?? (linked == false ? new BatteryRead(null, Asleep: true) : null);
        if (result is not { } got) return null;
        var known = Models.GetValueOrDefault(link.Key);
        if (known.Name is null && known.Tries < UuidTries && got.Percent is not null)
        {
            ulong? uuid = null;
            try { uuid = Converse(link, reportId, Bytech372E.UuidRequest(reportId), Bytech372E.Uuid, clock).Answer; }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or TimeoutException or IOException) { }
            known = (uuid is { } id ? Bytech372E.ModelOf(id) : null, known.Tries + 1);
            Models[link.Key] = known;
        }
        return got with { Model = known.Name is { Length: > 0 } model ? model : known.Name is not null ? Bytech372E.ReceiverFallback : null };
    }
    private static readonly ConcurrentDictionary<string, (string? Name, int Tries)> Models = new(StringComparer.OrdinalIgnoreCase);
    public const int UuidTries = 2;

    private static (T? Answer, bool? Linked) Converse<T>(IHidExchange link, byte reportId, byte[] request, Func<byte[], T?> parse, Func<long> clock)
        where T : struct
    {
        long deadline = clock() + ExchangeMs;
        int sync = Syncs.GetOrAdd(link.Key, 0);
        var frames = Frames(reportId, request, ref sync);
        Syncs[link.Key] = sync;
        var pieces = new List<byte[]>();
        int expectedCount = 0;
        (int Sync, int Number)? last = null;
        T? answer = null;
        bool? linked = null;

        bool Take(byte[] r, Frame8K? awaited)
        {
            if (LinkNotice(r) is { } notice) { linked = notice; return false; }
            if (r.Length > 0 && r[0] != reportId || ParseFrame(r) is not { } frame) return false;
            if (frame.Ack) return awaited is { } a && frame.Sync == a.Sync && frame.Count == a.Count && frame.Number == a.Number;
            link.Write(AckOf(reportId, r));
            if (last == (frame.Sync, frame.Number) && frame.Number != 1) return false;
            last = (frame.Sync, frame.Number);
            if (frame.Number == 1) { pieces.Clear(); expectedCount = frame.Count; }
            if (frame.Count != expectedCount || frame.Number != pieces.Count + 1) return false;
            pieces.Add(frame.Piece);
            if (pieces.Count == expectedCount)
            {
                var message = pieces.SelectMany(piece => piece).ToArray();
                if (message.Length > 0 && message[0] == request[1]) message = [reportId, .. message];
                answer ??= parse(message);
                pieces.Clear();
            }
            return false;
        }

        foreach (var frame in frames)
        {
            var awaited = ParseFrame(frame)!.Value;
            bool acked = false;
            for (int attempt = 0; attempt < SendTries && !acked; attempt++)
            {
                if (clock() >= deadline || linked == false) return (null, linked);
                link.Write(frame);
                long ackBy = Math.Min(deadline, clock() + AckWaitMs);
                while (!acked && clock() < ackBy)
                    if (link.Read((int)(ackBy - clock())) is { } r) acked = Take(r, awaited);
            }
            if (!acked) return (null, linked);
        }
        long replyBy = Math.Min(deadline, clock() + ReplyMs);
        while (answer is null && linked != false && clock() < replyBy)
            if (link.Read((int)(replyBy - clock())) is { } r) Take(r, null);
        return (answer, linked);
    }

    public static byte[] KcLinkRequest() => BrandFamilies.Frame(21, 0xB5, 0x03);
    public static bool? KcLinked(byte[] r) => r.Length >= 18 && r[0] == 0xB6 && r[1] == 0x03 ? (r[7] | r[12] | r[17]) != 0 : null;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("GravaStar keyboard", K98ProCable, s => s.OutputIds.Where(id => id != 0).Order().Take(1)
            .Select(id => new BrandWay("gravastar.bytech", WayTransport.Output, AtkOfficial.BytechRequest(id, id), AtkOfficial.BytechBattery) { TimeoutMs = 600 })
            .ToList())
        { Kind = _ => DeviceKind.Keyboard, Prefix = "gravastar", DisplayName = _ => "GravaStar Mercury K98 Pro" },
        new("GravaStar 8K receiver", K98ProDongle, s => s.OutputIds.Where(id => id != 0).Order().Take(1)
            .Select(id => new BrandWay("gravastar.bytech-8k", WayTransport.Converse, [id], _ => null) { Converse = link => ReceiverBattery(link, id) })
            .ToList())
        { Kind = _ => DeviceKind.Keyboard, Prefix = "gravastar", DisplayName = _ => Bytech372E.ReceiverFallback },
        new("GravaStar V75 Ultra", V75UltraShape, _ =>
        [
            new BrandWay("gravastar.gcome", WayTransport.Output, NuPhy.Request(NuPhy.Profile0BatteryOffset), r => NuPhy.Battery(r, NuPhy.Profile0BatteryOffset))
            {
                TimeoutMs = 400, Attempts = 1, StripZero = true,
            },
        ])
        { Kind = _ => DeviceKind.Keyboard, Prefix = "gravastar", DisplayName = _ => "GravaStar Mercury V75 Ultra" },
        new("GravaStar mouse", KcMouse, s =>
        {
            bool receiver = KcMice.First(m => m.Product == s.Product).Receiver && s.OutputIds.Contains(0xB5);
            return [new BrandWay("gravastar.kc", WayTransport.Output, KeychronMice.Request(), KeychronMice.Battery)
            {
                TimeoutMs = 500, Gate = receiver ? KcLinkRequest() : null, Gated = receiver ? KcLinked : null,
            }];
        })
        { Kind = _ => DeviceKind.Mouse, Prefix = "gravastar", DisplayName = s => KcMice.First(m => m.Product == s.Product).Name },
    ];
}
