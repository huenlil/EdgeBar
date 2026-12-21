using System.Security.Cryptography;
using EdgeBar.Core.Notices;

namespace EdgeBar.Native;

internal sealed class NoticeProtection : INoticeProtector
{
    private static readonly byte[] Entropy = "EdgeBar.Notices.v1"u8.ToArray();

    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
    public bool TryProtect(ReadOnlySpan<byte> data, Span<byte> destination, out int written)
        => ProtectedData.TryProtect(data, DataProtectionScope.CurrentUser, destination, out written, Entropy);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}
