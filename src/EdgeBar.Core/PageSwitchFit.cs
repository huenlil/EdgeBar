namespace EdgeBar.Core;

public static class PageSwitchFit
{
    public static double Width(int buttons, double button, double padding, double gap = 1)
        => padding + buttons * button + Math.Max(0, buttons - 1) * gap;

    public static double Snap(double dips, double pixelsPerDip, bool down = false)
    {
        if (!(pixelsPerDip > 0) || !double.IsFinite(dips)) return dips;
        double pixels = dips * pixelsPerDip;
        return (down ? Math.Floor(pixels + 1e-6) : Math.Round(pixels, MidpointRounding.ToEven)) / pixelsPerDip;
    }

    public static double ButtonWidth(int pages, double room, double button, double narrowest, double padding, double gap = 1)
    {
        if (pages <= 0 || Width(pages, button, padding, gap) <= room) return button;
        double fitting = Math.Floor((room - padding - (pages - 1) * gap) / pages);
        return fitting >= narrowest ? Math.Min(button, fitting) : button;
    }

    public static int Slots(int pages, double room, double button, double padding, double gap = 1)
    {
        if (pages <= 0) return 0;
        if (Width(pages, button, padding, gap) <= room) return pages;
        return Math.Clamp((int)Math.Floor((room - padding + gap) / (button + gap)), 1, pages);
    }

    public static int Start(int pages, int slots, int chosen)
        => slots <= 0 || slots >= pages ? 0 : Math.Clamp(chosen - (slots - 1) / 2, 0, pages - slots);

    public static int Reveal(int start, int slots, int index)
        => index < start ? index : index >= start + slots ? index - slots + 1 : start;
}
