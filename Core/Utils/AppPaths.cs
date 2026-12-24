namespace TerrariaWorldSwitcher;

//Every folder the app touches. It is an object (and not static like before) so two "machines"
//can live in one process, which is how the transfer tests work.
public sealed class AppPaths
{
    //Override the game's save folder / our data folder. Handy for testing, and for people
    //who run Terraria with -savedirectory.
    public const string TerrariaDirEnvVar = "TWS_TERRARIA_DIR";
    public const string DataDirEnvVar = "TWS_DATA_DIR";

    //Terraria's save folder (the one containing Worlds, Players, tModLoader...)
    public string TerrariaRoot { get; }

    //Our own folder. It used to be the current directory, which changes depending on how the app is launched.
    public string DataRoot { get; }

    public AppPaths(string terrariaRoot, string dataRoot)
    {
        TerrariaRoot = Path.GetFullPath(terrariaRoot);
        DataRoot = Path.GetFullPath(dataRoot);
    }

    public static AppPaths Default { get; } = CreateDefault();

    private static AppPaths CreateDefault()
    {
        string? terraria = Environment.GetEnvironmentVariable(TerrariaDirEnvVar);
        if (string.IsNullOrWhiteSpace(terraria))
            terraria = DefaultTerrariaRoot();

        string? data = Environment.GetEnvironmentVariable(DataDirEnvVar);
        if (string.IsNullOrWhiteSpace(data))
        {
            data = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TerrariaWorldSwitcher"
            );
        }

        return new AppPaths(terraria, data);
    }

    public static string DefaultTerrariaRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "My Games",
                "Terraria"
            );
        }

        //Linux: $XDG_DATA_HOME/Terraria (~/.local/share/Terraria)
        //macOS: ~/Library/Application Support/Terraria
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Terraria"
        );
    }

    //The game's Worlds folder for an edition
    public string WorldsFor(GameEdition edition) =>
        edition == GameEdition.Vanilla
            ? Path.Combine(TerrariaRoot, "Worlds")
            : Path.Combine(TerrariaRoot, "tModLoader", "Worlds");

    //zips being sent or received
    public string Staging => Path.Combine(DataRoot, "staging");

    //old_worlds/<edition>/<world>/<timestamp>.zip
    public string OldWorldsFor(GameEdition edition) =>
        Path.Combine(DataRoot, "old_worlds", edition.Key());

    //disabled_worlds/<edition>/<world>/<the world files>
    public string DisabledWorldsFor(GameEdition edition) =>
        Path.Combine(DataRoot, "disabled_worlds", edition.Key());

    public string HistoryFile(GameEdition edition, string worldName) =>
        Path.Combine(DataRoot, "history", edition.Key(), worldName + ".json");

    public string SettingsFile => Path.Combine(DataRoot, "settings.json");
}
