namespace EdgeBar.Core;

public static class MonitorSpeech
{
    public static string StripTotal(bool download, double? total, TrafficPeriod period) => total is { } bytes
        ? (download ? Loc.S("monitorspeech.downloaded") : Loc.S("monitorspeech.uploaded")) + MonitorFormat.Total(bytes).Text
            + (TrafficPeriods.Name(period) is var name ? Loc.S("common.text_2", name) : "")
        : "";

    public static string GpuBlock(double? usage, double? vram, string note, string action)
    {
        string head = Loc.S("monitorspeech.gpu_block");
        string body = usage is { } used
            ? Loc.S("monitorspeech.usage") + MonitorFormat.Percent(used) + "%" + (vram is { } memory ? Loc.S("monitorspeech.vram") + MonitorFormat.Percent(memory) + "%" : "")
            : note.Length > 0 ? note : Loc.S("common.no_reading");
        return head + body + (action.Length > 0 ? Loc.S("common.text_5") + action : "");
    }

    public static string StripGpu(double usage, double? vram) =>
        "GPU " + MonitorFormat.Percent(usage) + "%" + (vram is { } memory ? Loc.S("monitorspeech.vram_2") + MonitorFormat.Percent(memory) + "%" : "");
}
