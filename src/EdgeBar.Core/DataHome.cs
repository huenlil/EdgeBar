using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeBar.Core;

public enum DataPart { Agenda, Shelf, Notices, Updates, Themes, Backups }

public sealed record DataLeftoverFile(string Path, string Reason);

public sealed record DataLeftover(string Folder, IReadOnlyList<DataLeftoverFile> Files);

public sealed record DataPlaces
{
    public string? Root { get; init; }
    public IReadOnlyDictionary<DataPart, string> Parts { get; init; } = new Dictionary<DataPart, string>();
    public DataLeftover? Leftover { get; init; }

    public static DataPlaces Defaults { get; } = new();
    public DataPlaces WithPart(DataPart part, string? folder)
    {
        var parts = new Dictionary<DataPart, string>(Parts);
        if (folder is null) parts.Remove(part); else parts[part] = folder;
        return this with { Parts = parts };
    }
}

public static class DataHome
{
    public const string FolderName = "EdgeBar", PlaceFile = "data-location.json";
    public const string MoveRequestFile = "data-move.json", MoveResultFile = "data-move-result.json";

    public static string Default { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
    public static DataPlaces Places { get; private set; } = DataPlaces.Defaults;
    public static string Root => Places.Root ?? Default;
    public static bool Moved => Places.Root is not null;

    public static string Folder(DataPart part) => Places.Parts.TryGetValue(part, out var folder) ? folder : Root;
    public static bool KeptApart(DataPart part) => Places.Parts.ContainsKey(part);

    public static Exception? FolderError(string folder)
    {
        try
        {
            using var items = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            items.MoveNext();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex; }
    }

    public static IReadOnlyList<string> Names(DataPart part) => part switch
    {
        DataPart.Agenda => ["agenda"],
        DataPart.Shelf => ["shelf.dat", "shelf"],
        DataPart.Notices => ["notices"],
        DataPart.Updates => ["updates"],
        DataPart.Themes => ["themes"],
        _ => ["backups"],
    };

    public static readonly IReadOnlySet<string> StaysHome = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { PlaceFile, PlaceFile + ".tmp", MoveRequestFile, MoveResultFile, MoveResultFile + ".tmp", "notice-banners.json", "notice-banners.json.bak" };

    public static void UseDefault(string folder) { Default = folder; Places = DataPlaces.Defaults; }

    public static string PlacePath => Path.Combine(Default, PlaceFile);

    public static DataPlaces Load()
    {
        Places = Read(PlacePath);
        return Places;
    }

    public static DataPlaces Read(string path)
    {
        PlaceFileData file;
        try
        {
            file = JsonSerializer.Deserialize<PlaceFileData>(File.ReadAllText(path), Json) ?? throw new InvalidDataException();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return DataPlaces.Defaults; }
        catch (JsonException ex) { throw new InvalidDataException(PlaceFile, ex); }

        if (file.Root is not null && !Usable(file.Root)) throw new InvalidDataException(PlaceFile);
        var parts = new Dictionary<DataPart, string>();
        foreach (var (name, folder) in file.Parts ?? [])
        {
            if (!Enum.TryParse<DataPart>(name, true, out var part) || !Enum.IsDefined(part)) continue;
            if (!Usable(folder)) throw new InvalidDataException(PlaceFile);
            parts[part] = folder;
        }
        DataLeftover? leftover = null;
        if (file.Leftover is { } left)
        {
            if (!Usable(left.Folder) || left.Files is not { Count: > 0 } files || files.Any(f => f?.Path is not { Length: > 0 }))
                throw new InvalidDataException(PlaceFile);
            leftover = new(left.Folder!, files.Select(f => new DataLeftoverFile(f.Path!, f.Reason ?? "")).ToList());
        }
        if (file.Root is null && file.Parts is not { Count: > 0 } && leftover is null) throw new InvalidDataException(PlaceFile);
        return new DataPlaces { Root = file.Root, Parts = parts, Leftover = leftover };
    }

    public static bool TryLoad([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out Exception? error)
    {
        try { Load(); error = null; return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { error = ex; return false; }
    }

    public static void Save(DataPlaces places)
    {
        Directory.CreateDirectory(Default);
        string path = PlacePath;
        if (places.Root is null && places.Parts.Count == 0 && places.Leftover is null)
        {
            File.Delete(path);
            Places = places;
            return;
        }
        var file = new PlaceFileData
        {
            Root = places.Root,
            Parts = places.Parts.ToDictionary(pair => pair.Key.ToString().ToLowerInvariant(), pair => pair.Value),
            Leftover = places.Leftover is { } left ? new() { Folder = left.Folder, Files = [.. left.Files.Select(f => new LeftoverFileData { Path = f.Path, Reason = f.Reason })] } : null,
        };
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(file, Json));
        File.Move(temp, path, true);
        Places = places;
    }

    private static bool Usable(string? folder) => folder is { Length: > 0 } && FullPath(folder) is not null && Path.IsPathFullyQualified(folder);

    public static string? FullPath(string text)
    {
        text = text.Trim().Trim('"').Trim();
        if (text.Length == 0 || !Path.IsPathFullyQualified(text)) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(text)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    public static bool CanHoldData(string folder)
    {
        try
        {
            if (!Directory.Exists(folder) || File.Exists(Path.Combine(folder, "settings.json"))) return true;
            return DataMove.Entries(folder, null, StaysHome).Count == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    public static bool Within(string inner, string folder)
    {
        string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(inner)) + Path.DirectorySeparatorChar;
        string b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed class PlaceFileData
    {
        [JsonPropertyName("root")] public string? Root { get; set; }
        [JsonPropertyName("parts")] public Dictionary<string, string>? Parts { get; set; }
        [JsonPropertyName("leftover")] public LeftoverData? Leftover { get; set; }
    }
    private sealed class LeftoverData
    {
        [JsonPropertyName("folder")] public string? Folder { get; set; }
        [JsonPropertyName("files")] public List<LeftoverFileData>? Files { get; set; }
    }
    private sealed class LeftoverFileData
    {
        [JsonPropertyName("path")] public string? Path { get; set; }
        [JsonPropertyName("reason")] public string? Reason { get; set; }
    }
}
