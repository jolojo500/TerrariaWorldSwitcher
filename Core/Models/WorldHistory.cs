namespace TerrariaWorldSwitcher;

//One stop in the rotation: who held the world, and since when.
public class HostRecord
{
    public string Name { get; set; } = "";
    public DateTimeOffset Since { get; set; }
}

//The rotation log of a world. It travels with the world on every transfer, so everybody
//in the group ends up with the same "who hosted when" list.
public class WorldHistory
{
    //oldest first, the last entry is the current holder
    public List<HostRecord> Hosts { get; set; } = new();

    //set on the machine that gave the world away: who has it now
    public string? HandedTo { get; set; }
    public DateTimeOffset? HandedAt { get; set; }
}
