using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace EdgeBar;

internal static class NoticeCodeClipboard
{
    public static bool Copy(string code)
    {
        if (code.Length == 0) return false;
        var data = new DataObject();
        data.SetText(code, TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(BitConverter.GetBytes(1)));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { Clipboard.SetDataObject(data, true); return true; }
            catch (ExternalException) { Thread.Sleep(30); }
        }
        return false;
    }
}
