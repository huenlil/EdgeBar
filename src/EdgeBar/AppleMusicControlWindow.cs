using EdgeBar.Core;

namespace EdgeBar;

internal sealed class AppleMusicControlWindow : ControlDialog
{
    public AppleMusicControlWindow(SettingsTheme theme) : base(theme, Loc.S("applemusiccontrolwindow.enable_full_control_of_apple_music"))
    {
        Add(Loc.S("applemusiccontrolwindow.apple_music_only_lets_windows_play"), 10);
        Add(Loc.S("applemusiccontrolwindow.drag_the_playback_position_turn_shuffle"), 8, color: Palette.Primary);

        Add(Loc.S("applemusiccontrolwindow.before_you_enable_it"), 22, 13.5, Palette.Primary, true);
        Add(Loc.S("applemusiccontrolwindow.if_the_apple_music_main_window"), 6);

        Finish(Loc.S("applemusiccontrolwindow.enable"));
    }
}
