using System.Text.Json.Serialization;
using EdgeBar.Protocol;

namespace EdgeBar.Core.Agents;

public enum AgentState { Started, Working, Approval, Question, Done, Idle, Ended }

public sealed record AgentSession(string Harness, string Name, string Id, AgentState State, string Project, string Prompt, string Message,
    DateTimeOffset StartedAt, DateTimeOffset UpdatedAt)
{
    [JsonIgnore] public string Key => Harness + "\u0001" + Id;
    public DateTimeOffset Since { get; init; } = UpdatedAt;
    public string? Call { get; init; }
    public string? Transcript { get; init; }
    public string? Title { get; init; }
    public string? Icon { get; init; }
    public string FirstPrompt { get; init; } = "";
    // Oldest-first turns (capped at AgentSessions.TurnLimit).
    public IReadOnlyList<AgentTurn> Turns { get; init; } = [];

    [JsonIgnore] public string Shown => Title is { Length: > 0 } title ? title : FirstPrompt.Length > 0 ? FirstPrompt : Project.Length > 0 ? Project : Name;
}

public enum AgentTurnEnd { Running, Done, Stopped, Unknown }

public sealed record AgentTurn(string Prompt, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, AgentTurnEnd End, string Reply);

public sealed class AgentSessions
{
    public static readonly TimeSpan DoneFor = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan WorkingSilence = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan RecordAfter = TimeSpan.FromHours(24);
    // Turns kept of each session; the oldest go first. Sessions have no limit: one leaves when it ends or is silent too long.
    public const int TurnLimit = 20;

    private readonly Dictionary<string, AgentSession> _sessions = new(StringComparer.Ordinal);

    public IReadOnlyList<AgentSession> All => [.. _sessions.Values.OrderBy(s => Rank(s.State)).ThenByDescending(s => s.UpdatedAt)];

    public IReadOnlyList<AgentSession> Active(DateTimeOffset now) => [.. All.Where(s => s.State is AgentState.Approval or AgentState.Question or AgentState.Working
        || s.State == AgentState.Done && now - s.UpdatedAt < DoneFor)];

    public static int Rank(AgentState state) => state switch
    {
        AgentState.Approval or AgentState.Question => 0, AgentState.Working => 1, AgentState.Done => 2, AgentState.Started or AgentState.Idle => 3, _ => 4
    };

    public static AgentState? Parse(string? state) => state switch
    {
        AgentSessionStates.Started => AgentState.Started, AgentSessionStates.Working => AgentState.Working, AgentSessionStates.Approval => AgentState.Approval,
        AgentSessionStates.Question => AgentState.Question, AgentSessionStates.Done => AgentState.Done, AgentSessionStates.Idle => AgentState.Idle,
        AgentSessionStates.Ended => AgentState.Ended, _ => null
    };

    public int Count => _sessions.Count;
    public AgentSession? Find(string key) => _sessions.GetValueOrDefault(key);
    public AgentSession? Find(string harness, string id) => Find(harness + "\u0001" + id);

    public bool Apply(NoticeMessage message, DateTimeOffset now)
    {
        if (message.Type != NoticeTypes.Agent || Parse(message.State) is not { } state || string.IsNullOrWhiteSpace(message.AppId) || string.IsNullOrWhiteSpace(message.Session)) return false;
        string harness = message.AppId.Trim(), id = message.Session.Trim(), key = harness + "\u0001" + id;
        _sessions.TryGetValue(key, out var before);
        if (state == AgentState.Ended)
        {
            if (before is null || before.State == AgentState.Ended) return false;
            state = AgentState.Idle;
        }
        string Text(string? text, string kept) => string.IsNullOrWhiteSpace(text) ? kept : NoticeProtocol.Clean(text, singleLine: true).Trim();
        string? icon = message.HideIcon == true ? null : string.IsNullOrWhiteSpace(message.Icon) ? before?.Icon : message.Icon.Trim();
        bool fresh = state == AgentState.Working && message.Title is { Length: > 0 };
        if (!fresh && state == AgentState.Working && before is { State: AgentState.Approval or AgentState.Question, Call: { Length: > 0 } pending }
            && message.Call is { Length: > 0 } call && call != pending)
        {
            _sessions[key] = before with { UpdatedAt = now, Icon = icon };
            return before.Icon != icon;
        }
        if (state == AgentState.Started && before is not null && before.State != AgentState.Ended)
        {
            if (before.State is AgentState.Working or AgentState.Approval or AgentState.Question) _sessions[key] = before with { UpdatedAt = now };
            return Iconed(harness, id, icon);
        }
        if (state == AgentState.Idle && before?.State == AgentState.Done) return Iconed(harness, id, icon);
        var session = new AgentSession(harness, Text(message.AppName, before?.Name ?? harness), id, state,
            Text(message.Context, before?.Project ?? ""), Text(message.Title, before?.Prompt ?? ""), fresh ? Text(message.Body, "") : Text(message.Body, before?.Message ?? ""),
            before?.StartedAt ?? now, now)
        {
            Since = before is not null && !fresh && (state is AgentState.Approval or AgentState.Question
                || before.State is AgentState.Working or AgentState.Approval or AgentState.Question) ? before.Since : now,
            Call = state is AgentState.Approval or AgentState.Question && !string.IsNullOrWhiteSpace(message.Call) ? message.Call : null,
            Transcript = string.IsNullOrWhiteSpace(message.Transcript) ? before?.Transcript : message.Transcript,
            Title = before?.Title,
            Icon = icon,
            FirstPrompt = before?.FirstPrompt is { Length: > 0 } first ? first : fresh ? Text(message.Title, "") : ""
        };
        session = session with { Turns = Turned(before, session, state, fresh, now) };
        _sessions[key] = session;
        return before is null || before with { UpdatedAt = now } != session;
    }

    private static IReadOnlyList<AgentTurn> Turned(AgentSession? before, AgentSession session, AgentState state, bool fresh, DateTimeOffset now)
    {
        var turns = before?.Turns ?? [];
        var open = turns.Count > 0 && turns[^1].End == AgentTurnEnd.Running ? turns[^1] : null;
        List<AgentTurn>? next = null;
        void Close(AgentTurnEnd end, string reply) { next ??= [.. turns]; next[^1] = open! with { EndedAt = now, End = end, Reply = reply }; open = null; }
        void Open(string prompt, DateTimeOffset at) { next ??= [.. turns]; next.Add(open = new AgentTurn(prompt, at, null, AgentTurnEnd.Running, "")); }
        if (fresh)
        {
            if (open is not null) Close(AgentTurnEnd.Done, open.Reply);
            Open(session.Prompt, now);
        }
        else if (state is AgentState.Working or AgentState.Approval or AgentState.Question)
        {
            if (open is null) Open(session.Prompt, session.Since);
        }
        else if (state == AgentState.Done)
        {
            if (open is null) Open(session.Prompt, before?.Since ?? now);
            Close(AgentTurnEnd.Done, session.Message);
        }
        else if (state == AgentState.Idle && open is not null) Close(AgentTurnEnd.Stopped, before?.Message ?? "");
        if (next is null) return turns;
        if (next.Count > TurnLimit) next.RemoveRange(0, next.Count - TurnLimit);
        return next;
    }

    public bool Titled(string harness, string id, string? title)
    {
        string key = harness + "\u0001" + id;
        title = string.IsNullOrWhiteSpace(title) ? null : NoticeProtocol.Clean(title, singleLine: true).Trim();
        if (!_sessions.TryGetValue(key, out var session) || session.Title == title || title is null) return false;
        _sessions[key] = session with { Title = title };
        return true;
    }

    public bool Iconed(string harness, string id, string? icon)
    {
        string key = harness + "\u0001" + id;
        if (!_sessions.TryGetValue(key, out var session) || session.Icon == icon) return false;
        _sessions[key] = session with { Icon = icon };
        return true;
    }

    public string? LastIcon(string harness)
        => _sessions.Values.Where(s => s.Harness == harness && s.Icon is not null).OrderByDescending(s => s.UpdatedAt).FirstOrDefault()?.Icon;

    public bool Prompted(string harness, string id, string? prompt)
    {
        string key = harness + "\u0001" + id;
        prompt = string.IsNullOrWhiteSpace(prompt) ? null : NoticeProtocol.Clean(prompt, singleLine: true).Trim();
        if (prompt is null || !_sessions.TryGetValue(key, out var session) || session.Turns.Count == 0 || session.Turns[^1].Prompt.Length > 0) return false;
        if (prompt.Length > 200) prompt = prompt[..199] + "…";
        var turns = session.Turns.Take(session.Turns.Count - 1).Append(session.Turns[^1] with { Prompt = prompt }).ToList();
        _sessions[key] = session with
        {
            Turns = turns, Prompt = session.Prompt.Length > 0 ? session.Prompt : prompt, FirstPrompt = session.FirstPrompt.Length > 0 ? session.FirstPrompt : prompt
        };
        return true;
    }

    public bool Forget(string harness, string id) => _sessions.Remove(harness + "\u0001" + id);

    public bool Answered(string harness, string id, DateTimeOffset now)
    {
        string key = harness + "\u0001" + id;
        if (!_sessions.TryGetValue(key, out var session) || session.State is not (AgentState.Approval or AgentState.Question)) return false;
        _sessions[key] = session with { State = AgentState.Working, UpdatedAt = now, Call = null };
        return true;
    }

    public bool Interrupted(string harness, string id, DateTimeOffset now)
    {
        string key = harness + "\u0001" + id;
        if (!_sessions.TryGetValue(key, out var session) || session.State is not (AgentState.Working or AgentState.Approval or AgentState.Question)) return false;
        var turns = session.Turns;
        if (turns.Count > 0 && turns[^1].End == AgentTurnEnd.Running)
            turns = [.. turns.Take(turns.Count - 1), turns[^1] with { EndedAt = now, End = AgentTurnEnd.Stopped, Reply = session.Message }];
        _sessions[key] = session with { State = AgentState.Idle, UpdatedAt = now, Call = null, Turns = turns };
        return true;
    }

    public bool Age(DateTimeOffset now, TimeSpan keep)
    {
        bool changed = false;
        foreach (var session in _sessions.Values.ToList())
        {
            var silent = now - session.UpdatedAt;
            if (silent > keep) { Drop(session.Key); changed = true; }
            else if (session.State is AgentState.Working or AgentState.Approval or AgentState.Question && silent > WorkingSilence)
            {
                _sessions[session.Key] = Quieted(session);
                changed = true;
            }
            else if (session.State == AgentState.Done && silent >= DoneFor) { _sessions[session.Key] = session with { State = AgentState.Idle }; changed = true; }
            else if (session.State is AgentState.Idle or AgentState.Started && silent > RecordAfter) { _sessions[session.Key] = session with { State = AgentState.Ended }; changed = true; }
        }
        return changed;
    }

    private static AgentSession Quieted(AgentSession session)
    {
        var turns = session.Turns;
        if (turns.Count > 0 && turns[^1].End == AgentTurnEnd.Running)
            turns = [.. turns.Take(turns.Count - 1), turns[^1] with { EndedAt = session.UpdatedAt, End = AgentTurnEnd.Unknown, Reply = session.Message }];
        return session with { State = AgentState.Idle, Call = null, Turns = turns };
    }

    public bool Restore(IEnumerable<AgentSession> kept, DateTimeOffset now, TimeSpan keep)
    {
        bool changed = false;
        foreach (var saved in kept)
        {
            if (string.IsNullOrEmpty(saved.Harness) || string.IsNullOrEmpty(saved.Id) || now - saved.UpdatedAt > keep) continue;
            var turns = saved.Turns ?? [];
            if (_sessions.TryGetValue(saved.Key, out var live))
            {
                var first = live.Turns.Count > 0 ? live.Turns[0].StartedAt : live.StartedAt;
                List<AgentTurn> earlier = [.. turns.Where(t => t.StartedAt < first && t.End != AgentTurnEnd.Running)];
                if (earlier.Count == 0 && live.Title is not null && (live.Icon is not null || saved.Icon is null)) continue;
                List<AgentTurn> merged = [.. earlier, .. live.Turns];
                if (merged.Count > TurnLimit) merged.RemoveRange(0, merged.Count - TurnLimit);
                _sessions[saved.Key] = live with
                {
                    Turns = merged, StartedAt = saved.StartedAt < live.StartedAt ? saved.StartedAt : live.StartedAt, Title = live.Title ?? saved.Title, Icon = live.Icon ?? saved.Icon,
                    FirstPrompt = !string.IsNullOrEmpty(saved.FirstPrompt) ? saved.FirstPrompt : live.FirstPrompt
                };
                changed = true;
                continue;
            }
            var session = saved with { Turns = turns, Call = null, FirstPrompt = saved.FirstPrompt ?? "", Prompt = saved.Prompt ?? "", Message = saved.Message ?? "", Project = saved.Project ?? "" };
            if (session.State is AgentState.Approval or AgentState.Question) session = session with { State = AgentState.Working };
            _sessions[saved.Key] = session;
            changed = true;
        }
        return changed;
    }

    public void Clear() => _sessions.Clear();

    public bool ClearRecords()
    {
        var gone = _sessions.Values.Where(s => s.State is not (AgentState.Working or AgentState.Approval or AgentState.Question)).Select(s => s.Key).ToList();
        foreach (var key in gone) _sessions.Remove(key);
        return gone.Count > 0;
    }

    public IReadOnlyList<AgentSession> TakeDropped()
    {
        if (_dropped.Count == 0) return [];
        var dropped = _dropped.ToList();
        _dropped.Clear();
        return dropped;
    }

    private readonly List<AgentSession> _dropped = [];

    private bool Drop(string key)
    {
        if (!_sessions.Remove(key, out var session)) return false;
        _dropped.Add(session);
        return true;
    }
}

public static class AgentKeys
{
    private const string Prefix = "agent:", DonePrefix = "agent-done:", StartPrefix = "agent-start:";

    public static string For(string harness, string session) => EdgeBar.Protocol.AgentKeysWire.For(harness, session);

    public static string Start(string harness, string session) => StartPrefix + harness + ":" + session;

    public static (string Harness, string Session)? Ask(string? replaceKey) => Split(replaceKey, Prefix);
    public static (string Harness, string Session)? Done(string? replaceKey) => Split(replaceKey, DonePrefix);
    public static (string Harness, string Session)? Started(string? replaceKey) => Split(replaceKey, StartPrefix);

    public static string? Harness(string? replaceKey) => (Split(replaceKey, Prefix) ?? Split(replaceKey, DonePrefix) ?? Split(replaceKey, StartPrefix))?.Harness;

    private static (string Harness, string Session)? Split(string? replaceKey, string prefix)
    {
        if (replaceKey is null || !replaceKey.StartsWith(prefix, StringComparison.Ordinal)) return null;
        int split = replaceKey.IndexOf(':', prefix.Length);
        return split > prefix.Length && split < replaceKey.Length - 1 ? (replaceKey[prefix.Length..split], replaceKey[(split + 1)..]) : null;
    }
}
