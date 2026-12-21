#if !ENABLE_CLIPBOARD
using System.Windows;
using EdgeBar.Core;
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal static class ClipboardNotices
{
    public static bool Owns(Notice? _) => false;
}

public partial class MainWindow
{
    private bool _dropping => false;

    internal bool ShelfHolds => _shelfMenu?.IsOpen == true;
    private bool ShelfHidesSwitch => false;
    private bool NeedsShelfApproachPrebuild => false;

    private void InitializeShelf() { }
    private void InitializeDropHelper() { }
    private void ResetShelf() => CloseMenu();
    private void RenderShelf(bool lazy = false) { }
    private void UpdateShelfPageButton() => ShelfPageButton.Visibility = Visibility.Collapsed;
    private void TrackDropHelper(Point cursor, bool tracking = true) { }
    private FrameworkElement? TransferBadge(double scale) => null;
    private void StretchShelf() { }
    private void ClearShelfRows() { }
    private void ReleaseShelfPageState() { }
    private bool ShelfRowsCurrent(bool files = false) => true;
    private bool OpensOnTransfer() => false;
    private bool ShelfEscape() { if (_shelfMenu?.IsOpen == true) { CloseMenu(); return true; } return false; }
    private bool ShelfSideWheel(int delta) => false;
    private void ShelfPage_Click(object sender, RoutedEventArgs e) { }
    private void ShelfSearch_Click(object sender, RoutedEventArgs e) { }
}

public sealed partial class SettingsWindow
{
    internal const int ClipboardSettingsPage = 13, TransferSettingsPage = 14, ShelfLayoutSettingsPage = 17;

    private void ClipboardSettings() { }
    private void TransferSettings() { }
    private void ShelfLayoutSettings() { }
    private void ShelfSizeControls() { }
}
#endif
