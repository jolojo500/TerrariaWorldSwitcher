using System.IO.Compression;

namespace TerrariaWorldSwitcher;

//BackupOfReplaced: where the world that was already there got archived, null when nothing was replaced
public sealed record InstallResult(WorldInfo World, string? BackupOfReplaced);

//Puts a world zip (received from a friend, or one of our archives) into the game's Worlds folder.
public static class WorldInstaller
{
    public const int MaxEntries = 16;
    public const long MaxTotalBytes = 4L * 1024 * 1024 * 1024;

    public static InstallResult Install(AppPaths paths, string zipPath, GameEdition edition)
    {
        if (!File.Exists(zipPath))
            throw new FileNotFoundException("Archive not found", zipPath);

        string worldsDir = paths.WorldsFor(edition);
        string worldName;
        string? backup = null;

        using (var zip = ZipFile.OpenRead(zipPath))
        {
            //the zip comes from the network: check it only contains one world's files before touching anything
            worldName = Validate(zip);

            Directory.CreateDirectory(worldsDir);

            //never overwrite silently: whatever is there goes to the archive first
            var existing = WorldScanner.Find(paths, edition, worldName);
            if (existing != null)
            {
                backup = WorldArchiver.ArchiveWorld(paths, existing);

                //and gets removed, so old .bak files don't end up next to the new world
                foreach (var path in existing.FilePaths)
                    File.Delete(path);
            }

            foreach (var entry in zip.Entries)
                entry.ExtractToFile(Path.Combine(worldsDir, entry.Name), overwrite: true);
        }

        var world = WorldScanner.Find(paths, edition, worldName)
            ?? throw new InvalidDataException("The world files were extracted but the world can't be found.");

        return new InstallResult(world, backup);
    }

    //Returns the world name, throws InvalidDataException when the zip is not exactly one world
    public static string Validate(ZipArchive zip)
    {
        if (zip.Entries.Count == 0)
            throw new InvalidDataException("The archive is empty.");
        if (zip.Entries.Count > MaxEntries)
            throw new InvalidDataException("The archive has too many files to be a world.");

        string? worldName = null;
        long totalBytes = 0;

        foreach (var entry in zip.Entries)
        {
            //FullName != Name means the entry sits in a folder (or tries to escape with ../)
            if (entry.FullName != entry.Name || !WorldFiles.TryGetWorldName(entry.Name, out string entryWorld))
                throw new InvalidDataException($"The archive contains something that is not a world file: {entry.FullName}");

            if (worldName != null && !string.Equals(worldName, entryWorld, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The archive contains more than one world.");

            worldName = entryWorld;
            totalBytes += entry.Length;
        }

        if (totalBytes > MaxTotalBytes)
            throw new InvalidDataException("The archive is too big to be a world.");

        bool hasMainFile = zip.Entries.Any(e =>
            string.Equals(e.Name, WorldFiles.MainFile(worldName!), StringComparison.OrdinalIgnoreCase));
        if (!hasMainFile)
            throw new InvalidDataException("The archive has no .wld file.");

        return worldName!;
    }
}
