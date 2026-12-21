namespace EdgeBar.Core;

public sealed class PopupPicture
{
    private bool _missed;
    public bool Entered { get; private set; }

    public bool Enter()
    {
        Entered = true;
        bool missed = _missed; _missed = false;
        return missed;
    }

    public bool Changed()
    {
        if (!Entered) _missed = true;
        return Entered;
    }

    public static int SettleMilliseconds(int hover) => hover + 40;
}
