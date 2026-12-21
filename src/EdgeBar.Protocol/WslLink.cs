namespace EdgeBar.Protocol;

public static class WslLink
{
    public static readonly TimeSpan AgentReplyWait = TimeSpan.FromSeconds(8), CliReplyWait = TimeSpan.FromSeconds(12);
    public static readonly TimeSpan ResultSlack = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan SocketCheck = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan BusCheck = TimeSpan.FromSeconds(3);

    public const int IdleExitCode = 75;
    public static readonly TimeSpan IdleCheck = TimeSpan.FromMinutes(1), IdleLimit = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan IdleRestart = TimeSpan.FromMinutes(30);

    public static bool StartAfterIdle(bool running, TimeSpan sinceIdle) => running && sinceIdle >= IdleRestart;

    public const string QuickVariable = "EDGEBAR_NOTIFY_QUICK";

    public static int HelperPipeWait(string? quick) => quick == "1" ? 400 : 2000;

    public static void MarkQuick(IDictionary<string, string?> environment)
    {
        environment[QuickVariable] = "1";
        var names = environment.TryGetValue("WSLENV", out var listed) && !string.IsNullOrEmpty(listed) ? listed.Split(':').ToList() : [];
        if (names.Any(name => name.Split('/')[0] == QuickVariable)) return;
        names.Add(QuickVariable);
        environment["WSLENV"] = string.Join(':', names);
    }

    public static readonly string[] OutputVariables = ["WSL_UTF8"];

    public static void ClearOutputVariables(IDictionary<string, string?> environment)
    {
        foreach (var name in environment.Keys.Where(key => OutputVariables.Contains(key, StringComparer.OrdinalIgnoreCase)).ToList())
            environment.Remove(name);
    }

    public static async Task<T?> AcceptWhileThereAsync<T>(Func<CancellationToken, Task<T>> accept, Func<bool> there, TimeSpan check, CancellationToken token) where T : class
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var next = accept(stop.Token);
        while (true)
        {
            Task done;
            using (var pause = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                done = await Task.WhenAny(next, Task.Delay(check, pause.Token));
                pause.Cancel();
            }
            if (done == next) return await next;
            token.ThrowIfCancellationRequested();
            if (there()) continue;
            stop.Cancel();
            try { return await next; }
            catch (OperationCanceledException) { return null; }
        }
    }
}

public sealed record LinuxProcess(int Pid, int ParentPid, uint UserId, string Name);

public static class WslIdle
{
    private static readonly string[] Plumbing = ["systemd", "(sd-pam)", "dbus-daemon", "dbus-broker", "dbus-broker-lau", "init", "SessionLeader", "plan9", "init-watcher"];

    public static bool Busy(IEnumerable<LinuxProcess> processes, int self, uint uid)
    {
        var all = processes.ToList();
        var parents = all.GroupBy(process => process.Pid).ToDictionary(group => group.Key, group => group.First().ParentPid);
        return all.Any(process => process.UserId == uid && process.Pid != 1 && !IsPlumbing(process.Name) && !From(process.Pid, self, parents));
    }

    private static bool IsPlumbing(string name)
        => Plumbing.Contains(name, StringComparer.Ordinal) || name.StartsWith("Relay(", StringComparison.Ordinal) || name.StartsWith("init-", StringComparison.Ordinal);

    private static bool From(int pid, int self, Dictionary<int, int> parents)
    {
        for (int hops = 0; hops < 64 && pid > 1; hops++)
        {
            if (pid == self) return true;
            if (!parents.TryGetValue(pid, out pid)) return false;
        }
        return false;
    }

    public static LinuxProcess? Parse(int pid, string status)
    {
        string? name = null;
        int? parent = null;
        uint? uid = null;
        foreach (var line in status.Split('\n'))
        {
            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            var value = line[(colon + 1)..].Trim();
            switch (line[..colon])
            {
                case "Name": name = value; break;
                case "PPid" when int.TryParse(value, out var p): parent = p; break;
                case "Uid" when uint.TryParse(value.Split('\t', ' ')[0], out var u): uid = u; break;
            }
        }
        return name is not null && parent is not null && uid is not null ? new(pid, parent.Value, uid.Value, name) : null;
    }
}

// Counts how long the distribution has been idle from the agent's checks; Due once it was idle at every check for Limit.
// A limit of zero or less never ends the agent.
public sealed class IdleClock(TimeSpan limit)
{
    private DateTimeOffset? _since;

    public bool Due(bool busy, DateTimeOffset now)
    {
        if (busy || limit <= TimeSpan.Zero) { _since = null; return false; }
        _since ??= now;
        return now - _since.Value >= limit;
    }
}

public sealed class RetryBackoff
{
    public static readonly TimeSpan Initial = TimeSpan.FromSeconds(5), Longest = TimeSpan.FromMinutes(2), Stable = TimeSpan.FromSeconds(60);
    private TimeSpan _next = Initial;

    public TimeSpan Next()
    {
        var wait = _next;
        _next = TimeSpan.FromTicks(Math.Min(Longest.Ticks, _next.Ticks * 2));
        return wait;
    }

    public void Ran(TimeSpan uptime) { if (uptime >= Stable) _next = Initial; }
}
