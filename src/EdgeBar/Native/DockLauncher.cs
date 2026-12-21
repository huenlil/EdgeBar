using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EdgeBar.Core;

namespace EdgeBar.Native;

internal static class DockIcons
{
    private const int MaxEntries = 256;
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".ico"
    };

    public static bool IsImageFile(string? path)
        => !string.IsNullOrWhiteSpace(path) && ImageExtensions.Contains(Path.GetExtension(path.Trim()));

    public static void Invalidate(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) Cache.TryRemove(path.Trim(), out _);
    }

    public static ImageSource? For(DockItem item)
    {
        string key = IconKey(item);
        if (key.Length == 0) return null;
        if (Cache.TryGetValue(key, out var existing)) return existing;
        Prepare(item);
        return Cache.TryGetValue(key, out existing) ? existing : null;
    }

    public static void Prepare(DockItem item)
    {
        string key = IconKey(item);
        if (key.Length == 0 || Cache.ContainsKey(key)) return;

        var resolved = LoadIcon(key);
        if (Cache.Count >= MaxEntries) Cache.Clear();
        Cache[key] = resolved;
    }

    private static string IconKey(DockItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.IconPath) && (File.Exists(item.IconPath) || Directory.Exists(item.IconPath)))
            return item.IconPath.Trim();
        return (item.Path ?? "").Trim();
    }

    private static ImageSource? LoadIcon(string path)
    {
        if (IsImageFile(path) && File.Exists(path))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 96;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException or UriFormatException)
            {
            }
        }

        if (LoadExtraLargeShellIcon(path) is { } extraLarge) return extraLarge;

        var info = new ShellFileInfo();
        const uint ShgfiIcon = 0x100;
        const uint ShgfiUseFileAttributes = 0x10;
        const uint FileAttributeNormal = 0x80;
        const uint FileAttributeDirectory = 0x10;

        IntPtr result = SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiIcon);
        if (result == IntPtr.Zero || info.Icon == IntPtr.Zero)
        {
            uint attr = Directory.Exists(path) ? FileAttributeDirectory : FileAttributeNormal;
            result = SHGetFileInfoW(path, attr, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiIcon | ShgfiUseFileAttributes);
        }
        if (result == IntPtr.Zero || info.Icon == IntPtr.Zero) return null;

        return BitmapFromHIcon(info.Icon);
    }

    private static ImageSource? LoadExtraLargeShellIcon(string path)
    {
        var info = new ShellFileInfo();
        const uint ShgfiSysIconIndex = 0x4000;
        const uint ShgfiUseFileAttributes = 0x10;
        const uint FileAttributeNormal = 0x80;
        const uint FileAttributeDirectory = 0x10;
        const int ShilExtraLarge = 2;
        const int IldTransparent = 0x1;

        IntPtr result = SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiSysIconIndex);
        if (result == IntPtr.Zero)
        {
            uint attr = Directory.Exists(path) ? FileAttributeDirectory : FileAttributeNormal;
            result = SHGetFileInfoW(path, attr, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiSysIconIndex | ShgfiUseFileAttributes);
        }
        if (result == IntPtr.Zero) return null;

        Guid iid = new("46EB5926-582E-4017-9FDF-E8998DAA0950");
        IShellImageList? list = null;
        try
        {
            if (SHGetImageList(ShilExtraLarge, ref iid, out list) != 0 || list is null) return null;
            if (list.GetIcon(info.IconIndex, IldTransparent, out IntPtr hIcon) != 0 || hIcon == IntPtr.Zero) return null;
            return BitmapFromHIcon(hIcon);
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            if (list is not null && Marshal.IsComObject(list)) Marshal.ReleaseComObject(list);
        }
    }

    private static ImageSource? BitmapFromHIcon(IntPtr hIcon)
    {
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    private interface IShellImageList
    {
        [PreserveSig] int _Add();
        [PreserveSig] int _ReplaceIcon();
        [PreserveSig] int _SetOverlayImage();
        [PreserveSig] int _Replace();
        [PreserveSig] int _AddMasked();
        [PreserveSig] int _Draw();
        [PreserveSig] int _Remove();
        [PreserveSig] int GetIcon(int i, int flags, out IntPtr picon);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref ShellFileInfo info, uint size, uint flags);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IShellImageList? ppv);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}

internal static class DockLauncher
{
    public static DockItem? FromDroppedPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return null;
        string path = rawPath.Trim();
        bool isFile = File.Exists(path);
        bool isDir = !isFile && Directory.Exists(path);
        if (!isFile && !isDir) return null;

        string name = DockItems.DefaultNameForPath(path);
        string launchPath = path;
        string arguments = "";
        string workDir = isDir ? path : Path.GetDirectoryName(path) ?? "";
        string iconPath = path;

        if (isFile && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            if (TryResolveShortcut(path, out var target, out var args, out var dir, out var icon))
            {
                if (!string.IsNullOrWhiteSpace(target) && (File.Exists(target) || Directory.Exists(target)))
                {
                    launchPath = target;
                    arguments = args;
                    if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) workDir = dir;
                    else workDir = Directory.Exists(target) ? target : Path.GetDirectoryName(target) ?? workDir;

                    iconPath = !string.IsNullOrWhiteSpace(icon) && (File.Exists(icon) || Directory.Exists(icon))
                        ? icon
                        : launchPath;
                }
            }
        }
        else if (isFile && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                string? desc = info.FileDescription?.Trim();
                if (!string.IsNullOrWhiteSpace(desc) && desc.Length <= 32 && !desc.StartsWith("@", StringComparison.Ordinal))
                    name = desc;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        return new DockItem
        {
            Name = name,
            Path = launchPath,
            Arguments = arguments,
            WorkingDirectory = workDir,
            IconPath = iconPath
        };
    }

    public static (bool Ok, string? Error) Launch(DockItem item, bool? forceAdmin = null)
    {
        if (string.IsNullOrWhiteSpace(item.Path))
            return (false, Loc.S("docklauncher.empty_path"));

        bool asAdmin = (forceAdmin ?? item.RunAsAdmin) && !Directory.Exists(item.Path);
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = item.Path,
                Arguments = item.Arguments ?? "",
                UseShellExecute = true
            };
            if (!string.IsNullOrWhiteSpace(item.WorkingDirectory) && Directory.Exists(item.WorkingDirectory))
                start.WorkingDirectory = item.WorkingDirectory;
            else if (Path.GetDirectoryName(item.Path) is { Length: > 0 } dir && Directory.Exists(dir))
                start.WorkingDirectory = dir;

            if (asAdmin) start.Verb = "runas";
            Process.Start(start);
            return (true, null);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (true, null);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return (false, ex.Message);
        }
    }

    public static void OpenLocation(DockItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Path)) return;
        try
        {
            if (File.Exists(item.Path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Path}\"") { UseShellExecute = true });
            }
            else if (Directory.Exists(item.Path))
            {
                Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true });
            }
            else if (Path.GetDirectoryName(item.Path) is { Length: > 0 } dir && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
        }
    }

    private static bool TryResolveShortcut(string lnkPath, out string target, out string args, out string workDir, out string iconPath)
    {
        target = args = workDir = iconPath = "";
        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);

            var sb = new StringBuilder(1024);
            var findData = new Win32FindDataW();
            link.GetPath(sb, sb.Capacity, out findData, 0);
            target = Environment.ExpandEnvironmentVariables(sb.ToString().Trim());

            sb.Clear();
            link.GetArguments(sb, sb.Capacity);
            args = sb.ToString().Trim();

            sb.Clear();
            link.GetWorkingDirectory(sb, sb.Capacity);
            workDir = Environment.ExpandEnvironmentVariables(sb.ToString().Trim());

            sb.Clear();
            link.GetIconLocation(sb, sb.Capacity, out _);
            string rawIcon = Environment.ExpandEnvironmentVariables(sb.ToString().Trim());
            if (rawIcon.Length > 0)
            {
                int comma = rawIcon.LastIndexOf(',');
                if (comma > 0) rawIcon = rawIcon[..comma];
                iconPath = rawIcon.Trim('"');
            }
            return true;
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
        {
            return false;
        }
        finally
        {
            if (link is not null && Marshal.IsComObject(link)) Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, out Win32FindDataW pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Win32FindDataW
    {
        public uint dwFileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
    }
}
