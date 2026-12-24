namespace EdgeBar.Core;

public enum DeviceBrand { EndgameGear, Vaxee, Inphic, Epos }

public static class VendorSoftware
{
    public static DeviceBrand? BrandOf(int vendor) => vendor switch
    {
        Dongles.EndgameVendor => DeviceBrand.EndgameGear,
        Dongles.VaxeeVendor => DeviceBrand.Vaxee,
        Dongles.InphicVendor or Dongles.InphicWireless => DeviceBrand.Inphic,
        Epos.Vendor => DeviceBrand.Epos,
        _ => null
    };

    private static readonly (DeviceBrand Brand, string[] Names)[] Programs =
    [
        (DeviceBrand.EndgameGear, ["EndgameGear", "Endgame Gear", "Endgame_Gear"]),
        (DeviceBrand.Vaxee, ["VAXEE"]),
        (DeviceBrand.Inphic, Loc.AllValues("vendorsoftware.inphic")
            .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()),
        (DeviceBrand.Epos, ["EPOSGamingSuite", "EPOS Gaming Suite"]),
    ];

    public static void Note(ReadOnlySpan<char> file, ISet<DeviceBrand> running)
    {
        foreach (var (brand, names) in Programs)
        {
            if (running.Contains(brand)) continue;
            foreach (var name in names)
                if (file.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) { running.Add(brand); break; }
        }
    }

    public static HashSet<DeviceBrand> Running(IEnumerable<string> files)
    {
        var running = new HashSet<DeviceBrand>();
        foreach (var file in files) Note(file, running);
        return running;
    }
}
