using System.Text.RegularExpressions;

static class OwnerModalTests
{
    public static void Run(Action<string, bool> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "EdgeBar.sln"))) root = root.Parent;
        if (root is null) { check("Owner modal: the source tree is found", false); return; }
        string sep = Path.DirectorySeparatorChar.ToString();
        var found = Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(sep + "obj" + sep) && !file.Contains(sep + "bin" + sep))
            .Where(file => Path.GetFileName(file) != "OwnerModal.cs")
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"\.ShowDialog\(\s*\)"))
            .Select(Path.GetFileName).ToList();
        check("Owner modal: no window dialog is shown with ShowDialog(), which disables the island too" + (found.Count > 0
            ? $" ({string.Join(", ", found)}: use ShowModal())" : ""), found.Count == 0);
    }
}
