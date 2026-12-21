using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    internal const int MusicGesturesPage = 15;

    internal static string GestureName(MusicGestureAction action) => action switch
    {
        MusicGestureAction.NextTrack => Loc.S("settingsgestures.next_song"),
        MusicGestureAction.PreviousTrack => Loc.S("settingsgestures.previous_song"),
        MusicGestureAction.NextPlayer => Loc.S("settingsgestures.next_player"),
        MusicGestureAction.PreviousPlayer => Loc.S("settingsgestures.previous_player"),
        MusicGestureAction.PlayPause => Loc.S("settingsgestures.play_pause"),
        MusicGestureAction.VolumeUp => Loc.S("settingsgestures.volume_up"),
        MusicGestureAction.VolumeDown => Loc.S("settingsgestures.volume_down"),
        MusicGestureAction.PlayerVolumeUp => Loc.S("settingsgestures.player_volume_up"),
        MusicGestureAction.PlayerVolumeDown => Loc.S("settingsgestures.player_volume_down"),
        _ => Loc.S("settingsgestures.no_action")
    };

    private void MusicGesturesSettings()
    {
        SectionTitle(Loc.S("settingsgestures.mouse_drag"));
        Group(GestureRow(Loc.S("settingsgestures.drag_left"), S.MusicDragLeft, v => Change(s => s.MusicDragLeft = v)),
            GestureRow(Loc.S("settingsgestures.drag_right"), S.MusicDragRight, v => Change(s => s.MusicDragRight = v)),
            GestureRow(Loc.S("settingsgestures.drag_up"), S.MusicDragUp, v => Change(s => s.MusicDragUp = v)),
            GestureRow(Loc.S("settingsgestures.drag_down"), S.MusicDragDown, v => Change(s => s.MusicDragDown = v)));
        SectionTitle(Loc.S("settingsgestures.touchpad"), help: () => Loc.S("settingsgestures.swipe_sideways_with_two_fingers_over"));
        Group(GestureRow(Loc.S("settingsgestures.two_finger_swipe_left"), S.MusicSwipeLeft, v => Change(s => s.MusicSwipeLeft = v)),
            GestureRow(Loc.S("settingsgestures.two_finger_swipe_right"), S.MusicSwipeRight, v => Change(s => s.MusicSwipeRight = v)));
    }

    private FrameworkElement GestureRow(string title, MusicGestureAction selected, Action<MusicGestureAction> change)
    {
        var actions = Enum.GetValues<MusicGestureAction>();
        var choice = new ComboBox { Width = 160, Style = (Style)FindResource("SettingsCombo"), ItemsSource = actions.Select(GestureName).ToList(),
            SelectedIndex = Array.IndexOf(actions, selected), IsEnabled = S.MusicPage };
        AutomationProperties.SetName(choice, title); PopupMotion.Attach(choice);
        choice.SelectionChanged += (_, _) => { if (choice.SelectedIndex >= 0) change(actions[choice.SelectedIndex]); };
        return Row(title, choice);
    }
}
