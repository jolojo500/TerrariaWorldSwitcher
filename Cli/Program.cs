using System.Net;
using TerrariaWorldSwitcher;

//  tws                         interactive menu
//  tws list
//  tws send <world>            wait for a friend and hand the world over
//  tws receive <address>       get a world from a host
//  tws disable <world>         archive & disable a world without sending it
//  tws disabled                worlds that are disabled on this machine
//  tws restore <world>         bring a disabled world back
//  tws archives                every archived version
//  tws restore-archive <zip>   bring an archived version back
//
//  options: --edition vanilla|tmodloader   --name <display name>   --port <n>   --bind <ip>

var paths = AppPaths.Default;
var settings = SettingsStore.Load(paths);

var positional = new List<string>();
var edition = settings.Edition;
string name = settings.DisplayName;
int port = settings.Port;
var bind = IPAddress.Any;

for (int i = 0; i < args.Length; i++)
{
    string arg = args[i];
    if (!arg.StartsWith("--"))
    {
        positional.Add(arg);
        continue;
    }

    if (i + 1 >= args.Length) return Fail($"Missing value for {arg}");
    string value = args[++i];

    switch (arg)
    {
        case "--edition":
            if (!GameEditions.TryParse(value, out edition)) return Fail("Edition must be vanilla or tmodloader");
            break;
        case "--name":
            name = value;
            break;
        case "--port":
            if (!int.TryParse(value, out port) || port is < 0 or > 65535) return Fail("Invalid port");
            break;
        case "--bind":
            if (!IPAddress.TryParse(value, out var parsedBind)) return Fail("Invalid bind address");
            bind = parsedBind;
            break;
        default:
            return Fail($"Unknown option {arg}");
    }
}

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; //let the transfer clean up instead of killing the process
    cancel.Cancel();
};

try
{
    if (positional.Count == 0)
        return await RunMenu();

    string command = positional[0].ToLowerInvariant();
    string? target = positional.Count > 1 ? positional[1] : null;

    switch (command)
    {
        case "list":
            PrintWorlds(WorldScanner.GetWorlds(paths, edition), $"{edition.Label()} worlds in {paths.WorldsFor(edition)}");
            return 0;

        case "send":
            return await Send(RequireWorld(target));

        case "receive":
            return await Receive(target ?? throw new ArgumentException("Usage: tws receive <address>"));

        case "disable":
            return Disable(RequireWorld(target));

        case "disabled":
            PrintWorlds(WorldRestorer.ListDisabled(paths, edition), $"Disabled {edition.Label()} worlds");
            return 0;

        case "restore":
            return Restore(target ?? throw new ArgumentException("Usage: tws restore <world>"));

        case "archives":
            PrintArchives(WorldArchiver.ListArchives(paths, edition));
            return 0;

        case "restore-archive":
            return RestoreArchive(target ?? throw new ArgumentException("Usage: tws restore-archive <zip>"));

        default:
            return Fail($"Unknown command '{command}'. Run tws without arguments for the menu.");
    }
}
catch (OperationCanceledException)
{
    Console.WriteLine("\nCancelled. Nothing was changed.");
    return 2;
}
catch (Exception ex) when (ex is TransferException or IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
{
    return Fail(ex.Message);
}

// ---------------------------------------------------------------- commands

async Task<int> Send(WorldInfo world)
{
    var running = GameProcess.FindRunning();
    if (running.Count > 0)
        Console.WriteLine($"Warning: {string.Join(", ", running)} seems to be running. Save and exit the world first, or an older version gets sent.");

    var options = new SendOptions
    {
        SenderName = name,
        Port = port,
        BindAddress = bind,
        OnListening = actualPort =>
        {
            Console.WriteLine($"Listening on port {actualPort}. Your friend connects to one of:");

            //with --bind only that address answers, otherwise every network adapter does
            if (!bind.Equals(IPAddress.Any))
                Console.WriteLine($"  {TransferProtocol.FormatAddress(bind.ToString(), actualPort)}");
            else
                foreach (var address in NetworkInfo.GetLocalAddresses())
                    Console.WriteLine($"  {TransferProtocol.FormatAddress(address.Address, actualPort)}   ({address.Adapter})");
            Console.WriteLine("Ctrl+C to cancel.\n");
        }
    };

    var result = await WorldSender.SendAsync(paths, world, options, new ConsoleProgress(), cancel.Token);

    Console.WriteLine($"\n{result.ReceiverName} is now hosting '{world.Title}'.");
    Console.WriteLine($"Archived: {result.ArchivePath}");
    Console.WriteLine($"Disabled: {result.DisabledPath}");
    return 0;
}

async Task<int> Receive(string address)
{
    var options = new ReceiveOptions { ReceiverName = name, DefaultPort = port == 0 ? TransferProtocol.DefaultPort : port };
    var result = await WorldReceiver.ReceiveAsync(paths, address, options, new ConsoleProgress(), cancel.Token);

    Console.WriteLine($"\nReceived '{result.World.Title}' ({result.World.Edition.Label()}) from {result.SenderName}. You are the host now.");
    if (result.BackupOfReplaced != null)
        Console.WriteLine($"A world with the same name was already here, it was archived first: {result.BackupOfReplaced}");
    if (!result.HostConfirmed)
        Console.WriteLine("Warning: the host did not get the confirmation, so their copy is still enabled. Tell them, or receive again.");
    return 0;
}

int Disable(WorldInfo world)
{
    string archive = WorldArchiver.ArchiveWorld(paths, world);
    string disabled = WorldDisabler.Disable(paths, world);

    Console.WriteLine($"Archived: {archive}");
    Console.WriteLine($"Disabled: {disabled}");
    return 0;
}

int Restore(string worldName)
{
    var result = WorldRestorer.RestoreDisabledWorld(paths, edition, worldName);

    Console.WriteLine($"World '{result.World.Title}' restored.");
    if (result.BackupOfReplaced != null)
        Console.WriteLine($"The world that was there was archived first: {result.BackupOfReplaced}");
    return 0;
}

int RestoreArchive(string zipPath)
{
    var result = WorldRestorer.RestoreFromArchive(paths, zipPath, edition);

    Console.WriteLine($"World '{result.World.Title}' restored from archive.");
    if (result.BackupOfReplaced != null)
        Console.WriteLine($"The world that was there was archived first: {result.BackupOfReplaced}");
    return 0;
}

// ---------------------------------------------------------------- menu

async Task<int> RunMenu()
{
    Console.WriteLine($"=== Terraria World Switcher ({edition.Label()}, playing as {name}) ===\n");
    Console.WriteLine("1. Send a world (transfer hosting)");
    Console.WriteLine("2. Receive a world");
    Console.WriteLine("3. Archive & disable a world");
    Console.WriteLine("4. Restore a disabled world");
    Console.WriteLine("5. Restore from archive");
    Console.WriteLine("6. Exit");

    switch (AskNumber("\nSelect option: ", 6))
    {
        case 1:
            var toSend = PickWorld(WorldScanner.GetWorlds(paths, edition));
            return toSend == null ? 0 : await Send(toSend);

        case 2:
            Console.Write("Host address: ");
            return await Receive(Console.ReadLine() ?? "");

        case 3:
            var toDisable = PickWorld(WorldScanner.GetWorlds(paths, edition));
            return toDisable == null ? 0 : Disable(toDisable);

        case 4:
            var toRestore = PickWorld(WorldRestorer.ListDisabled(paths, edition));
            return toRestore == null ? 0 : Restore(toRestore.Name);

        case 5:
            var archives = WorldArchiver.ListArchives(paths, edition);
            if (archives.Count == 0)
            {
                Console.WriteLine("No archived worlds found.");
                return 0;
            }

            PrintArchives(archives);
            int choice = AskNumber("\nSelect archive: ", archives.Count);
            return choice == 0 ? 0 : RestoreArchive(archives[choice - 1].ZipPath);

        default:
            return 0;
    }
}

WorldInfo? PickWorld(List<WorldInfo> worlds)
{
    if (worlds.Count == 0)
    {
        Console.WriteLine("No worlds found.");
        return null;
    }

    PrintWorlds(worlds, "Worlds");
    int choice = AskNumber("\nSelect world number: ", worlds.Count);
    return choice == 0 ? null : worlds[choice - 1];
}

//0 when the answer is not a number in range (the old int.Parse crashed on a typo)
int AskNumber(string prompt, int max)
{
    Console.Write(prompt);
    if (int.TryParse(Console.ReadLine(), out int choice) && choice >= 1 && choice <= max)
        return choice;

    Console.WriteLine("Invalid choice.");
    return 0;
}

// ---------------------------------------------------------------- helpers

WorldInfo RequireWorld(string? worldName)
{
    if (worldName == null) throw new ArgumentException("Which world? Run 'tws list' to see them.");

    return WorldScanner.GetWorlds(paths, edition).FirstOrDefault(w =>
               string.Equals(w.Name, worldName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(w.DisplayName, worldName, StringComparison.OrdinalIgnoreCase))
           ?? throw new ArgumentException($"No {edition.Label()} world called '{worldName}' in {paths.WorldsFor(edition)}");
}

void PrintWorlds(List<WorldInfo> worlds, string title)
{
    Console.WriteLine($"{title}:\n");
    if (worlds.Count == 0) Console.WriteLine("  (none)");

    for (int i = 0; i < worlds.Count; i++)
    {
        var world = worlds[i];
        string file = world.Title == world.Name ? "" : $"  [{world.Name}]";
        Console.WriteLine($"{i + 1}. {world.Title}{file}  {world.TotalBytes / 1024.0 / 1024.0:F2} MB, {world.Files.Count} files");
    }
}

void PrintArchives(List<ArchiveInfo> archives)
{
    Console.WriteLine("Archived versions (newest first):\n");
    if (archives.Count == 0) Console.WriteLine("  (none)");

    for (int i = 0; i < archives.Count; i++)
        Console.WriteLine($"{i + 1}. {archives[i].WorldName}  {archives[i].Created:yyyy-MM-dd HH:mm:ss}  {archives[i].ZipPath}");
}

int Fail(string message)
{
    Console.Error.WriteLine($"Error: {message}");
    return 1;
}

//Prints one line per stage and a line every 10% while transferring.
//Not Progress<T>: in a console that would print from the thread pool, out of order.
class ConsoleProgress : IProgress<TransferUpdate>
{
    private int _lastTenth = -1;

    public void Report(TransferUpdate update)
    {
        switch (update.Stage)
        {
            case TransferStage.Preparing:
                Console.WriteLine("Preparing world...");
                break;
            case TransferStage.WaitingForPeer:
                _lastTenth = -1;
                Console.WriteLine("Waiting for the other player to connect...");
                break;
            case TransferStage.Connecting:
                Console.WriteLine($"Connecting to {update.Peer}...");
                break;
            case TransferStage.PeerConnected:
                Console.WriteLine($"Connected with {update.Peer}.");
                break;
            case TransferStage.Transferring:
                int tenth = update.Percent / 10;
                if (tenth != _lastTenth)
                {
                    _lastTenth = tenth;
                    Console.WriteLine($"  {update.Percent}%");
                }
                break;
            case TransferStage.Verifying:
                Console.WriteLine("Verifying...");
                break;
            case TransferStage.Installing:
                Console.WriteLine("Installing world...");
                break;
            case TransferStage.AttemptFailed:
                Console.WriteLine($"Attempt failed: {update.Message}");
                break;
        }
    }
}
