#if !ENABLE_MAIL
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal sealed class MailCenter : IDisposable
{
    public MailCenter(App _) { }
    public void ApplySettings() { }
    public Func<CancellationToken, Task<string?>>? BodyReader(Notice _) => null;
    public void Dispose() { }
}

public sealed partial class SettingsWindow
{
    internal const int MailSettingsPage = 22;
    private void MailSettings() { }
}
#endif
