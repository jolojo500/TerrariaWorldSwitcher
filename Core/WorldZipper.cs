using System.IO.Compression;

namespace TerrariaWorldSwitcher;

public static class WorldZipper
{
    //Zips a world's files into the staging folder and returns the zip path.
    //It reads straight from where the world is, the copy-to-staging step is gone
    //(and with it the read-only / file-lock cleanup problems).
    public static string ZipWorld(AppPaths paths, WorldInfo world)
    {
        Directory.CreateDirectory(paths.Staging);

        string zipPath = Path.Combine(paths.Staging, $"{world.Name}_{Guid.NewGuid():N}.zip");

        try
        {
            using var zipFile = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var zip = new ZipArchive(zipFile, ZipArchiveMode.Create);

            foreach (var fileName in world.Files)
            {
                string source = Path.Combine(world.Directory, fileName);

                var entry = zip.CreateEntry(fileName, CompressionLevel.Optimal);
                entry.LastWriteTime = File.GetLastWriteTime(source);

                //ReadWrite share: don't fail just because the game has the file open
                using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var output = entry.Open();
                input.CopyTo(output);
            }
        }
        catch
        {
            TryDelete(zipPath);
            throw;
        }

        return zipPath;
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            //a leftover zip in staging is harmless
        }
    }
}
