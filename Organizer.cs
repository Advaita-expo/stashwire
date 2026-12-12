using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskSort;

public enum SortMode { Category, Extension, Name }
public enum MatchMode { Contains, StartsWith, EndsWith, Exact }
public enum MoveState { Planned, Moving, Moved, Failed, Restoring, Restored, UndoBlocked }

public sealed record NameRule(string Pattern, MatchMode Match, string Folder)
{
    [JsonIgnore]
    public string MatchLabel => Match switch
    {
        MatchMode.StartsWith => "Starts with",
        MatchMode.EndsWith => "Ends with",
        MatchMode.Exact => "Is exactly",
        _ => "Contains"
    };

    public bool Matches(string name) => Match switch
    {
        MatchMode.StartsWith => name.StartsWith(Pattern, StringComparison.OrdinalIgnoreCase),
        MatchMode.EndsWith => name.EndsWith(Pattern, StringComparison.OrdinalIgnoreCase),
        MatchMode.Exact => name.Equals(Pattern, StringComparison.OrdinalIgnoreCase),
        _ => name.Contains(Pattern, StringComparison.OrdinalIgnoreCase)
    };
}

public sealed record FileStamp(long Size, DateTime LastWriteUtc, DateTime CreationUtc)
{
    public static FileStamp Read(FileInfo file) => new(file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc);
}

public sealed record FileMove(string Source, string Destination, FileStamp Stamp)
{
    [JsonIgnore] public string Name => Path.GetFileName(Source);
    [JsonIgnore] public string Folder => Path.GetFileName(Path.GetDirectoryName(Destination))!;
    [JsonIgnore] public string TargetName => Path.GetFileName(Destination);
    [JsonIgnore] public string TargetLabel => TargetName == Name ? Folder : $"{Folder}  ·  {TargetName}";
    [JsonIgnore] public string SizeLabel => Organizer.FormatSize(Stamp.Size);
}

public sealed record Plan(string Root, IReadOnlyList<FileMove> Moves, int Unmatched, int Protected, int Unavailable);
public sealed record MoveEvent(int Index, MoveState State, string? Detail = null);
public sealed record Batch(Guid Id, DateTimeOffset Started, string Root, SortMode Mode, FileMove[] Moves)
{
    [JsonIgnore] public Dictionary<int, MoveEvent> Events { get; } = [];
    [JsonIgnore] public int MovedCount => Events.Values.Count(e => e.State is MoveState.Moved or MoveState.UndoBlocked);
    [JsonIgnore] public int RestoredCount => Events.Values.Count(e => e.State is MoveState.Restored);
    [JsonIgnore] public int ReviewCount => Events.Values.Count(e => e.State is MoveState.Moving or MoveState.Restoring);
    [JsonIgnore] public string Summary => $"{MovedCount} moved  ·  {RestoredCount} restored  ·  {Moves.Length} planned";
    [JsonIgnore] public string WhenLabel => Started.ToLocalTime().ToString("dd MMM yyyy  ·  h:mm tt", CultureInfo.CurrentCulture);
    [JsonIgnore] public string ModeLabel => Mode switch
    {
        SortMode.Category => "By category",
        SortMode.Extension => "By extension",
        _ => "By filename"
    };
}

public static class Organizer
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    private static readonly (string Folder, string Extensions)[] Categories =
    [
        ("Documents", "pdf doc docx docm odt rtf txt md pages epub mobi"),
        ("Images", "jpg jpeg jfif png gif webp bmp svg ico heic heif tiff tif raw dng avif"),
        ("Spreadsheets", "xls xlsx xlsm ods csv tsv numbers"),
        ("Presentations", "ppt pptx pptm odp key"),
        ("Video", "mp4 mov m4v avi mkv webm wmv mpg mpeg"),
        ("Audio", "mp3 wav m4a flac ogg aac wma opus"),
        ("Archives", "zip rar 7z tar gz bz2 xz tgz cab"),
        ("Installers", "exe msi msix appx appxbundle msixbundle"),
        ("Code", "js ts jsx tsx cs py rb go rs java cpp c h hpp swift html css scss json yaml yml xml sql ps1 sh bat cmd toml"),
        ("Design", "psd ai eps fig sketch xd indd blend")
    ];

    private static readonly Dictionary<string, string> FolderByExtension = Categories
        .SelectMany(category => category.Extensions.Split(' ').Select(extension => (extension, category.Folder)))
        .ToDictionary(item => item.extension, item => item.Folder, StringComparer.OrdinalIgnoreCase);

    public static string FormatSize(long size)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var unit = 0;
        double value = size;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.#} {units[unit]}";
    }

    public static bool ValidFolderName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name != name.Trim()
            || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;

        var firstPart = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (firstPart is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")
            return false;
        return !(firstPart.Length == 4 && (firstPart.StartsWith("COM") || firstPart.StartsWith("LPT"))
            && "123456789¹²³".Contains(firstPart[3]));
    }

    public static Plan Scan(string source, SortMode mode, IReadOnlyList<NameRule> rules)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var directory = new DirectoryInfo(root);
        var moves = new List<FileMove>();
        var reserved = new HashSet<string>(Paths);
        var unavailableFolders = new HashSet<string>(Paths);
        var checkedFolders = new HashSet<string>(Paths);
        int unmatched = 0, protectedFiles = 0, unavailable = 0;

        foreach (var file in directory.EnumerateFiles().OrderBy(file => file.Name, Paths))
        {
            try
            {
                if (IsProtected(file))
                {
                    protectedFiles++;
                    continue;
                }

                var extension = (file.Extension == file.Name ? "" : file.Extension.TrimStart('.'));
                var folderName = mode switch
                {
                    SortMode.Category => FolderByExtension.GetValueOrDefault(extension, "Other files"),
                    SortMode.Extension => extension.Length == 0 ? "No extension" :
                        ValidFolderName(extension.ToUpperInvariant()) ? extension.ToUpperInvariant() : "Other extensions",
                    _ => rules.FirstOrDefault(rule => rule.Matches(file.Name))?.Folder
                };
                if (folderName is null)
                {
                    unmatched++;
                    continue;
                }
                if (!ValidFolderName(folderName))
                {
                    unavailable++;
                    continue;
                }

                var folder = Path.Combine(root, folderName);
                if (checkedFolders.Add(folder))
                {
                    try { CheckFolder(folder); }
                    catch (Exception error) when (IsFileError(error)) { unavailableFolders.Add(folder); }
                }
                if (unavailableFolders.Contains(folder))
                {
                    unavailable++;
                    continue;
                }

                var destination = AvailableName(folder, file.Name, reserved);
                moves.Add(new FileMove(file.FullName, destination, FileStamp.Read(file)));
                reserved.Add(destination);
            }
            catch (Exception error) when (IsFileError(error))
            {
                unavailable++;
            }
        }
        return new Plan(root, moves, unmatched, protectedFiles, unavailable);
    }

    public static void Move(FileMove change, bool restore)
    {
        var from = restore ? change.Destination : change.Source;
        var to = restore ? change.Source : change.Destination;
        var folder = Path.GetDirectoryName(change.Destination)!;
        CheckFolder(folder);

        var file = new FileInfo(from);
        if (!file.Exists)
            throw new IOException("The file is no longer in its expected location.");
        if (IsProtected(file))
            throw new IOException("The file is now hidden, a system file, a shortcut, or a link.");
        if (FileStamp.Read(file) != change.Stamp)
            throw new IOException("The file has changed since it was recorded.");
        if (Path.Exists(to))
            throw new IOException(restore ? "The original location already contains an item with this name."
                : "The destination now contains an item with this name. Preview again to pick a new name.");

        if (!restore)
        {
            Directory.CreateDirectory(folder);
            CheckFolder(folder);
        }
        File.Move(from, to, overwrite: false);
    }

    public static bool IsFileError(Exception error) =>
        error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static bool IsProtected(FileInfo file) =>
        (file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 ||
        string.Equals(file.FullName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ||
        file.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
        file.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase) ||
        file.Extension.Equals(".website", StringComparison.OrdinalIgnoreCase) ||
        ((file.Attributes & FileAttributes.ReparsePoint) != 0 && file.LinkTarget is not null);

    private static void CheckFolder(string folder)
    {
        var directory = new DirectoryInfo(folder);
        try
        {
            var attributes = File.GetAttributes(folder);
            if ((attributes & FileAttributes.Directory) == 0 || directory.LinkTarget is not null)
                throw new IOException("The destination is a file or a folder link.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private static string AvailableName(string folder, string name, HashSet<string> reserved)
    {
        var proposed = Path.Combine(folder, name);
        if (!reserved.Contains(proposed) && !Path.Exists(proposed))
            return proposed;

        var extension = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        for (int suffix = 2; ; suffix++)
        {
            var affix = $" ({suffix}){extension}";
            if (affix.Length >= 255)
                throw new IOException("The filename is too long to add a collision suffix.");
            var take = Math.Min(255 - affix.Length, stem.Length);
            if (take > 0 && char.IsHighSurrogate(stem[take - 1]))
                take--;
            proposed = Path.Combine(folder, stem[..take] + affix);
            if (!reserved.Contains(proposed) && !Path.Exists(proposed))
                return proposed;
        }
    }
}

public sealed class DeskStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private string RulesPath => Path.Combine(directory, "rules.json");
    private string RunPath(Guid id) => Path.Combine(directory, $"{id:N}.json");
    private string JournalPath(Guid id) => Path.Combine(directory, $"{id:N}.jsonl");

    public List<NameRule> ReadRules() => File.Exists(RulesPath)
        ? JsonSerializer.Deserialize<List<NameRule>>(File.ReadAllText(RulesPath), Json) ?? []
        : [];

    public void SaveRules(List<NameRule> rules) => WriteJson(RulesPath, rules);

    public List<Batch> ReadHistory()
    {
        if (!Directory.Exists(directory))
            return [];

        var batches = new List<Batch>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _))
                continue;
            var batch = JsonSerializer.Deserialize<Batch>(File.ReadAllText(path), Json);
            if (batch is null)
                continue;
            var journal = JournalPath(batch.Id);
            if (File.Exists(journal))
            {
                foreach (var line in File.ReadLines(journal))
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    MoveEvent? entry;
                    try { entry = JsonSerializer.Deserialize<MoveEvent>(line, Json); }
                    catch (JsonException) { continue; }
                    if (entry is not null && entry.Index >= 0 && entry.Index < batch.Moves.Length)
                        batch.Events[entry.Index] = entry;
                }
            }
            batches.Add(batch);
        }
        return batches.OrderByDescending(batch => batch.Started).ToList();
    }

    public Batch Apply(string root, SortMode mode, FileMove[] moves)
    {
        var batch = new Batch(Guid.NewGuid(), DateTimeOffset.Now, root, mode, moves);
        WriteJson(RunPath(batch.Id), batch);
        Run(batch, Enumerable.Range(0, moves.Length), restore: false);
        return batch;
    }

    public void Undo(Batch batch)
    {
        var indexes = batch.Events.Values
            .Where(entry => entry.State is MoveState.Moved or MoveState.UndoBlocked)
            .Select(entry => entry.Index).OrderDescending().ToArray();
        Run(batch, indexes, restore: true);
    }

    private void Run(Batch batch, IEnumerable<int> indexes, bool restore)
    {
        using var stream = new FileStream(JournalPath(batch.Id), FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream);

        // A separator isolates any incomplete line left by a previous interrupted write.
        writer.WriteLine();
        foreach (int index in indexes)
        {
            Record(new MoveEvent(index, restore ? MoveState.Restoring : MoveState.Moving));
            try
            {
                Organizer.Move(batch.Moves[index], restore);
            }
            catch (Exception error) when (Organizer.IsFileError(error))
            {
                Record(new MoveEvent(index, restore ? MoveState.UndoBlocked : MoveState.Failed, error.Message));
                continue;
            }
            Record(new MoveEvent(index, restore ? MoveState.Restored : MoveState.Moved));
        }

        void Record(MoveEvent entry)
        {
            writer.WriteLine(JsonSerializer.Serialize(entry, Json));
            writer.Flush();
            stream.Flush(flushToDisk: true);
            batch.Events[entry.Index] = entry;
        }
    }

    private void WriteJson<T>(string path, T data)
    {
        Directory.CreateDirectory(directory);
        var temp = $"{path}.tmp";
        try
        {
            using (var stream = File.Create(temp))
            {
                JsonSerializer.Serialize(stream, data, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
