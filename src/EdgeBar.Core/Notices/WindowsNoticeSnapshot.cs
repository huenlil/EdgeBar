using System.Runtime.InteropServices;

namespace EdgeBar.Core.Notices;

public static class WindowsNoticeSnapshot
{
    public static bool Unreadable(Exception ex)
        => ex is COMException or NotImplementedException or InvalidCastException or ArgumentException or NullReferenceException or InvalidOperationException;

    public static WindowsNoticeReadSnapshot Build<T>(
        IReadOnlyList<T> notifications, Func<T, uint> idOf, Func<T, uint, NoticeInput?> read, IReadOnlySet<uint> known, CancellationToken token)
    {
        var ids = new List<uint>(notifications.Count);
        var seen = new HashSet<uint>();
        var inputs = new Dictionary<uint, NoticeInput?>();
        foreach (var notification in notifications)
        {
            token.ThrowIfCancellationRequested();
            uint id;
            try { id = idOf(notification); } catch (Exception ex) when (Unreadable(ex)) { continue; }
            if (!seen.Add(id)) continue;
            ids.Add(id);
            if (known.Contains(id)) continue;
            try { inputs[id] = read(notification, id); }
            catch (Exception ex) when (Unreadable(ex)) { inputs[id] = null; }
        }
        return new(ids, inputs);
    }
}
