using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EdgeBar;
using EdgeBar.Core;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    private async Task EdgeBarPathScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var center = Activator.CreateInstance(Type.GetType("EdgeBar.NoticeCenter, EdgeBar")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        string cliPath = Path.Combine(AppContext.BaseDirectory, "edgebar-cli.exe");
        bool made = !File.Exists(cliPath);
        if (made) File.WriteAllBytes(cliPath, []);
        try
        {
            async Task Shot(string name, bool onPath, string? failure, bool press, bool tips = false)
                => await SettingsPage(name, 20, height: 700, tips: tips, prepare: window =>
                {
                    Program.SetField(window, "CliOnPath", (Func<bool>)(() => onPath));
                    Program.SetField(window, "CliAddToPath", (Func<string?>)(() => failure));
                    if (press) window.Loaded += (_, _) => Press(window);
                    // The page is built by ShowPage, which SettingsPage calls next; the button is pressed once it is there.
                    if (press) window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Press(window));
                });
            await Shot("cli-path-missing", onPath: false, failure: null, press: false, tips: true);
            await Shot("cli-path-failed", onPath: false, failure: Loc.T("对注册表项“HKEY_CURRENT_USER\\Environment”的访问被拒绝。", "Access to the registry key 'HKEY_CURRENT_USER\\Environment' is denied."), press: true);
            await Shot("cli-path-added", onPath: false, failure: null, press: true);
            await Shot("cli-path-present", onPath: true, failure: null, press: false);
        }
        finally { if (made) File.Delete(cliPath); }
    }

    // Clicks the page's "Add to PATH" button, as the user would.
    private static void Press(SettingsWindow window)
    {
        string label = Loc.T("加入 PATH", "Add to PATH");
        foreach (var button in Buttons(window.RootVisual))
            if (button.Content as string == label) { button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return; }
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button button) yield return button;
            foreach (var inner in Buttons(child)) yield return inner;
        }
    }
}
