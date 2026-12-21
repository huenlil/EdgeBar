using EdgeBar.Core;

internal static class SystemCleanupTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        string expand(string s) => s.Replace("%SystemRoot%", @"C:\Windows", StringComparison.OrdinalIgnoreCase);

        string current = @"D:\Apps\EdgeBar";
        string customDir = Path.Combine(root, "custom-tool");
        Directory.CreateDirectory(customDir);
        File.WriteAllText(Path.Combine(customDir, "edgebar-cli.exe"), "");

        string raw = string.Join(";",
            @"%SystemRoot%\system32",
            current,
            @"""C:\Users\me\EdgeBar\""",
            customDir,
            @"C:\Program Files\Git\cmd");

        check("CommandPath detects current, EdgeBar, and custom exe folders",
            CommandPath.ContainsAnyAppFolder(raw, current, expand, File.Exists));

        string cleaned = CommandPath.WithoutAppFolders(raw, current, expand, File.Exists);
        check("CommandPath removes EdgeBar/custom entries and preserves unrelated entries intact",
            cleaned == @"%SystemRoot%\system32;C:\Program Files\Git\cmd"
            && !CommandPath.ContainsAnyAppFolder(cleaned, current, expand, File.Exists));

        string unrelated = @"%SystemRoot%\system32;C:\Program Files\Git\cmd";
        check("CommandPath WithoutAppFolders leaves unrelated PATH unchanged",
            !CommandPath.ContainsAnyAppFolder(unrelated, current, expand, File.Exists)
            && CommandPath.WithoutAppFolders(unrelated, current, expand, File.Exists) == unrelated);

        check("CommandPath WithoutMatching removes only matching entries and preserves quotes",
            CommandPath.WithoutMatching(@"""C:\My Tools"";D:\Drop;C:\Keep", p => p.EndsWith("Drop", StringComparison.OrdinalIgnoreCase))
            == @"""C:\My Tools"";C:\Keep");

        check("FolderName is EdgeBar", DataHome.FolderName == "EdgeBar");
    }
}
