namespace TerrariaWorldSwitcher;

public static class WorldRestorer
{
    //The worlds we handed over (or disabled by hand) that still have a local copy
    public static List<WorldInfo> ListDisabled(AppPaths paths, GameEdition edition)
    {
        var worlds = new List<WorldInfo>();
        string root = paths.DisabledWorldsFor(edition);

        if (!Directory.Exists(root))
            return worlds;

        foreach (var dir in Directory.GetDirectories(root))
            worlds.AddRange(WorldScanner.ScanDirectory(dir, edition));

        return worlds.OrderBy(w => w.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    //restore a world from an archived zip (old_worlds folder) into the game's Worlds folder
    public static InstallResult RestoreFromArchive(AppPaths paths, string zipPath, GameEdition edition)
    {
        AppStateTracker.SetState(AppState.Restoring);

        var result = WorldInstaller.Install(paths, zipPath, edition);
        MarkAsLocal(paths, result.World);

        AppStateTracker.SetState(AppState.Done);
        return result;
    }

    //restore a world from disabled_worlds back into the game's Worlds folder
    public static InstallResult RestoreDisabledWorld(AppPaths paths, GameEdition edition, string worldName)
    {
        string disabledDir = Path.Combine(paths.DisabledWorldsFor(edition), worldName);

        var disabled = WorldScanner.ScanDirectory(disabledDir, edition)
            .FirstOrDefault(w => string.Equals(w.Name, worldName, StringComparison.OrdinalIgnoreCase))
            ?? throw new DirectoryNotFoundException($"Disabled world '{worldName}' not found");

        AppStateTracker.SetState(AppState.Restoring);

        string worldsDir = paths.WorldsFor(edition);
        Directory.CreateDirectory(worldsDir);

        //same rule as everywhere: a world that is already there gets archived, never overwritten
        string? backup = null;
        var existing = WorldScanner.Find(paths, edition, worldName);
        if (existing != null)
        {
            backup = WorldArchiver.ArchiveWorld(paths, existing);
            foreach (var path in existing.FilePaths)
                File.Delete(path);
        }

        foreach (var file in disabled.Files)
            File.Move(Path.Combine(disabledDir, file), Path.Combine(worldsDir, file), overwrite: true);

        //cleanup of empty folder
        if (!Directory.EnumerateFileSystemEntries(disabledDir).Any())
            Directory.Delete(disabledDir);

        var world = WorldScanner.Find(paths, edition, worldName)
            ?? throw new IOException("The world files were moved but the world can't be found.");

        MarkAsLocal(paths, world);

        AppStateTracker.SetState(AppState.Done);
        return new InstallResult(world, backup);
    }

    //the world is playable here again, so it is no longer "with someone else"
    private static void MarkAsLocal(AppPaths paths, WorldInfo world)
    {
        var history = WorldHistoryStore.Load(paths, world.Edition, world.Name);
        if (history.HandedTo == null) return;

        history.HandedTo = null;
        history.HandedAt = null;
        WorldHistoryStore.Save(paths, world.Edition, world.Name, history);
    }
}
