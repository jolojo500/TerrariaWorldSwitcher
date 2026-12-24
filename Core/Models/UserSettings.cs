namespace TerrariaWorldSwitcher;

//Someone we already exchanged a world with. Lets the next transfer be one click instead of an IP hunt.
public class Friend
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public DateTimeOffset LastUsed { get; set; }
}

public class UserSettings
{
    //the name the others see in the rotation log
    public string DisplayName { get; set; } = "";

    public GameEdition Edition { get; set; } = GameEdition.TModLoader;

    public int Port { get; set; } = TransferProtocol.DefaultPort;

    public List<Friend> Friends { get; set; } = new();
}
