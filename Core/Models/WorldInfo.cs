namespace TerrariaWorldSwitcher;

public class WorldInfo
{
    //file name without extension (My_World for My_World.wld). This is the world's identity on disk.
    public required string Name { get; init; }

    //the name shown in game, read from the .wld header. Falls back to Name when it can't be read.
    public string DisplayName { get; init; } = "";

    public GameEdition Edition { get; init; }

    //folder the files are in right now (the game's Worlds folder, or our disabled_worlds folder)
    public required string Directory { get; init; }

    //file names only, relative to Directory (.wld, .twld and their .bak backups)
    public List<string> Files { get; init; } = new();

    public string Title => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;

    public IEnumerable<string> FilePaths => Files.Select(f => Path.Combine(Directory, f));

    public long TotalBytes => FilePaths.Where(File.Exists).Sum(p => new FileInfo(p).Length);

    public DateTime LastModified =>
        FilePaths.Where(File.Exists).Select(File.GetLastWriteTime).DefaultIfEmpty(DateTime.MinValue).Max();
}
