using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public enum DeviceKind { Mouse, Keyboard, Headphones, Earbuds, Controller, Pen, Speaker, Other, Phone }

public enum DeviceSource { PhoneLink, Logitech, Razer, SteelSeries, HyperX, Sony, Apple, EncoDeck, Gatt, Gaming, Hid, Bluetooth }

public enum BatteryPart { Left, Right, Case }
public readonly record struct PartBattery(BatteryPart Part, int? Percent, bool Charging);

public sealed record DeviceBattery(string Key, string Name, DeviceKind Kind, DeviceSource Source, int? Percent)
{
    public bool Charging { get; init; }
    public BatteryAccuracy Accuracy { get; init; }
    public bool Asleep { get; init; }
    public string? Address { get; init; }
    public string? Hardware { get; init; }
    public IReadOnlyList<PartBattery> Parts { get; init; } = [];
    public bool Earlier { get; init; }
    public int? Lowest => Parts.Where(part => part.Part != BatteryPart.Case && part.Percent is not null).Select(part => part.Percent).Min() ?? Percent;
    public bool Same(DeviceBattery other) => Key == other.Key && Name == other.Name && Kind == other.Kind && Source == other.Source && Percent == other.Percent
        && Charging == other.Charging && Accuracy == other.Accuracy && Asleep == other.Asleep && Earlier == other.Earlier && Parts.SequenceEqual(other.Parts);
}

public sealed class DeviceChoice
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public DeviceKind Kind { get; set; } = DeviceKind.Other;
    public string? Label { get; set; }
    public bool Collapsed { get; set; } = true;
    public bool Expanded { get; set; } = true;
    public string? Color { get; set; }
    public string? ChargeColor { get; set; }
    public string? WarningColor { get; set; }
    public string? CriticalColor { get; set; }
    public string? Hardware { get; set; }
    public bool Read { get; set; } = true;
    public DeviceChoice Copy() => (DeviceChoice)MemberwiseClone();
}

public static class DeviceLists
{
    public const int MaximumLabel = 60;

    public static IEnumerable<string> ReadOff(IReadOnlyList<DeviceChoice> choices)
        => choices.Where(choice => !choice.Read && !string.IsNullOrEmpty(choice.Hardware)).Select(choice => choice.Hardware!).Distinct(StringComparer.OrdinalIgnoreCase);
    public static bool ReadSwitchable(DeviceSource source)
        => source is DeviceSource.Hid or DeviceSource.Logitech or DeviceSource.Razer or DeviceSource.SteelSeries or DeviceSource.HyperX or DeviceSource.Sony;
    public static void SetRead(List<DeviceChoice> choices, string hardware, bool on)
    {
        foreach (var choice in choices)
            if (string.Equals(choice.Hardware, hardware, StringComparison.OrdinalIgnoreCase)) choice.Read = on;
    }

    public static DeviceChoice? Find(IReadOnlyList<DeviceChoice> choices, string key)
    {
        foreach (var choice in choices) if (choice.Key == key) return choice;
        return null;
    }

    public static List<DeviceChoice>? Adopt(IReadOnlyList<DeviceBattery> all, IReadOnlyList<DeviceChoice> choices)
    {
        if (all.Count == 0 || choices.Count == 0) return null;
        var knownKeys = choices.Select(choice => choice.Key).ToHashSet(StringComparer.Ordinal);
        var activeKeys = all.Select(device => device.Key).ToHashSet(StringComparer.Ordinal);
        var unmatched = Enumerable.Range(0, all.Count).Where(i => !knownKeys.Contains(all[i].Key)).ToList();
        var offline = Enumerable.Range(0, choices.Count).Where(i => !activeKeys.Contains(choices[i].Key)).ToList();
        if (unmatched.Count == 0 || offline.Count == 0) return null;

        static bool CompatibleKind(DeviceKind a, DeviceKind b) => a == b || a == DeviceKind.Other || b == DeviceKind.Other;
        static bool SameName(string a, DeviceKind ak, string b, DeviceKind bk)
            => ak == DeviceKind.Phone && bk == DeviceKind.Phone
                ? Devices.SamePhone(a, b)
                : string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        static bool CanTake(DeviceChoice choice, DeviceBattery device)
            => choice.Read || string.IsNullOrEmpty(choice.Hardware)
                || ReadSwitchable(device.Source) && string.Equals(choice.Hardware, device.Hardware, StringComparison.OrdinalIgnoreCase);

        var pairs = new List<(int ChoiceIndex, int DeviceIndex)>();
        var takenChoices = new HashSet<int>();
        var takenDevices = new HashSet<int>();

        foreach (int di in unmatched)
        {
            var device = all[di];
            if (string.IsNullOrEmpty(device.Hardware)) continue;
            if (all.Count(other => string.Equals(other.Hardware, device.Hardware, StringComparison.OrdinalIgnoreCase)) != 1) continue;
            int match = -1, count = 0;
            foreach (int ci in offline)
            {
                if (takenChoices.Contains(ci)) continue;
                var choice = choices[ci];
                if (!string.Equals(choice.Hardware, device.Hardware, StringComparison.OrdinalIgnoreCase)) continue;
                if (!CompatibleKind(choice.Kind, device.Kind) || !CanTake(choice, device)) continue;
                match = ci; count++;
            }
            if (count == 1)
            {
                pairs.Add((match, di));
                takenChoices.Add(match);
                takenDevices.Add(di);
            }
        }

        foreach (int di in unmatched)
        {
            if (takenDevices.Contains(di)) continue;
            var device = all[di];
            var name = device.Name.Trim();
            if (name.Length == 0) continue;
            if (all.Count(other => SameName(other.Name, other.Kind, name, device.Kind) && CompatibleKind(other.Kind, device.Kind)) != 1) continue;
            int match = -1, count = 0;
            foreach (int ci in offline)
            {
                if (takenChoices.Contains(ci)) continue;
                var choice = choices[ci];
                if (!SameName(choice.Name, choice.Kind, name, device.Kind)) continue;
                if (!CompatibleKind(choice.Kind, device.Kind) || !CanTake(choice, device)) continue;
                match = ci; count++;
            }
            if (count == 1)
            {
                pairs.Add((match, di));
                takenChoices.Add(match);
                takenDevices.Add(di);
            }
        }

        if (pairs.Count == 0) return null;

        var result = choices.Select(choice => choice.Copy()).ToList();
        foreach (var (ci, di) in pairs)
        {
            var device = all[di];
            var updated = result[ci];
            updated.Key = device.Key;
            updated.Name = device.Name;
            if (device.Kind != DeviceKind.Other) updated.Kind = device.Kind;
            if (ReadSwitchable(device.Source)) updated.Hardware = device.Hardware ?? updated.Hardware;
            else { updated.Hardware = null; updated.Read = true; }
        }
        return [.. result.DistinctBy(choice => choice.Key, StringComparer.Ordinal)];
    }

    public static List<DeviceBattery> Ordered(IReadOnlyList<DeviceBattery> all, IReadOnlyList<DeviceChoice> choices)
        => OrderedAdopted(all, Adopt(all, choices) ?? choices);

    private static List<DeviceBattery> OrderedAdopted(IReadOnlyList<DeviceBattery> all, IReadOnlyList<DeviceChoice> choices)
    {
        var place = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < choices.Count; i++) place.TryAdd(choices[i].Key, i);
        return [.. all.Select((device, i) => (device, rank: place.TryGetValue(device.Key, out var at) ? at : choices.Count + i)).OrderBy(entry => entry.rank)
            .Select(entry => Find(choices, entry.device.Key)?.Label is { Length: > 0 } label ? entry.device with { Name = label } : entry.device)];
    }

    public static List<DeviceBattery> Expanded(IReadOnlyList<DeviceBattery> all, IReadOnlyList<DeviceChoice> choices, Func<string, bool>? stopped = null)
    {
        choices = Adopt(all, choices) ?? choices;
        var off = ReadOff(choices).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. OrderedAdopted(all, choices).Where(device => (Find(choices, device.Key)?.Expanded ?? true) && !Unread(device, off, stopped))];
    }

    public static List<DeviceBattery> Collapsed(IReadOnlyList<DeviceBattery> all, IReadOnlyList<DeviceChoice> choices, Func<string, bool>? stopped = null)
    {
        choices = Adopt(all, choices) ?? choices;
        var off = ReadOff(choices).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. OrderedAdopted(all, choices).Where(device => (Find(choices, device.Key)?.Collapsed ?? true) && !Unread(device, off, stopped))];
    }

    private static bool Unread(DeviceBattery device, HashSet<string> off, Func<string, bool>? stopped)
    {
        if (device.Percent is not null || device.Parts.Any(part => part.Percent is not null)) return false;
        string? key = ReadSwitchable(device.Source) ? device.Hardware : null;
        return key is not null && (off.Contains(key) || stopped?.Invoke(key) == true);
    }

    public static List<DeviceChoice> Remember(IReadOnlyList<DeviceBattery> all, IReadOnlyList<DeviceChoice> choices, IEnumerable<string>? order = null)
    {
        choices = Adopt(all, choices) ?? choices;
        var listed = OrderedAdopted(all, choices).Select(device => device.Key).Concat(choices.Select(choice => choice.Key)).Distinct().ToList();
        if (order is not null) { var first = order.Where(listed.Contains).ToList(); listed = [.. first, .. listed.Except(first)]; }
        return [.. listed.Select(key =>
        {
            var choice = Find(choices, key)?.Copy() ?? new DeviceChoice { Key = key };
            if (all.FirstOrDefault(device => device.Key == key) is { } device)
            {
                choice.Name = device.Name; choice.Kind = device.Kind;
                if (ReadSwitchable(device.Source)) choice.Hardware = device.Hardware ?? choice.Hardware;
                else { choice.Hardware = null; choice.Read = true; }
            }
            return choice;
        })];
    }
}

public static partial class Devices
{
    public const int DefaultLowPercent = 15, DefaultWarningPercent = 25;
    public static readonly IReadOnlyList<int> LowChoices = [5, 10, 15, 20, 25, 30];
    public static readonly IReadOnlyList<int> WarningChoices = [10, 15, 20, 25, 30, 35, 40, 50];

    public static MemoryLevel Level(int? percent, bool charging, int warning, int low)
        => percent is not { } p || charging ? MemoryLevel.Normal : p <= low ? MemoryLevel.Critical : p <= warning ? MemoryLevel.Elevated : MemoryLevel.Normal;

    public static int Clamp(int percent) => Math.Clamp(percent, 0, 100);

    public static DeviceKind Kind(string? category, int? appearance, string? name)
    {
        if (category is { Length: > 0 })
        {
            if (category.Contains("Communication.Phone", StringComparison.OrdinalIgnoreCase)) return DeviceKind.Phone;
            if (category.Contains("Mouse", StringComparison.OrdinalIgnoreCase) || category.Contains("Pointing", StringComparison.OrdinalIgnoreCase)) return DeviceKind.Mouse;
            if (category.Contains("Keyboard", StringComparison.OrdinalIgnoreCase)) return DeviceKind.Keyboard;
            if (category.Contains("Gaming", StringComparison.OrdinalIgnoreCase) || category.Contains("Gamepad", StringComparison.OrdinalIgnoreCase)) return DeviceKind.Controller;
            if (category.Contains("Pen", StringComparison.OrdinalIgnoreCase) || category.Contains("Digitizer", StringComparison.OrdinalIgnoreCase)) return DeviceKind.Pen;
            if (category.Contains("Speaker", StringComparison.OrdinalIgnoreCase)) return DeviceKind.Speaker;
            if (category.Contains("Head", StringComparison.OrdinalIgnoreCase) || category.Contains("Audio", StringComparison.OrdinalIgnoreCase))
                return Named(name) is DeviceKind.Earbuds ? DeviceKind.Earbuds : DeviceKind.Headphones;
        }
        if (appearance is { } a && Appearance(a) is { } byAppearance) return byAppearance == DeviceKind.Headphones && Named(name) == DeviceKind.Earbuds ? DeviceKind.Earbuds : byAppearance;
        return Named(name) ?? DeviceKind.Other;
    }

    public static DeviceKind? Appearance(int appearance) => (appearance >> 6) switch
    {
        0x001 => DeviceKind.Phone,
        0x00F => appearance switch { 0x03C1 => DeviceKind.Keyboard, 0x03C2 => DeviceKind.Mouse, 0x03C3 or 0x03C4 => DeviceKind.Controller, 0x03C5 or 0x03C7 => DeviceKind.Pen, _ => null },
        0x025 => appearance == 0x0941 ? DeviceKind.Earbuds : DeviceKind.Headphones,
        0x021 => DeviceKind.Speaker,
        _ => null
    };

    private static readonly (string Word, DeviceKind Kind)[] Words =
    [
        ("airpods", DeviceKind.Earbuds), ("buds", DeviceKind.Earbuds), ("earbud", DeviceKind.Earbuds), ("enco", DeviceKind.Earbuds), ("freebuds", DeviceKind.Earbuds),
        ("耳塞", DeviceKind.Earbuds), ("真无线", DeviceKind.Earbuds), ("tws", DeviceKind.Earbuds), ("powerbeats", DeviceKind.Earbuds), ("wf-", DeviceKind.Earbuds),
        ("headset", DeviceKind.Headphones), ("headphone", DeviceKind.Headphones), ("耳机", DeviceKind.Headphones), ("wh-", DeviceKind.Headphones), ("arctis", DeviceKind.Headphones),
        ("cloud", DeviceKind.Headphones), ("bose", DeviceKind.Headphones), (" qc", DeviceKind.Headphones), ("void", DeviceKind.Headphones), ("kraken", DeviceKind.Headphones),
        ("keyboard", DeviceKind.Keyboard), ("键盘", DeviceKind.Keyboard), ("kbd", DeviceKind.Keyboard), (" keys", DeviceKind.Keyboard),
        ("blackwidow", DeviceKind.Keyboard), ("deathstalker", DeviceKind.Keyboard),
        ("mouse", DeviceKind.Mouse), ("鼠标", DeviceKind.Mouse), ("trackball", DeviceKind.Mouse), ("mx master", DeviceKind.Mouse), ("mx anywhere", DeviceKind.Mouse),
        ("blackshark", DeviceKind.Headphones), ("barracuda", DeviceKind.Headphones), ("g733", DeviceKind.Headphones),
        ("controller", DeviceKind.Controller), ("gamepad", DeviceKind.Controller), ("手柄", DeviceKind.Controller), ("dualsense", DeviceKind.Controller),
        ("dualshock", DeviceKind.Controller), ("xbox", DeviceKind.Controller), ("joy-con", DeviceKind.Controller), ("pro controller", DeviceKind.Controller),
        (" pen ", DeviceKind.Pen), ("手写笔", DeviceKind.Pen), ("触控笔", DeviceKind.Pen), ("stylus", DeviceKind.Pen), ("pencil", DeviceKind.Pen),
        ("speaker", DeviceKind.Speaker), ("音箱", DeviceKind.Speaker), ("soundlink", DeviceKind.Speaker), ("jbl flip", DeviceKind.Speaker), ("jbl charge", DeviceKind.Speaker),
    ];

    public static DeviceKind? Named(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var lower = " " + name.ToLowerInvariant() + " ";
        foreach (var (word, kind) in Words) if (lower.Contains(word, StringComparison.Ordinal)) return kind;
        return null;
    }

    public static int Rank(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => 0, DeviceKind.Keyboard => 1, DeviceKind.Headphones => 2, DeviceKind.Earbuds => 3, DeviceKind.Controller => 4, DeviceKind.Pen => 5,
        DeviceKind.Speaker => 6, DeviceKind.Phone => 7, _ => 8
    };

    public static string KindName(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => Loc.S("devices.mouse"), DeviceKind.Keyboard => Loc.S("devices.keyboard"), DeviceKind.Headphones => Loc.S("devices.headphones"),
        DeviceKind.Earbuds => Loc.S("devices.earbuds"), DeviceKind.Controller => Loc.S("devices.controller"), DeviceKind.Pen => Loc.S("devices.pen"),
        DeviceKind.Speaker => Loc.S("devices.speaker"), DeviceKind.Phone => Loc.S("common.phone"), _ => Loc.S("devices.device")
    };

    public static string SourceName(DeviceSource source) => source switch
    {
        DeviceSource.PhoneLink => Loc.S("devices.phone_link"),
        DeviceSource.Logitech => Loc.S("devices.logitech_receiver"), DeviceSource.Razer => "Razer", DeviceSource.SteelSeries => "SteelSeries",
        DeviceSource.HyperX => "HyperX", DeviceSource.Sony => "PlayStation", DeviceSource.Gatt => Loc.S("devices.bluetooth_battery_service"),
        DeviceSource.Gaming => Loc.S("devices.game_controller"), DeviceSource.Hid => Loc.S("devices.hid_battery"), DeviceSource.Apple => Loc.S("devices.apple_broadcast"),
        DeviceSource.EncoDeck => "EncoDeck",
        _ => Loc.S("devices.bluetooth")
    };

    public static string PartName(BatteryPart part) => part switch { BatteryPart.Left => Loc.S("devices.l"), BatteryPart.Right => Loc.S("devices.r"), _ => Loc.S("devices.case") };

    public static string Figure(int? percent) => percent is { } p ? Clamp(p).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%" : "—";

    public static IComparer<DeviceBattery> Order { get; } = Comparer<DeviceBattery>.Create((a, b) =>
    {
        int c = Rank(a.Kind).CompareTo(Rank(b.Kind));
        if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
    });

    [GeneratedRegex(@"VID[&_][0-9A-Fa-f]*?([0-9A-Fa-f]{4})[_&]PID[&_]([0-9A-Fa-f]{4})")]
    private static partial Regex HardwareRegex();

    [GeneratedRegex(@"([0-9A-Fa-f]{2}(?::[0-9A-Fa-f]{2}){5})(?![0-9A-Fa-f:])")]
    private static partial Regex ColonAddressRegex();

    [GeneratedRegex(@"(?<=[_&\\])([0-9A-Fa-f]{12})(?![0-9A-Fa-f])")]
    private static partial Regex HexAddressRegex();

    public static string? HardwareIn(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var match = HardwareRegex().Match(id);
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() + ":" + match.Groups[2].Value.ToUpperInvariant() : null;
    }
    public static string Hardware(int vendor, int product) => $"{vendor & 0xFFFF:X4}:{product & 0xFFFF:X4}";

    public static string? AddressIn(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var colon = ColonAddressRegex().Matches(id);
        if (colon.Count > 0) return colon[^1].Groups[1].Value.Replace(":", "", StringComparison.Ordinal).ToUpperInvariant();
        var runs = HexAddressRegex().Matches(id);
        return runs.Count > 0 ? runs[^1].Groups[1].Value.ToUpperInvariant() : null;
    }

    public static bool LowEnergyNode(string id) => id.StartsWith("BTHLE", StringComparison.OrdinalIgnoreCase);

    public static int? BluetoothLevel(IEnumerable<(string NodeId, int? Level)> nodes, bool? classic, bool? lowEnergy)
    {
        int? unknown = null;
        foreach (var (id, level) in nodes)
        {
            if (level is null) continue;
            bool? connected = LowEnergyNode(id) ? lowEnergy : classic;
            if (connected == true) return level;
            if (connected is null) unknown ??= level;
        }
        return unknown;
    }

    private static readonly string[] PhoneSuffixes = ["5g", "4g", "lte", "5ge", "nr", "dualsim", "双卡", "双卡双待"];

    public static bool SamePhone(string? a, string? b)
    {
        var left = PhoneName(a); var right = PhoneName(b);
        if (left.Length == 0 || right.Length == 0) return false;
        if (left == right) return true;
        var (shorter, longer) = left.Length <= right.Length ? (left, right) : (right, left);
        return shorter.Length >= 6 && longer.StartsWith(shorter, StringComparison.Ordinal)
            && PhoneSuffixes.Contains(longer[shorter.Length..], StringComparer.Ordinal);
    }
    private static string PhoneName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var builder = new System.Text.StringBuilder(name.Length);
        foreach (var c in name) if (char.IsLetterOrDigit(c)) builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }

    internal static string PhoneIdentity(string? name)
    {
        var key = PhoneName(name);
        foreach (var suffix in PhoneSuffixes)
            if (key.Length > suffix.Length && key.EndsWith(suffix, StringComparison.Ordinal)) return key[..^suffix.Length];
        return key;
    }
}

public sealed class DeviceRoster
{
    private readonly Dictionary<DeviceSource, IReadOnlyList<DeviceBattery>> _sources = [];
    private readonly Dictionary<string, string> _addresses = new(StringComparer.Ordinal);
    public IReadOnlyList<DeviceBattery> All { get; private set; } = [];
    public IReadOnlyDictionary<string, DeviceKind>? Told { get; set; }

    public bool Set(DeviceSource source, IReadOnlyList<DeviceBattery> devices)
    {
        if (devices.Count == 0) _sources.Remove(source); else _sources[source] = devices;
        var merged = Merge(_sources.Values.SelectMany(list => list), _addresses, Told);
        bool changed = merged.Count != All.Count || merged.Where((device, i) => !device.Same(All[i])).Any();
        All = merged;
        return changed;
    }

    public void Clear() { _sources.Clear(); All = []; }

    public IReadOnlyList<DeviceBattery> Of(DeviceSource source) => _sources.TryGetValue(source, out var list) ? list : [];

    public static List<DeviceBattery> Merge(IEnumerable<DeviceBattery> devices, IDictionary<string, string>? seen = null, IReadOnlyDictionary<string, DeviceKind>? told = null)
    {
        var list = devices.ToList();
        var linked = list.Where(device => device.Source == DeviceSource.PhoneLink && device.Kind == DeviceKind.Phone).ToList();
        if (linked.Count > 0)
        {
            var dropped = new HashSet<DeviceBattery>(ReferenceEqualityComparer.Instance);
            var carries = new Dictionary<DeviceBattery, string>(ReferenceEqualityComparer.Instance);
            foreach (var phone in linked)
            {
                var candidates = list.Where(device => device.Source == DeviceSource.Bluetooth && device.Kind == DeviceKind.Phone
                    && device.Address is not null && Devices.SamePhone(phone.Name, device.Name)).ToList();
                if (candidates.Select(device => device.Address).Distinct(StringComparer.Ordinal).Count() > 1
                    || linked.Count(other => Devices.SamePhone(phone.Name, other.Name)) > 1)
                {
                    seen?.Remove(Devices.PhoneIdentity(phone.Name));
                    continue;
                }
                var bluetooth = candidates.FirstOrDefault();
                foreach (var candidate in candidates) dropped.Add(candidate);
                if ((bluetooth?.Address ?? Seen(seen, Devices.PhoneIdentity(phone.Name))) is not { } address) continue;
                carries[phone] = address;
                if (seen is not null) seen[Devices.PhoneIdentity(phone.Name)] = address;
            }
            if (dropped.Count > 0)
                list = list.Where(device => !dropped.Contains(device)).ToList();
            if (carries.Count > 0)
                list = list.Select(device => carries.TryGetValue(device, out var address) ? device with { Address = address } : device).ToList();
        }
        var parent = Enumerable.Range(0, list.Count).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[b] = a; }
        static string? AddressOf(DeviceBattery device) => device.Address ?? (device.Key.StartsWith("bt:", StringComparison.Ordinal) ? device.Key[3..] : null);
        var byIdentity = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < list.Count; i++)
            foreach (var identity in new[] { "key:" + list[i].Key, AddressOf(list[i]) is { } address ? "bt:" + address : null })
                if (identity is not null) { if (byIdentity.TryGetValue(identity, out var other)) Join(other, i); else byIdentity[identity] = i; }
        var withAddress = list.Select((device, i) => (device, i)).Where(entry => AddressOf(entry.device) is not null && entry.device.Hardware is not null && entry.device.Kind == DeviceKind.Controller).ToList();
        var without = list.Select((device, i) => (device, i)).Where(entry => AddressOf(entry.device) is null && entry.device.Hardware is not null && entry.device.Kind == DeviceKind.Controller).ToList();
        foreach (var hardware in without.Select(entry => entry.device.Hardware!).Distinct())
        {
            var ours = without.Where(entry => entry.device.Hardware == hardware).Select(entry => Find(entry.i)).Distinct().ToList();
            var theirs = withAddress.Where(entry => entry.device.Hardware == hardware).Select(entry => Find(entry.i)).Distinct().ToList();
            if (ours.Count == 1 && theirs.Count == 1) Join(theirs[0], ours[0]);
        }
        var result = new List<DeviceBattery>();
        foreach (var group in list.Select((device, i) => (device, i)).GroupBy(entry => Find(entry.i), entry => entry.device))
        {
            var ranked = group.OrderBy(device => device.Percent is null && device.Parts.Count == 0 ? 1 : 0).ThenBy(Rank).ToList();
            var best = ranked[0];
            string key = group.Select(AddressOf).FirstOrDefault(address => address is not null) is { } address ? "bt:" + address : best.Key;
            var kind = told is not null && told.TryGetValue(key, out var model) ? model
                : best.Kind != DeviceKind.Other ? best.Kind : group.Select(device => device.Kind).FirstOrDefault(kind => kind != DeviceKind.Other, DeviceKind.Other);
            bool charging = best.Charging || group.Any(device => device.Charging && (device.Percent is not null
                || device is { Source: DeviceSource.Hid, Earlier: false, Asleep: false }));
            result.Add(best with { Key = key, Kind = kind, Charging = charging });
        }
        result.Sort(Devices.Order);
        return result;
    }

    private static int Rank(DeviceBattery device)
        => device is { Source: DeviceSource.Gaming, Accuracy: BatteryAccuracy.Steps } ? int.MaxValue : (int)device.Source;

    public static IReadOnlyList<DeviceBattery> WithEarlier(IReadOnlyList<DeviceBattery> now, IReadOnlyList<DeviceBattery> earlier)
    {
        var read = now.Where(device => device.Lowest is not null).Select(device => device.Key).ToHashSet(StringComparer.Ordinal);
        var standIns = new Dictionary<string, DeviceBattery>(StringComparer.Ordinal);
        foreach (var device in earlier)
            if (device.Lowest is not null && !read.Contains(device.Key)) standIns.TryAdd(device.Key, device with { Earlier = true });
        if (standIns.Count == 0) return now;
        var result = now.Where(device => !standIns.ContainsKey(device.Key)).Concat(standIns.Values).ToList();
        result.Sort(Devices.Order);
        return result;
    }

    private static string? Seen(IDictionary<string, string>? seen, string identity)
        => seen is not null && seen.TryGetValue(identity, out var address) ? address : null;
}

public enum DevicesForm { Tiles, Single, List }

public sealed record DeviceTileStep(double Ring, double Stroke, double Icon, double Gap, double Figure, double FigureLine, double Unit,
    double Name, double NameLine, double Detail, double DetailLine, double MinWidth, double MaxWidth, double Spacing)
{
    public const double NameGap = 2;
    public double Height => Ring + Gap + FigureLine + NameGap + NameLine + DetailLine;
}

public sealed record DeviceSingleStep(double Ring, double Stroke, double Icon, double Gap, double Figure, double FigureLine, double Unit,
    double Name, double NameLine, double Detail, double DetailLine)
{
    public const double TextWidth = 180, MinimumText = 110;
}

public sealed record DevicesLayout(DevicesForm Form, int Step, int Rows)
{
    public const double Margin = 12, Hysteresis = 12, ListRow = 38, ListGap = 24, ListColumn = 180;
    public static readonly DeviceTileStep[] Tiles =
    [
        new(88, 6, 36, 12, 26, 30, 13, 13.5, 18, 11.5, 16, 132, 176, 20),
        new(72, 5, 30, 10, 22, 26, 11.5, 12.5, 17, 11, 15, 112, 150, 16),
        new(60, 4.5, 26, 9, 20, 24, 11, 12, 16, 10.5, 14, 96, 128, 12),
        new(40, 3.5, 17, 5, 16, 18, 10, 11.5, 14, 0, 0, 80, 96, 8),
    ];
    public static readonly DeviceSingleStep[] Singles =
    [
        new(132, 10, 52, 28, 44, 50, 16, 15, 20, 12, 17),
        new(104, 8, 40, 24, 36, 42, 14, 13.5, 18, 11, 16),
        new(72, 6, 28, 20, 28, 34, 12, 12.5, 17, 11, 15),
    ];
    public DeviceTileStep Tile => Tiles[Math.Clamp(Step, 0, Tiles.Length - 1)];
    public DeviceSingleStep Single => Singles[Math.Clamp(Step, 0, Singles.Length - 1)];

    public static DevicesLayout For(double width, double height, int devices, DevicesLayout? previous)
    {
        width = double.IsFinite(width) ? Math.Max(0, width) : 0;
        height = double.IsFinite(height) ? Math.Max(0, height) : 0;
        var next = Fit(width, height, devices);
        if (previous is null || next == previous) return next;
        foreach (double dw in new[] { 0, -Hysteresis, Hysteresis })
            foreach (double dh in new[] { 0, -Hysteresis, Hysteresis })
                if (Fit(width + dw, height + dh, devices) == previous) return previous;
        return next;
    }

    private static DevicesLayout Fit(double width, double height, int devices)
    {
        if (devices == 1)
            for (int i = 0; i < Singles.Length; i++)
                if ((i == Singles.Length - 1 ? Singles[i].Ring + Margin : Singles[i].Ring * 1.36) <= height
                    && Singles[i].Ring + Singles[i].Gap + DeviceSingleStep.MinimumText <= width) return new(DevicesForm.Single, i, 1);
        int count = Math.Max(1, devices);
        for (int i = 0; i < Tiles.Length; i++)
            for (int rows = 1; rows <= Math.Min(2, count); rows++)
                if (Fits(Tiles[i], rows, count, width, height)) return new(DevicesForm.Tiles, i, rows);
        return new(DevicesForm.List, 0, 1);
    }

    private static bool Fits(DeviceTileStep step, int rows, int devices, double width, double height)
    {
        int columns = (devices + rows - 1) / rows;
        double tile = Math.Min(step.MaxWidth, (width - (columns - 1) * step.Spacing) / columns);
        return tile >= step.MinWidth && rows * step.Height + (rows - 1) * step.Spacing + Margin <= height;
    }

    public int Columns(int devices, double width) => Form switch
    {
        DevicesForm.Tiles => (Math.Max(1, devices) + Rows - 1) / Rows,
        DevicesForm.List => Math.Clamp((int)Math.Floor((width + ListGap) / (ListColumn + ListGap)), 1, 4),
        _ => 1
    };

    public double ListHeight(int devices, double width) => Math.Ceiling(devices / (double)Columns(devices, width)) * ListRow;

    public (double X, double Y, double Width, double Height) Place(int index, int devices, double width, double height)
    {
        devices = Math.Max(1, devices);
        switch (Form)
        {
            case DevicesForm.Single:
            {
                var s = Single;
                double text = Math.Min(DeviceSingleStep.TextWidth, Math.Max(0, width - s.Ring - s.Gap)), whole = s.Ring + s.Gap + text;
                return (Math.Round((width - whole) / 2), Math.Round((height - s.Ring) / 2), whole, s.Ring);
            }
            case DevicesForm.List:
            {
                int columns = Columns(devices, width);
                double column = Math.Floor((width - (columns - 1) * ListGap) / columns);
                return (Math.Round(index % columns * (column + ListGap)), index / columns * ListRow, column, ListRow);
            }
            default:
            {
                var t = Tile;
                int columns = Columns(devices, width), rows = (devices + columns - 1) / columns, row = index / columns;
                double tile = Math.Floor(Math.Min(t.MaxWidth, (width - (columns - 1) * t.Spacing) / columns));
                int inRow = row == rows - 1 ? devices - row * columns : columns;
                double left = (width - inRow * tile - (inRow - 1) * t.Spacing) / 2, top = (height - rows * t.Height - (rows - 1) * t.Spacing) / 2;
                return (Math.Round(left + index % columns * (tile + t.Spacing)), Math.Round(top + row * (t.Height + t.Spacing)), tile, t.Height);
            }
        }
    }
}
