using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal enum FrameAccess { Allowed, SignInAgain, Missing }

internal static class FramePermission
{
    internal const string ElevatedSwitch = "--frame-access";
    private static readonly SecurityIdentifier Group = new("S-1-5-32-559");

    public static bool IsUserInGroup()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User is { } user && Members().Contains(user);
        }
        catch (Exception ex) when (ex is SystemException or UnauthorizedAccessException) { return false; }
    }

    public static FrameAccess Current()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        if (principal.IsInRole(WindowsBuiltInRole.Administrator) || principal.IsInRole(Group)) return FrameAccess.Allowed;
        return identity.User is { } user && Members().Contains(user) ? FrameAccess.SignInAgain : FrameAccess.Missing;
    }

    public static async Task GrantAsync()
    {
        string user;
        using (var identity = WindowsIdentity.GetCurrent()) user = identity.User!.Value;
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        info.ArgumentList.Add(ElevatedSwitch); info.ArgumentList.Add(user);
        Process? process;
        try { process = Process.Start(info); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { throw new InvalidOperationException(Loc.S("framepermission.administrator_rights_were_not_given")); }
        using (process)
        {
            if (process is null) throw new InvalidOperationException(Loc.S("framepermission.could_not_run_as_administrator"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if (process.ExitCode != 0) throw new InvalidOperationException(Loc.S("framepermission.could_not_join_the_group"));
        }
    }

    public static int RunElevated(string sid)
    {
        SecurityIdentifier user;
        try { user = new SecurityIdentifier(sid); }
        catch (ArgumentException) { return 2; }
        if (!user.IsAccountSid() || GroupName() is not { } group) return 2;
        var bytes = new byte[user.BinaryLength];
        user.GetBinaryForm(bytes, 0);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            IntPtr member = pinned.AddrOfPinnedObject();
            uint error = NetLocalGroupAddMembers(null, group, 0, ref member, 1);
            return error is 0 or MemberInAlias ? 0 : 1;
        }
        finally { pinned.Free(); }
    }

    private static HashSet<SecurityIdentifier> Members()
    {
        var members = new HashSet<SecurityIdentifier>();
        if (GroupName() is not { } group) return members;
        if (NetLocalGroupGetMembers(null, group, 0, out var buffer, uint.MaxValue, out uint read, out _, IntPtr.Zero) != 0) return members;
        try
        {
            for (int i = 0; i < read; i++) members.Add(new SecurityIdentifier(Marshal.ReadIntPtr(buffer, i * IntPtr.Size)));
        }
        finally { NetApiBufferFree(buffer); }
        return members;
    }
    private static string? GroupName()
    {
        try { return Group.Translate(typeof(NTAccount)).Value.Split('\\')[^1]; }
        catch (SystemException) { return null; }
    }

    public static int RunElevatedRemove(string sid)
    {
        SecurityIdentifier user;
        try { user = new SecurityIdentifier(sid); }
        catch (ArgumentException) { return 2; }
        if (!user.IsAccountSid() || GroupName() is not { } group) return 2;
        var bytes = new byte[user.BinaryLength];
        user.GetBinaryForm(bytes, 0);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            IntPtr member = pinned.AddrOfPinnedObject();
            uint error = NetLocalGroupDelMembers(null, group, 0, ref member, 1);
            return error is 0 or MemberNotInAlias ? 0 : 1;
        }
        finally { pinned.Free(); }
    }

    private const uint MemberInAlias = 1378, MemberNotInAlias = 1377;
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint NetLocalGroupAddMembers(string? server, string group, uint level, ref IntPtr members, uint count);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint NetLocalGroupDelMembers(string? server, string group, uint level, ref IntPtr members, uint count);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint NetLocalGroupGetMembers(string? server, string group, uint level, out IntPtr buffer, uint most, out uint read, out uint total, IntPtr resume);
    [DllImport("netapi32.dll")] private static extern uint NetApiBufferFree(IntPtr buffer);
}
