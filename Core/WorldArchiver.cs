namespace TerrariaWorldSwitcher;

public sealed record ArchiveInfo(string WorldName, GameEdition Edition, string ZipPath, DateTime Created, long SizeBytes);

public static class WorldArchiver
{
    //every transfer leaves a zip behind, without a limit a daily rotation would eat gigabytes
    public const int MaxArchivesPerWorld = 10;

    //Moves a world zip into old_worlds/<edition>/<world>/<timestamp>.zip
    public static string Archive(AppPaths paths, string zipPath, GameEdition edition, string worldName)
    {
        string worldArchiveDir = Path.Combine(paths.OldWorldsFor(edition), worldName);
        Directory.CreateDirectory(worldArchiveDir);

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        string archivedZipPath = Path.Combine(worldArchiveDir, $"{timestamp}.zip");

        //two archives in the same second (backup + transfer) must not overwrite each other
        for (int i = 2; File.Exists(archivedZipPath); i++)
            archivedZipPath = Path.Combine(worldArchiveDir, $"{timestamp}_{i}.zip");

        File.Move(zipPath, archivedZipPath);
        File.SetLastWriteTime(archivedZipPath, DateTime.Now);

        Prune(worldArchiveDir);

        return archivedZipPath;
    }

    //Safety copy of a world that is about to be replaced or moved
    public static string ArchiveWorld(AppPaths paths, WorldInfo world) =>
        Archive(paths, WorldZipper.ZipWorld(paths, world), world.Edition, world.Name);

    //newest first
    public static List<ArchiveInfo> ListArchives(AppPaths paths, GameEdition edition, string? worldName = null)
    {
        var result = new List<ArchiveInfo>();
        string root = paths.OldWorldsFor(edition);

        if (!Directory.Exists(root))
            return result;

        foreach (var worldDir in Directory.GetDirectories(root))
        {
            string name = Path.GetFileName(worldDir);
            if (worldName != null && !string.Equals(name, worldName, StringComparison.OrdinalIgnoreCase)) continue;

            foreach (var zip in Directory.GetFiles(worldDir, "*.zip"))
            {
                var info = new FileInfo(zip);
                result.Add(new ArchiveInfo(name, edition, zip, info.LastWriteTime, info.Length));
            }
        }

        return result.OrderByDescending(a => a.Created).ThenByDescending(a => a.ZipPath).ToList();
    }

    private static void Prune(string worldArchiveDir)
    {
        var old = Directory.GetFiles(worldArchiveDir, "*.zip")
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTime)
            .ThenByDescending(f => f.Name)
            .Skip(MaxArchivesPerWorld);

        foreach (var file in old)
            WorldZipper.TryDelete(file.FullName);
    }
}
