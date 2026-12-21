using System.Windows;
using System.Windows.Media;

namespace EdgeBar;

public partial class MainWindow
{
    private RowLayer? _rowLayer;
    internal RowLayer? RowLayerIfAny => _rowLayer;
    internal RowLayer RowLayerFor() => _rowLayer ??= new RowLayer(this);
    internal double RowLayerScale => VisualTreeHelper.GetDpi(this).DpiScaleX;
    internal bool RowLayerOpen => _expanded
        ? PanelLayerOn && Settings.MemoryMode == EdgeBar.Core.MemoryMode.Smooth && !_islandCovered && !_moveArmed && !_poweringOff && !_booting && !_bootWaiting && !Resizing && IsVisible
        : Island.SettledClip && !_islandCovered && !_compactFaded && !_hoverFrameShown && !_moveArmed
            && !_poweringOff && !_booting && !_bootWaiting && !Resizing && IsVisible;
    internal static readonly bool PanelLayerOn = Environment.GetEnvironmentVariable("EDGEBAR_PANEL_LAYER") == "1";
    internal bool RowLayerExpanded => _expanded;

#if MEM_BENCH
    internal string RowLayerWhy => _expanded
        ? string.Join(",", new (bool, string)[] { (!PanelLayerOn, "panel off"), (Settings.MemoryMode != EdgeBar.Core.MemoryMode.Smooth, "not smooth"), (_islandCovered, "covered"), (_moveArmed, "move"), (_poweringOff, "off"), (_booting || _bootWaiting, "boot"),
            (Resizing, "resizing"), (!IsVisible, "hidden") }.Where(x => x.Item1).Select(x => x.Item2))
        : string.Join(",", new (bool, string)[] { (!Island.SettledClip, "clip"), (_islandCovered, "covered"), (_compactFaded, "faded"),
        (_hoverFrameShown, "hover"), (_moveArmed, "move"), (_poweringOff, "off"), (_booting || _bootWaiting, "boot"), (Resizing, "resizing"), (!IsVisible, "hidden") }.Where(x => x.Item1).Select(x => x.Item2));
#endif

    private void RowLayerBack(double milliseconds)
    {
        RowLayer.Hold(milliseconds);
        Island.UpdateLayout();
    }
}
