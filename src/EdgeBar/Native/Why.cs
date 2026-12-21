using EdgeBar.Core;

namespace EdgeBar.Native;

internal static class Why
{
    public static string Waiting => Loc.S("why.waiting_for_a_second_reading");
    public static string NoCounters => Loc.S("why.the_system_s_performance_counters_are");
    public static string NoFrequency => Loc.S("why.the_processor_reports_no_frequency");
    public static string NoMemory => Loc.S("why.the_memory_status_could_not_be");
    public static string NoNetwork => Loc.S("why.the_network_adapters_could_not_be");
    public static string NoAdapter => Loc.S("why.no_physical_network_adapter_was_found");
    public static string NoGpu => Loc.S("why.the_graphics_driver_provides_no_gpu");
    public static string NoGpuMemory => Loc.S("why.the_graphics_driver_reports_no_memory");
    public static string NoProcesses => Loc.S("why.the_process_list_could_not_be");
}
