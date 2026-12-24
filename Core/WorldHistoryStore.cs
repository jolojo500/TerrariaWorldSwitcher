namespace TerrariaWorldSwitcher;

//The rotation log of each world, kept in our data folder (history/<edition>/<world>.json).
//Replaces the old history.txt that only ever knew the local user.
public static class WorldHistoryStore
{
    public const int MaxHosts = 200;

    public static WorldHistory Load(AppPaths paths, GameEdition edition, string worldName)
    {
        var history = JsonFiles.Read<WorldHistory>(paths.HistoryFile(edition, worldName)) ?? new WorldHistory();
        history.Hosts ??= new List<HostRecord>();
        return history;
    }

    public static void Save(AppPaths paths, GameEdition edition, string worldName, WorldHistory history) =>
        JsonFiles.Write(paths.HistoryFile(edition, worldName), history);

    //The chain as it should be sent: it always ends with the person holding the world right now
    public static List<HostRecord> ChainEndingWith(WorldHistory history, string currentHost)
    {
        var chain = history.Hosts
            .Select(h => new HostRecord { Name = h.Name, Since = h.Since })
            .ToList();

        if (chain.Count == 0 || !string.Equals(chain[^1].Name, currentHost, StringComparison.OrdinalIgnoreCase))
            chain.Add(new HostRecord { Name = currentHost, Since = DateTimeOffset.Now });

        return chain;
    }

    //What arrives from the network gets cleaned before we store or show it
    public static List<HostRecord> Sanitize(IEnumerable<HostRecord>? hosts)
    {
        if (hosts == null) return new List<HostRecord>();

        return hosts
            .Where(h => h != null)
            .Select(h => new HostRecord { Name = TransferProtocol.CleanName(h.Name), Since = h.Since })
            .TakeLast(MaxHosts)
            .ToList();
    }
}
