using System.Globalization;

namespace EdgeBar.Protocol.DBus;

public sealed record ServiceOutput(IReadOnlyList<DBusMessage> Bus, IReadOnlyList<NoticeMessage> ToEdgeBar)
{
    public static readonly ServiceOutput None = new([], []);
}

public sealed class NotificationServer(string version, Func<string>? machineId = null, string session = "server")
{
    private uint _next;
    public string Session { get; } = session;
    private readonly HashSet<uint> _open = [];
    private readonly Dictionary<uint, DateTimeOffset> _expires = [];
    public const int MaxOpen = 4096;

    public DateTimeOffset? NextExpiry => _expires.Count == 0 ? null : _expires.Values.Min();

    public ServiceOutput Handle(DBusMessage call, DateTimeOffset? now = null)
    {
        if (call.Type != DBusMessageType.MethodCall) return ServiceOutput.None;
        bool wantsReply = (call.Flags & DBusMessage.NoReplyExpected) == 0;
        if (call.Oversized)
            return wantsReply ? new([call.ErrorFor(DBusConnection.LimitsExceeded, "The message is too large for EdgeBar.")], []) : ServiceOutput.None;
        DBusMessage? reply;
        var forward = new List<NoticeMessage>();
        var bus = new List<DBusMessage>();
        try
        {
            switch ((call.Interface, call.Member))
            {
                case (FreedesktopNotifications.Interface or null, "GetCapabilities"):
                    reply = call.ReturnFor("as", FreedesktopNotifications.Capabilities.Cast<object>().ToList()); break;
                case (FreedesktopNotifications.Interface or null, "GetServerInformation"):
                    reply = call.ReturnFor("ssss", "EdgeBar", "EdgeBar", version, "1.2"); break;
                case (FreedesktopNotifications.Interface or null, "Notify") when call.Signature == FreedesktopNotifications.NotifySignature:
                {
                    uint replaces = (uint)call.Body[1];
                    uint id = replaces != 0 && _open.Contains(replaces) ? replaces : NextId();
                    var message = FreedesktopNotifications.ToNotice(call.Body, id);
                    message.Session = Session;
                    if (call.Body[7] is int timeout && timeout > 0) _expires[id] = (now ?? DateTimeOffset.UtcNow).AddMilliseconds(timeout);
                    else _expires.Remove(id);
                    forward.Add(message);
                    reply = call.ReturnFor("u", id);
                    break;
                }
                case (FreedesktopNotifications.Interface or null, "CloseNotification") when call.Signature == "u":
                {
                    uint id = (uint)call.Body[0];
                    if (Forget(id))
                    {
                        bus.Add(Closed(id, FreedesktopNotifications.ClosedByCall));
                        forward.Add(new NoticeMessage { Type = NoticeTypes.Close, Origin = "dbus", Session = Session, NativeId = Id(id), Reason = (int)FreedesktopNotifications.ClosedByCall });
                    }
                    reply = call.ReturnFor();
                    break;
                }
                case ("org.freedesktop.DBus.Introspectable", "Introspect"):
                    reply = call.ReturnFor("s", FreedesktopNotifications.Introspection); break;
                case ("org.freedesktop.DBus.Peer", "Ping"):
                    reply = call.ReturnFor(); break;
                case ("org.freedesktop.DBus.Peer", "GetMachineId"):
                    reply = call.ReturnFor("s", machineId?.Invoke() ?? ""); break;
                default:
                    reply = call.ErrorFor("org.freedesktop.DBus.Error.UnknownMethod", $"No method {call.Interface}.{call.Member} with signature {call.Signature}.");
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidCastException or IndexOutOfRangeException)
        {
            reply = call.ErrorFor("org.freedesktop.DBus.Error.InvalidArgs", "Invalid arguments.");
        }
        if (wantsReply && reply is not null) bus.Insert(0, reply);
        return new(bus, forward);
    }

    public static ServiceOutput NotServing(DBusMessage call)
        => call.Type != DBusMessageType.MethodCall || (call.Flags & DBusMessage.NoReplyExpected) != 0 ? ServiceOutput.None
            : new([call.ErrorFor(UnknownMethod, "EdgeBar's agent is not the notification service now.")], []);

    public const string UnknownMethod = "org.freedesktop.DBus.Error.UnknownMethod";

    public bool Addresses(NoticeMessage request) => request.Session is null || request.Session == Session;

    public IReadOnlyList<DBusMessage> ActionInvoked(uint id, string key)
    {
        if (!Forget(id)) return [];
        return [DBusMessage.Signal(FreedesktopNotifications.Path, FreedesktopNotifications.Interface, "ActionInvoked", "us", id, key), Closed(id, FreedesktopNotifications.DismissedByUser)];
    }

    public IReadOnlyList<DBusMessage> Dismissed(uint id) => Forget(id) ? [Closed(id, FreedesktopNotifications.DismissedByUser)] : [];

    public ServiceOutput Expire(DateTimeOffset now)
    {
        var due = _expires.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList();
        foreach (var id in due) Forget(id);
        return new(due.Select(id => Closed(id, FreedesktopNotifications.Expired)).ToList(),
            due.Select(id => new NoticeMessage { Type = NoticeTypes.Close, Origin = "dbus", Session = Session, NativeId = Id(id), Reason = (int)FreedesktopNotifications.Expired }).ToList());
    }

    private bool Forget(uint id) { _expires.Remove(id); return _open.Remove(id); }

    private uint NextId()
    {
        do { _next = _next == uint.MaxValue ? 1 : _next + 1; } while (_open.Contains(_next));
        _open.Add(_next);
        if (_open.Count > MaxOpen) Forget(_open.Min());
        return _next;
    }

    private static DBusMessage Closed(uint id, uint reason)
        => DBusMessage.Signal(FreedesktopNotifications.Path, FreedesktopNotifications.Interface, "NotificationClosed", "uu", id, reason);
    public static string Id(uint id) => id.ToString(CultureInfo.InvariantCulture);
}

public sealed class NotificationMonitor
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);
    private const int MaxPending = 256;
    private readonly Dictionary<(string Sender, uint Serial), (NoticeMessage Message, DateTimeOffset At)> _pending = [];
    public string Owner { get; set; } = "";
    public string Session { get; set; } = "monitor";
    public DateTimeOffset? NextDue => _pending.Count == 0 ? null : _pending.Values.Min(pending => pending.At) + Patience;

    public IReadOnlyList<NoticeMessage> Observe(DBusMessage message, DateTimeOffset now)
    {
        var result = Flush(now);
        if (message.Oversized) return result;
        if (message.Type == DBusMessageType.MethodCall && message.Interface == FreedesktopNotifications.Interface && message.Member == "Notify"
            && message.Signature == FreedesktopNotifications.NotifySignature)
        {
            uint replaces = message.Body[1] is uint r ? r : 0;
            var notice = FreedesktopNotifications.ToNotice(message.Body, replaces);
            notice.Session = Session;
            notice.Actions = null;
            if (replaces != 0) { result.Add(notice); return result; }
            if (message.Sender is { } sender)
            {
                if (_pending.Count >= MaxPending) { result.AddRange(_pending.Values.Select(p => Unnumbered(p.Message))); _pending.Clear(); }
                _pending[(sender, message.Serial)] = (notice, now);
            }
            else result.Add(Unnumbered(notice));
            return result;
        }
        if (message.Type is DBusMessageType.MethodReturn or DBusMessageType.Error && message.Sender == Owner && message.Destination is { } destination
            && message.ReplySerial is { } serial && _pending.Remove((destination, serial), out var pending))
        {
            if (message.Type == DBusMessageType.MethodReturn && message.Body is [uint id, ..])
            {
                pending.Message.NativeId = NotificationServer.Id(id);
                result.Add(pending.Message);
            }
            return result;
        }
        if (message.Type == DBusMessageType.Signal && message.Interface == FreedesktopNotifications.Interface && message.Member == "NotificationClosed"
            && message.Sender == Owner && message.Body is [uint closed, uint reason])
            result.Add(new NoticeMessage { Type = NoticeTypes.Close, Origin = "dbus", Session = Session, NativeId = NotificationServer.Id(closed), Reason = (int)reason });
        return result;
    }

    public List<NoticeMessage> Flush(DateTimeOffset now)
    {
        var late = _pending.Where(pair => now - pair.Value.At >= Patience).ToList();
        foreach (var pair in late) _pending.Remove(pair.Key);
        return late.Select(pair => Unnumbered(pair.Value.Message)).ToList();
    }

    private static NoticeMessage Unnumbered(NoticeMessage message) { message.NativeId = null; return message; }

    public static readonly string[] Rules =
    [
        "type='method_call',interface='org.freedesktop.Notifications',member='Notify'",
        "type='signal',interface='org.freedesktop.Notifications',member='NotificationClosed'"
    ];
    public static string ReplyRule(string owner) => $"type='method_return',sender='{owner}'";
}
