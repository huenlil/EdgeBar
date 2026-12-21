using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal static class GrokBotDesktopReader
{
    public static GrokBotSignIn Read(DataLocations locations)
    {
        var folder = locations.GrokBotDirectory ?? GrokBotUsage.Folder(locations.Roaming);
        var secrets = Path.Combine(folder, "sand-secrets.json");
        if (!File.Exists(secrets)) return new(Directory.Exists(folder), "");
        try
        {
            string accountsText;
            using (var file = SharedFile.Parse(secrets)) accountsText = file.RootElement.Get("cursor-accounts").Text();
            if (accountsText.Length == 0) return new(true, "");
            string encrypted;
            using (var accounts = JsonDocument.Parse(accountsText))
            {
                var root = accounts.RootElement;
                encrypted = root.Get("accounts").Get(root.Get("active").Text()).Get("cursor-access-token").Text();
            }
            if (encrypted.Length == 0) return new(true, "");
            return new(true, ChromiumSecrets.DecryptUtf8(Path.Combine(folder, "Local State"), encrypted).Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or CryptographicException or ArgumentException)
        { return new(true, "", true); }
    }
}
