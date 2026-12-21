namespace EdgeBar.Core;

public sealed class DisplayWatch
{
    public static readonly TimeSpan Recheck = TimeSpan.FromSeconds(60);
    public bool Off { get; private set; }
    public bool Locked { get; private set; }
    public bool Unseen => Off || Locked;

    public bool Lock(bool locked)
    {
        if (locked == Locked) return false;
        Locked = locked; return true;
    }

    public bool Report(int length, int value) => length >= 4 && Set(value == 0);

    public bool Seen() => Set(false);

    private bool Set(bool off)
    {
        if (off == Off) return false;
        Off = off; return true;
    }
}
