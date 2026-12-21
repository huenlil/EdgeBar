namespace EdgeBar.Core;

public enum RenderAdapters
{
    Discrete = 0,
    SharedMemory = 1,
    Mixed = 2,
    Unknown = 3,
}

public static class RenderPath
{
    public static RenderAdapters Classify(IEnumerable<bool?> sharesMemory)
    {
        bool shared = false, own = false;
        foreach (var adapter in sharesMemory)
        {
            if (adapter is null) return RenderAdapters.Unknown;
            if (adapter.Value) shared = true; else own = true;
        }
        return (shared, own) switch
        {
            (true, false) => RenderAdapters.SharedMemory,
            (false, true) => RenderAdapters.Discrete,
            (true, true) => RenderAdapters.Mixed,
            _ => RenderAdapters.Unknown,
        };
    }

    public static bool Software(RenderAdapters adapters) => adapters == RenderAdapters.SharedMemory;
}
