using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using EdgeBar.Core;
using EdgeBar.Core.Notices;

namespace EdgeBar;

internal static class NoticeStorage
{
    public static string Folder => Path.Combine(DataHome.Folder(DataPart.Notices), "notices");

    public static string InstallFolder => Path.Combine(AppContext.BaseDirectory, "notices");

    public enum FolderTrust { Trusted, Linked, Foreign, Shared, Unreachable }

    public static FolderTrust Check(string folder, bool unknown, bool repair = false)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (!info.Exists) return FolderTrust.Trusted;
            if (NoticeHistory.Linked(folder)) return FolderTrust.Linked;
            if (OnNetwork(folder)) return FolderTrust.Trusted;
            var security = info.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner) return unknown ? FolderTrust.Trusted : FolderTrust.Foreign;
            var user = WindowsIdentity.GetCurrent().User;
            if (owner != user && !owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) && !owner.IsWellKnown(WellKnownSidType.LocalSystemSid)) return FolderTrust.Foreign;
            if (!OthersMayWrite(security, user)) return FolderTrust.Trusted;
            if (!repair || owner != user) return FolderTrust.Shared;
            MakePrivate(folder);
            return OthersMayWrite(info.GetAccessControl(AccessControlSections.Access), user) ? FolderTrust.Shared : FolderTrust.Trusted;
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or NotSupportedException or InvalidOperationException) { return unknown ? FolderTrust.Trusted : FolderTrust.Foreign; }
        catch (IOException) { return FolderTrust.Unreachable; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return FolderTrust.Foreign; }
    }

    private static bool OnNetwork(string folder)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            if (full.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return true;
            if (full.StartsWith(@"\\", StringComparison.Ordinal) && !full.StartsWith(@"\\?\", StringComparison.Ordinal) && !full.StartsWith(@"\\.\", StringComparison.Ordinal)) return true;
            return Path.GetPathRoot(full) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) { return false; }
    }

    private const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete
        | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    private static bool OthersMayWrite(FileSystemSecurity security, SecurityIdentifier? user)
    {
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow || ((FileSystemRights)NoticeHistory.SpecificRights((int)rule.FileSystemRights) & WriteRights) == 0) continue;
            if (rule.IdentityReference is not SecurityIdentifier sid || sid == user) continue;
            if (sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
                || sid.IsWellKnown(WellKnownSidType.CreatorOwnerSid) || sid.Value == "S-1-3-4" || sid.Value.StartsWith(TrustedInstaller, StringComparison.Ordinal)) continue;
            return true;
        }
        return false;
    }

    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    public static FolderTrust Prepare(string folder, bool create = true)
    {
        bool isDefault = string.Equals(folder, Folder, StringComparison.OrdinalIgnoreCase);
        var trust = Check(folder, unknown: !isDefault, repair: isDefault);
        if (trust != FolderTrust.Trusted || !create || Directory.Exists(folder) || !NoticeHistory.Reachable(folder)) return trust;
        try { Directory.CreateDirectory(folder); if (!OnNetwork(folder)) MakePrivate(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return trust;
    }

    public static bool Close(string folder)
    {
        MakePrivate(folder);
        return Check(folder, unknown: true) == FolderTrust.Trusted;
    }

    public static bool Closable(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (!info.Exists || OnNetwork(folder)) return false;
            var user = WindowsIdentity.GetCurrent().User;
            if (info.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner) return false;
            if (owner != user && !(owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))) return false;
            int seen = 0;
            foreach (var entry in info.EnumerateFileSystemInfos())
            {
                if (++seen > 1000) return false;
                if (entry is DirectoryInfo icons)
                {
                    if (icons.Name != "icons" || (icons.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                    foreach (var inner in icons.EnumerateFileSystemInfos())
                        if (++seen > 1000 || inner is DirectoryInfo || !NoticeHistory.OwnName(inner.Name, inIcons: true)) return false;
                }
                else if (!NoticeHistory.OwnName(entry.Name, inIcons: false)) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or PlatformNotSupportedException
                                   or NotSupportedException or InvalidOperationException or ArgumentException) { return false; }
    }

    public static string Describe(FolderTrust trust, bool closable = true) => trust switch
    {
        FolderTrust.Shared when !closable => Loc.S("noticestorage.other_accounts_can_change_the_files"),
        FolderTrust.Linked => Loc.S("noticestorage.this_folder_is_a_link_so"),
        FolderTrust.Foreign => Loc.S("noticestorage.this_folder_belongs_to_another_account"),
        FolderTrust.Shared => Loc.S("noticestorage.other_accounts_can_change_the_files_2"),
        _ => ""
    };

    public static void MakePrivate(string folder)
    {
        try
        {
            var user = WindowsIdentity.GetCurrent().User;
            if (user is null) return;
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(folder).SetAccessControl(security);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PrivilegeNotHeldException or InvalidOperationException) { }
    }

    public static void MoveLegacy(string folder)
    {
        var legacy = InstallFolder;
        if (!Move(legacy, folder)) return;
        try { if (Directory.Exists(legacy) && !Directory.EnumerateFileSystemEntries(legacy).Any()) Directory.Delete(legacy); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static bool Move(string from, string folder)
    {
        if (string.Equals(Path.GetFullPath(from), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            if (NoticeHistory.Linked(from)) return false;
            var file = Path.Combine(from, "notices.dat");
            var target = Path.Combine(folder, "notices.dat");
            if (!File.Exists(file) || File.Exists(target) || NoticeHistory.Linked(file)) return false;
            Directory.CreateDirectory(folder);
            File.Move(file, target);
            var icons = Path.Combine(from, "icons");
            if (Directory.Exists(icons) && !NoticeHistory.Linked(icons))
            {
                var into = Path.Combine(folder, "icons");
                Directory.CreateDirectory(into);
                foreach (var icon in Directory.EnumerateFiles(icons, "*.png"))
                {
                    if (!NoticeHistory.OwnName(Path.GetFileName(icon), inIcons: true) || NoticeHistory.Linked(icon)) continue;
                    var moved = Path.Combine(into, Path.GetFileName(icon));
                    if (!File.Exists(moved)) File.Move(icon, moved); else File.Delete(icon);
                }
            }
            NoticeIcons.DeleteStored(from);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
