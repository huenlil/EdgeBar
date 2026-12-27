using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeBar;
using EdgeBar.Core;
using EdgeBar.Native;

// Run with "music-launchers". No player installation, running process or registry changes are needed.
internal static class MusicLauncherChecks
{
    public static int Run()
    {
        foreach (var kind in Enum.GetValues<MusicPlayerKind>())
            if (MusicLauncher.Art(kind) is not { IsFrozen: true } art || MusicLauncher.Art(kind) != art)
                throw new InvalidOperationException($"Missing or uncached launcher icon for {kind}.");
        if (MusicLauncher.FullName(MusicPlayerKind.AppleMusic) != "Apple Music")
            throw new InvalidOperationException("The Apple Music tile should identify its player.");
        Console.WriteLine("PASS: every launcher has a cached icon and Apple Music has its own name");
        EmptyPage();
        return 0;
    }

    private static void EmptyPage()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources["PanelWideKeyboardFocus"] = new Style();
        var resources = new ResourceDictionary { Source = new Uri("/EdgeBar;component/MusicResources.xaml", UriKind.Relative) };
        var style = (Style)resources["MusicLauncherTile"];
        const string reason = "Cannot start the service because it is disabled or has no enabled devices associated with it.";
        string error = MediaSessions.SessionReadError(reason + "\r\n\r\n" + reason);
        if (error != MediaSessions.SessionReadError(reason) || !error.EndsWith(reason) ||
            !MediaSessions.SessionReadError("First\nSecond").EndsWith("First Second"))
            throw new InvalidOperationException("Keep each distinct line of a Windows media error once.");
        var player = new MusicPlayerTarget(MusicPlayerKind.AppleMusic, null, null);
        int checks = 0;
        foreach (double dpi in new[] { 1, 1.25, 1.5, 2 })
        foreach (int panel in PanelScales.Choices)
        foreach (var (width, height, count, message, trimmed) in new (int, int, int, string?, bool)[]
        {
            (440, 140, 1, error, true), (440, 190, 1, error, false), (440, 140, 0, error, false),
            (440, 160, 1, error, true), (440, 161, 1, error, false),
            (440, 140, 8, null, false), (440, 200, 1, new string('X', 500), true), (472, 300, 32, error, false)
        })
        {
            var layout = MusicLayout.Calculate(width, height, false, false);
            var page = MainWindow.EmptyMusicPage(layout, PanelTheme.Main, Enumerable.Repeat(player, count).ToList(), style, message);
            var body = new Grid { Children = { page } };
            var host = new Border { Child = body };
            VisualTreeHelper.SetRootDpi(host, new DpiScale(dpi, dpi));
            double scale = panel / 100d;
            UI.Scale(body, scale);
            var size = new Size(layout.BodyWidth * scale, layout.BodyHeight * scale);
            var note = page.Children.OfType<TextBlock>().Last();
            void CheckLayout()
            {
                host.Measure(size);
                host.Arrange(new Rect(size));
                host.UpdateLayout();
                var image = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi), (int)Math.Ceiling(size.Height * dpi),
                    96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
                image.Render(host);
                double top = page.TranslatePoint(new Point(), body).Y;
                if (top < -.01 || Math.Abs(top * 2 + page.ActualHeight - layout.BodyHeight) > .01 ||
                    note.ActualHeight > 32 || page.Children[0].RenderSize.Height < (count == 0 ? 26 : 54))
                    throw new InvalidOperationException($"Music {width}x{height} at {dpi}, {panel}%, {count} players: body {body.RenderSize}, page {page.RenderSize}, top {top}, detail {note.ActualHeight}.");
                if (note.Visibility == Visibility.Visible)
                {
                    int y = (int)Math.Floor(note.TranslatePoint(new Point(), host).Y * dpi);
                    var strip = new Int32Rect(0, y, image.PixelWidth, (int)(note.ActualHeight * dpi * scale));
                    var pixels = new int[strip.Width * strip.Height];
                    image.CopyPixels(strip, pixels, strip.Width * 4, 0);
                    if (pixels.All(p => p == 0)) throw new InvalidOperationException("The error was not drawn.");
                }
                checks++;
            }
            CheckLayout();
            if (note.Visibility != (message is null ? Visibility.Collapsed : Visibility.Visible) ||
                !Equals(note.ToolTip, trimmed ? message : null))
                throw new InvalidOperationException("Missing media error or full text of a trimmed message.");
            if (height != 140 || count != 1) continue;
            var rows = (StackPanel)page.Children[0];
            var tile = (Button)((StackPanel)rows.Children[0]).Children[0];
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.Invoke(() => tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            long until = Environment.TickCount64 + 3000;
            while (!tile.IsEnabled && Environment.TickCount64 < until) dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            CheckLayout();
            if (!tile.IsEnabled || note.Text == message || note.Text.Length == 0 || note.ToolTip != null || page.Children.Count != 3)
                throw new InvalidOperationException("A launch failure should replace the session error.");
        }
        Console.WriteLine($"PASS: {checks} empty music page layouts and failed launches across DPI scales");
    }
}
