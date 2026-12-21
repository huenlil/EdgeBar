using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private static readonly DependencyProperty PreviewControlProperty = DependencyProperty.RegisterAttached(
        "PreviewControl", typeof(bool), typeof(SettingsWindow),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    private static T KeepPreview<T>(T control) where T : DependencyObject
    { control.SetValue(PreviewControlProperty, true); return control; }

    private void DismissPreviewOutsideControl(object? source)
    {
        if (_page is 0 or 1 or 2 or ThemePage or MonitorSettingsPage or ShelfLayoutSettingsPage && (source is not DependencyObject control || !(bool)control.GetValue(PreviewControlProperty)))
            QueuePreviewDismissal();
    }

    private void DismissPreviewOnCaptionPress()
    {
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool _) =>
        {
            const int LeftDown = 0x00A1, RightDown = 0x00A4, MiddleDown = 0x00A7;
            if (message is LeftDown or RightDown or MiddleDown) DismissPreviewOutsideControl(null);
            return IntPtr.Zero;
        });
    }

    private void QueuePreviewDismissal()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!_preview || _app.Exiting) return;
            _preview = false;
            _app.PreviewPanel.ResumeAfterPreview();
        });
    }

    internal void EndPreview() { if (!_preview) return; _preview = false; _app.PreviewPanel.ResumeAfterPreview(); }
}
