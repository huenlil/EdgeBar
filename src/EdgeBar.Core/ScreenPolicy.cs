namespace EdgeBar.Core;

public static class ScreenPolicy
{
    public enum ForegroundChange { None, Context, App }

    public static ForegroundChange WhatChanged(ScreenContext context, string appName, string appPath,
        ScreenContext previousContext, string previousName, string previousPath, ScreenContext? taken = null,
        ScreenContext backgroundKind = ScreenContext.Desktop, ScreenContext previousBackgroundKind = ScreenContext.Desktop,
        ScreenContext? takenBackgroundKind = null)
        => context != previousContext || taken is { } own && own != context
           || context == ScreenContext.BackgroundFullscreen && (backgroundKind != previousBackgroundKind || takenBackgroundKind is { } ownKind && ownKind != backgroundKind)
            ? ForegroundChange.Context
         : appName != previousName || appPath != previousPath ? ForegroundChange.App
         : ForegroundChange.None;

    public static bool HasCaption(long style) => (style & 0x00C00000L) == 0x00C00000L;

    public static bool CoversMonitor(int left, int top, int right, int bottom, int monLeft, int monTop, int monRight, int monBottom)
        => right > left && bottom > top
        && left <= monLeft + 2 && top <= monTop + 2
        && right >= monRight - 2 && bottom >= monBottom - 2;

    public static bool IgnoresBackground(long exStyle, bool layeredZeroAlpha)
        => (exStyle & 0xA0L) != 0 || layeredZeroAlpha;

    public static ScreenContext Classify(bool exclusive, bool coversMonitor, bool hasCaption, bool maximized)
    {
        if (exclusive) return ScreenContext.Exclusive;
        if (coversMonitor && !hasCaption) return ScreenContext.Borderless;
        if (maximized) return ScreenContext.Maximized;
        return coversMonitor ? ScreenContext.Borderless : ScreenContext.Desktop;
    }

    public static bool Matches(FullscreenRule? exception, string? processName, string? imagePath)
    {
        if (exception is null) return false;
        if (NormalizePath(exception.Path).Length > 0 && NormalizePath(imagePath).Length > 0 &&
            string.Equals(NormalizePath(exception.Path), NormalizePath(imagePath), StringComparison.OrdinalIgnoreCase)) return true;
        return SameName(exception.Name, processName);
    }

    public static string Key(FullscreenRule exception)
        => NormalizePath(exception.Path) is { Length: > 0 } path
            ? "path:" + path.ToLowerInvariant()
            : "name:" + NormalizeName(exception.Name).ToLowerInvariant();

    public static string NormalizeName(string? name)
    {
        var text = (name ?? "").Trim();
        return text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? text[..^4].Trim() : text;
    }

    public static string NormalizePath(string? path) => (path ?? "").Trim().Replace('/', '\\');

    private static bool SameName(string? left, string? right)
    {
        var name = NormalizeName(left);
        return name.Length > 0 && string.Equals(name, NormalizeName(right), StringComparison.OrdinalIgnoreCase);
    }
}
