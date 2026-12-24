using System.Text.RegularExpressions;

namespace TerrariaWorldSwitcher;

//Which files make up a world, and which world a file belongs to.
//  vanilla:     Name.wld,  Name.wld.bak,  Name.wld.bak2
//  tModLoader:  the same plus Name.twld, Name.twld.bak
//The old code split on the first dot, which also grabbed unrelated files and broke on names containing a dot.
public static partial class WorldFiles
{
    [GeneratedRegex(@"^(?<name>.+?)\.(?:wld|twld)(?:\.bak\d*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WorldFilePattern();

    public static bool TryGetWorldName(string fileName, out string worldName)
    {
        worldName = "";

        //a bare file name only: no folders, nothing the file system refuses
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        if (fileName != Path.GetFileName(fileName)) return false;
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(':')) return false;
        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;

        var match = WorldFilePattern().Match(fileName);
        if (!match.Success) return false;

        worldName = match.Groups["name"].Value;
        return worldName.Trim().Length > 0 && worldName != "." && worldName != "..";
    }

    //the file the game actually loads, a world without it is not a world
    public static string MainFile(string worldName) => worldName + ".wld";
}
