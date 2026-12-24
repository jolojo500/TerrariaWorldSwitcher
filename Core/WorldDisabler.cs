namespace TerrariaWorldSwitcher;

public static class WorldDisabler
{
    //Moves a world out of the game's folder so it can't be played here anymore (someone else hosts it now).
    //Nothing is deleted: it sits in disabled_worlds until it is restored or the world comes back.
    public static string Disable(AppPaths paths, WorldInfo world)
    {
        string disabledDir = Path.Combine(paths.DisabledWorldsFor(world.Edition), world.Name);
        Directory.CreateDirectory(disabledDir);

        var moved = new List<string>();

        try
        {
            foreach (var file in world.Files)
            {
                string source = Path.Combine(world.Directory, file);
                string destination = Path.Combine(disabledDir, file);

                File.Move(source, destination, overwrite: true);
                moved.Add(file);
            }
        }
        catch
        {
            //a locked file (game still open) must not leave half a world on each side: put back what moved
            foreach (var file in moved)
            {
                try
                {
                    File.Move(Path.Combine(disabledDir, file), Path.Combine(world.Directory, file), overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    //nothing more we can do, the file is still in disabled_worlds
                }
            }

            throw;
        }

        return disabledDir;
    }

    //The world came back from the rotation: the copy we kept while it was away is outdated now.
    //(It is not lost, every hand-off also leaves a zip in old_worlds.)
    public static void RemoveDisabledCopy(AppPaths paths, GameEdition edition, string worldName)
    {
        string disabledDir = Path.Combine(paths.DisabledWorldsFor(edition), worldName);

        try
        {
            if (Directory.Exists(disabledDir))
                Directory.Delete(disabledDir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            //it just stays listed as a disabled world, the user can still restore or ignore it
        }
    }
}
