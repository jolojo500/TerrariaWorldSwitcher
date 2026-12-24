namespace TerrariaWorldSwitcher;

public static class WorldScanner
{
    //The worlds the game can see right now, for one edition
    public static List<WorldInfo> GetWorlds(AppPaths paths, GameEdition edition) =>
        ScanDirectory(paths.WorldsFor(edition), edition);

    public static WorldInfo? Find(AppPaths paths, GameEdition edition, string worldName) =>
        GetWorlds(paths, edition)
            .FirstOrDefault(w => string.Equals(w.Name, worldName, StringComparison.OrdinalIgnoreCase));

    public static List<WorldInfo> ScanDirectory(string directory, GameEdition edition)
    {
        var worlds = new List<WorldInfo>();

        if (!Directory.Exists(directory))
            return worlds;

        var grouped = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in Directory.GetFiles(directory))
        {
            string fileName = Path.GetFileName(path);
            if (!WorldFiles.TryGetWorldName(fileName, out string worldName)) continue;

            if (!grouped.TryGetValue(worldName, out var files))
                grouped[worldName] = files = new List<string>();

            files.Add(fileName);
        }

        foreach (var (worldName, files) in grouped)
        {
            //leftover backups without their .wld are not a world
            string? mainFile = files.FirstOrDefault(f =>
                string.Equals(f, WorldFiles.MainFile(worldName), StringComparison.OrdinalIgnoreCase));
            if (mainFile == null) continue;

            files.Sort(StringComparer.OrdinalIgnoreCase);

            worlds.Add(new WorldInfo
            {
                Name = worldName,
                DisplayName = WorldHeaderReader.TryReadName(Path.Combine(directory, mainFile)) ?? worldName,
                Edition = edition,
                Directory = directory,
                Files = files
            });
        }

        return worlds.OrderBy(w => w.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
