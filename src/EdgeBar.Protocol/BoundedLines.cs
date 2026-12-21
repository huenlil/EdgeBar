using System.Text;

namespace EdgeBar.Protocol;

// Reads a program's standard error to its end, passing on each non-blank line cut to limit characters, without ever holding
public static class BoundedLines
{
    public static async Task ReadAsync(Stream stream, int limit, Action<string> line, CancellationToken cancellation = default)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var bytes = new byte[4096];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        var current = new StringBuilder(limit);
        void End()
        {
            if (current.ToString().Trim() is { Length: > 0 } text) line(text);
            current.Clear();
        }
        try
        {
            int read;
            while ((read = await stream.ReadAsync(bytes, cancellation).ConfigureAwait(false)) > 0)
            {
                int count = decoder.GetChars(bytes, 0, read, chars, 0);
                for (int i = 0; i < count; i++)
                {
                    if (chars[i] == '\n') End();
                    else if (chars[i] != '\r' && current.Length < limit) current.Append(chars[i]);
                }
            }
            End();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException) { }
    }
}
