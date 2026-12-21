using System.Runtime.InteropServices;
using System.Text;

namespace EdgeBar.Protocol;

public static class InputText
{
    private const int Utf8Page = 65001;

    public static byte[] Utf8(byte[] bytes, bool file = false)
    {
        if (!OperatingSystem.IsWindows() || System.Text.Unicode.Utf8.IsValid(bytes)) return bytes;
        return Utf8(bytes, file ? [(int)GetACP()] : [(int)GetConsoleCP(), (int)GetACP()]);
    }

    public static byte[] Utf8(byte[] bytes, IReadOnlyList<int> codePages)
    {
        if (System.Text.Unicode.Utf8.IsValid(bytes)) return bytes;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        foreach (int page in codePages.Distinct())
        {
            if (page is 0 or Utf8Page) continue;
            try { return Encoding.UTF8.GetBytes(Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes)); }
            catch (Exception ex) when (ex is DecoderFallbackException or ArgumentException or NotSupportedException) { }
        }
        return bytes;
    }

    [DllImport("kernel32.dll")] private static extern uint GetConsoleCP();
    [DllImport("kernel32.dll")] private static extern uint GetACP();
}
