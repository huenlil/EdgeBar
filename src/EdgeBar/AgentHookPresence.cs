using System.Windows.Threading;
using EdgeBar.Core.Agents;
using EdgeBar.Native;

namespace EdgeBar;

internal static class AgentHookPresence
{
    private static bool s_present, s_checking;

    public static bool Present => s_present;
    public static event Action? Changed;

    public static void Refresh(IReadOnlyList<string> found, Dispatcher dispatcher)
    {
        if (s_checking) return;
        var harnesses = found.Select(AgentHarnesses.Find).OfType<AgentHarness>().ToList();
        if (harnesses.Count == 0) { Set(false); return; }
        s_checking = true;
        string cliPath = EdgeBarCommand.HookFile;
        Task.Run(() =>
        {
            var paths = AgentPaths.Current();
            return harnesses.Any(harness => AgentHookFiles.State(harness, paths, cliPath) is HookState.Installed or HookState.Outdated);
        }).ContinueWith(task => dispatcher.BeginInvoke(() =>
        {
            s_checking = false;
            if (task.IsCompletedSuccessfully) Set(task.Result);
        }), TaskScheduler.Default);
    }

    private static void Set(bool present)
    {
        if (s_present == present) return;
        s_present = present;
        Changed?.Invoke();
    }
}
