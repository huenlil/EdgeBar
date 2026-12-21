using System.IO.Pipes;
using System.Security.Principal;

namespace EdgeBar.Native;

internal static class PipeOwner
{
    public static bool IsMine(PipeStream pipe)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return Accepts(owner, identity.User, identity.Owner);
    }

    public static bool Accepts(SecurityIdentifier? owner, SecurityIdentifier? user, SecurityIdentifier? tokenOwner)
        => owner is not null && (owner == user || owner == tokenOwner);
}
