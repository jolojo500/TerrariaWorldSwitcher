namespace TerrariaWorldSwitcher;

//Which flavour of the game a world belongs to. They keep their worlds in different folders
//and tModLoader worlds carry an extra .twld file, so everything is keyed on this.
public enum GameEdition
{
    TModLoader,
    Vanilla
}

public static class GameEditions
{
    public static readonly GameEdition[] All = { GameEdition.TModLoader, GameEdition.Vanilla };

    //what we show to the user
    public static string Label(this GameEdition edition) =>
        edition == GameEdition.Vanilla ? "Vanilla" : "tModLoader";

    //folder name used inside our own data folder (old_worlds/<key>/..., disabled_worlds/<key>/...)
    public static string Key(this GameEdition edition) =>
        edition == GameEdition.Vanilla ? "vanilla" : "tmodloader";

    public static bool TryParse(string? text, out GameEdition edition)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "vanilla":
            case "terraria":
                edition = GameEdition.Vanilla;
                return true;
            case "tmodloader":
            case "tml":
            case "modded":
                edition = GameEdition.TModLoader;
                return true;
            default:
                edition = GameEdition.TModLoader;
                return false;
        }
    }
}
