namespace EdgeBar.Core;

public sealed record DataFile(string Relative, long Length, DateTime Written = default);

public sealed class DataMoveException(string reason, string path, Exception? inner = null)
    : IOException(inner?.Message ?? reason, inner)
{
    public string Reason { get; } = reason;
    public string FilePath { get; } = path;
}

public static class DataMove
{
    public const string DiskFull = "disk-full", InUse = "in-use", Denied = "denied", Missing = "missing", Mismatch = "mismatch",
        Exists = "exists", Other = "other", Cancelled = "cancelled",
        NotCopied = "not-copied", Changed = "changed";

    public static List<string> Entries(string from, IReadOnlyList<string>? names, IReadOnlySet<string> skip)
    {
        if (!Directory.Exists(from)) return [];
        if (names is not null)
        {
            var present = new List<string>();
            foreach (string name in names)
            {
                string path = Path.Combine(from, name);
                try
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new UnauthorizedAccessException(path);
                    present.Add(name);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
            }
            return present;
        }
        var info = new DirectoryInfo(from);
        return [.. info.EnumerateFileSystemInfos("*", Shallow).Where(entry => !Linked(entry) && !skip.Contains(entry.Name)).Select(entry => entry.Name)];
    }

    public static (List<DataFile> Files, List<string> Folders) List(string from, IEnumerable<string> entries)
    {
        var files = new List<DataFile>(); var folders = new List<string>();
        foreach (var name in entries)
        {
            string path = Path.Combine(from, name);
            if (File.Exists(path)) { files.Add(new(name, new FileInfo(path).Length)); continue; }
            if (!Directory.Exists(path)) continue;
            folders.Add(name);
            Walk(new DirectoryInfo(path), entry =>
            {
                if (Linked(entry)) return;
                string relative = Path.GetRelativePath(from, entry.FullName);
                if (entry is FileInfo file) files.Add(new(relative, file.Length)); else folders.Add(relative);
            });
        }
        return (files, folders);
    }

    private static void Walk(DirectoryInfo folder, Action<FileSystemInfo> visit)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos("*", Shallow).ToList())
        {
            visit(entry);
            if (entry is DirectoryInfo inner && !Linked(inner)) Walk(inner, visit);
        }
    }
    private static bool Linked(FileSystemInfo entry) => (entry.Attributes & FileAttributes.ReparsePoint) != 0;
    private static readonly EnumerationOptions Shallow = new() { RecurseSubdirectories = false, AttributesToSkip = 0, IgnoreInaccessible = false };

    public sealed class Copy(string from, string to)
    {
        private readonly List<string> _files = [], _folders = [];
        private readonly List<DataFile> _copied = [];
        public IReadOnlyList<DataFile> Copied => _copied;
        public int Retries { get; set; } = 6;
        public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

        public void Run(List<DataFile> files, List<string> folders, Action<int, long>? progress, CancellationToken stop)
        {
            MakeFolder(to);
            foreach (var folder in folders) MakeFolder(Path.Combine(to, folder));
            int done = 0; long bytes = 0;
            foreach (var file in files)
            {
                if (stop.IsCancellationRequested) throw new DataMoveException(Cancelled, file.Relative);
                string source = Path.Combine(from, file.Relative), target = Path.Combine(to, file.Relative);
                MakeFolder(Path.GetDirectoryName(target)!);
                if (File.Exists(target)) throw new DataMoveException(Exists, file.Relative);
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        var now = new FileInfo(source);
                        var taken = file with { Length = now.Length, Written = now.LastWriteTimeUtc };
                        File.Copy(source, target, false); _files.Add(target); _copied.Add(taken); break;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        if (File.Exists(target) && !_files.Contains(target)) _files.Add(target);
                        string reason = Reason(ex);
                        if (reason == InUse && attempt < Retries && !stop.IsCancellationRequested) { Thread.Sleep(RetryDelay); continue; }
                        throw new DataMoveException(reason, file.Relative, ex);
                    }
                }
                done++; bytes += file.Length;
                progress?.Invoke(done, bytes);
            }
        }

        private void MakeFolder(string folder)
        {
            if (Directory.Exists(folder)) return;
            var made = new List<string>();
            for (var at = folder; at is not null && !Directory.Exists(at); at = Path.GetDirectoryName(at)) made.Insert(0, at);
            try { Directory.CreateDirectory(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new DataMoveException(Reason(ex), Path.GetRelativePath(to, folder), ex); }
            _folders.AddRange(made);
        }

        public int Undo()
        {
            int left = 0;
            foreach (var file in _files)
                try { if (File.Exists(file)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); } }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left++; }
            for (int i = _folders.Count - 1; i >= 0; i--)
                try { if (Directory.Exists(_folders[i]) && !Directory.EnumerateFileSystemEntries(_folders[i]).Any()) Directory.Delete(_folders[i]); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _files.Clear(); _folders.Clear();
            return left;
        }
    }

    public static void Verify(string to, IEnumerable<DataFile> files)
    {
        foreach (var file in files)
        {
            var info = new FileInfo(Path.Combine(to, file.Relative));
            if (!info.Exists || info.Length != file.Length) throw new DataMoveException(Mismatch, file.Relative);
        }
    }

    public static List<DataLeftoverFile> Delete(string from, IEnumerable<string> entries)
    {
        var left = new List<DataLeftoverFile>();
        void Remove(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(new(Path.GetRelativePath(from, path), Reason(ex))); }
        }
        foreach (var name in entries)
        {
            string path = Path.Combine(from, name);
            if (File.Exists(path)) { Remove(path); continue; }
            if (!Directory.Exists(path)) continue;
            try
            {
                var folders = new List<string> { path };
                Walk(new DirectoryInfo(path), entry =>
                {
                    if (entry is FileInfo) Remove(entry.FullName);
                    else if (Linked(entry))
                        try { Directory.Delete(entry.FullName); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(new(Path.GetRelativePath(from, entry.FullName), Reason(ex))); }
                    else folders.Add(entry.FullName);
                });
                foreach (var folder in folders.OrderByDescending(folder => folder.Length))
                    try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(new(name, Reason(ex))); }
        }
        return left;
    }

    public static List<DataLeftoverFile> DeleteCopied(string from, IReadOnlyList<string>? names, IReadOnlyList<DataFile> copied)
    {
        var left = new List<DataLeftoverFile>();
        var used = DataHome.InUse(from, DataHome.Places);
        foreach (var file in copied)
            if (!used(file.Relative) && Remove(from, new(file.Relative, "") { Length = file.Length, Written = file.Written }) is { } stays) left.Add(stays);
        var listed = left.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string name in Entries(from, names, DataHome.StaysHome))
                try
                {
                    RemoveEmptyTree(Path.Combine(from, name));
                    foreach (string path in Under(from, name))
                        if (!listed.Contains(path) && !used(path)) left.Add(new(path, NotCopied));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(new(name, Reason(ex))); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return left;
    }

    public static int CleanLeftover()
    {
        lock (Cleaning)
        {
            if (DataHome.Places.Leftover is not { } leftover) return 0;
            var left = DeleteAgain(leftover);
            if (left.SequenceEqual(leftover.Files)) return left.Count;
            try { DataHome.Save(DataHome.Places with { Leftover = left.Count > 0 ? leftover with { Files = left } : null }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return left.Count;
        }
    }
    private static readonly Lock Cleaning = new();

    public static List<DataLeftoverFile> DeleteAgain(DataLeftover leftover)
    {
        string folder = leftover.Folder;
        if (!Directory.Exists(Path.GetPathRoot(folder))) return [.. leftover.Files];
        var left = new List<DataLeftoverFile>(); var gone = new List<string>();
        var used = DataHome.InUse(folder, DataHome.Places);
        foreach (var file in leftover.Files)
        {
            if (used(file.Path)) continue;
            if (!DataRemoval.SafeEntry(folder, file.Path)) { left.Add(file.Reason == NotCopied ? file : file with { Reason = Denied }); continue; }
            string path = Path.Combine(folder, file.Path);
            if (!Directory.Exists(path))
            {
                if (Remove(folder, file) is { } stays) left.Add(stays); else gone.Add(file.Path);
                continue;
            }
            try
            {
                foreach (string one in Under(folder, file.Path))
                    if (!used(one) && Remove(folder, new(one, "")) is { } stays) left.Add(stays);
                RemoveEmptyTree(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(file with { Reason = Reason(ex) }); }
        }
        RemoveEmptyFolders(folder, gone);
        return [.. left.DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase)];
    }

    private static DataLeftoverFile? Remove(string folder, DataLeftoverFile file)
    {
        string path = Path.Combine(folder, file.Path);
        try
        {
            using var hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1);
            var old = new FileInfo(path);
            if (old.Length != file.Length || old.LastWriteTimeUtc != file.Written)
            {
                var current = new FileInfo(DataHome.Current(file.Path));
                if (!current.Exists) return new(file.Path, NotCopied);
                if (old.Length != current.Length || old.LastWriteTimeUtc != current.LastWriteTimeUtc) return new(file.Path, Changed);
            }
            if (old.IsReadOnly) old.IsReadOnly = false;
            File.Delete(path);
            return null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return file with { Reason = Reason(ex) }; }
    }

    private static List<string> Under(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        if (File.Exists(path)) return [name];
        var found = new List<string>();
        if (Directory.Exists(path))
            Walk(new DirectoryInfo(path), entry => { if (entry is FileInfo || Linked(entry)) found.Add(Path.GetRelativePath(folder, entry.FullName)); });
        return found;
    }

    private static void RemoveEmptyTree(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var inner in new DirectoryInfo(folder).EnumerateDirectories("*", Shallow).ToList())
            if (!Linked(inner)) RemoveEmptyTree(inner.FullName);
        RemoveIfEmpty(folder);
    }

    public static void RemoveEmptyFolders(string from, IEnumerable<string> paths)
    {
        var folders = paths.SelectMany(path =>
        {
            var list = new List<string>();
            for (var at = Path.GetDirectoryName(path); !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at)) list.Add(at);
            return list;
        }).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(folder => folder.Length);
        foreach (var folder in folders)
            try { string full = Path.Combine(from, folder); if (Directory.Exists(full) && !Directory.EnumerateFileSystemEntries(full).Any()) Directory.Delete(full); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void RemoveIfEmpty(string folder)
    {
        try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static string Reason(Exception error)
    {
        if (error is DataMoveException moved) return moved.Reason;
        if (error is UnauthorizedAccessException) return Denied;
        if (error is FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException) return Missing;
        int code = error.HResult & 0xFFFF;
        return code switch
        {
            32 or 33 => InUse,
            39 or 112 => DiskFull,
            80 or 183 => Exists,
            2 or 3 or 15 or 21 or 53 or 67 => Missing,
            5 => Denied,
            _ => Other,
        };
    }
}
